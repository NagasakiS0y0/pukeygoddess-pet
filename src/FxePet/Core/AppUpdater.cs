using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace FxePet.Core;

public sealed class UpdateCheckResult
{
    public bool Success { get; init; }
    public bool HasUpdate { get; init; }
    public string CurrentVersionText { get; init; } = string.Empty;
    public string LatestTag { get; init; } = string.Empty;
    public string ReleaseUrl { get; init; } = AppUpdater.ReleasesPageUrl;
    public string ReleaseNotes { get; init; } = string.Empty;
    public string? AssetName { get; init; }
    public string? DownloadUrl { get; init; }
    public long AssetSizeBytes { get; init; }
    public bool IsStandaloneEdition { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed class UpdateDownloadOutcome
{
    public bool Success { get; init; }
    public bool RestartingToApply { get; init; }
    public string? SavedFilePath { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Lightweight, user-initiated GitHub Releases updater (zero external packages, zero background network calls).
/// Automatically matches lightweight vs standalone single-file editions and performs safe exit-and-swap replacement.
/// </summary>
public static class AppUpdater
{
    public const string ReleasesApiUrl = "https://api.github.com/repos/NagasakiS0y0/pukeygoddess-pet/releases/latest";
    public const string ReleasesPageUrl = "https://github.com/NagasakiS0y0/pukeygoddess-pet/releases";

    private static readonly HttpClient ApiHttp = CreateHttpClient(TimeSpan.FromSeconds(12));
    private static readonly HttpClient DownloadHttp = CreateHttpClient(TimeSpan.FromMinutes(10));

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? new Version(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build)) : new Version(1, 0, 0);
        }
    }

    public static string CurrentVersionTag => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    public static bool IsRunningStandaloneEdition()
    {
        try
        {
            string? path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                // Lightweight framework-dependent exe is ~2.8 MB; self-contained standalone exe is ~70+ MB
                return new FileInfo(path).Length > 25L * 1024 * 1024;
            }
        }
        catch { }
        return false;
    }

    public static async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        bool isStandalone = IsRunningStandaloneEdition();
        try
        {
            using var resp = await ApiHttp.GetAsync(ReleasesApiUrl, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersionText = CurrentVersionTag,
                    IsStandaloneEdition = isStandalone,
                    ErrorMessage = $"GitHub API 返回状态 {(int)resp.StatusCode}"
                };
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty) : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? ReleasesPageUrl) : ReleasesPageUrl;
            string body = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? string.Empty) : string.Empty;

            if (!TryParseTagVersion(tag, out var latestVer))
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersionText = CurrentVersionTag,
                    IsStandaloneEdition = isStandalone,
                    ErrorMessage = $"无法解析最新版本号：{tag}"
                };
            }

            bool hasUpdate = latestVer > CurrentVersion;

            // Pick matching asset for current edition
            string preferredName = isStandalone
                ? "pukeygoddess-pet-win-x64-standalone.exe"
                : "pukeygoddess-pet-win-x64.exe";

            string? matchedName = null;
            string? matchedUrl = null;
            long matchedSize = 0;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                    string dl = asset.TryGetProperty("browser_download_url", out var dEl) ? (dEl.GetString() ?? string.Empty) : string.Empty;
                    long sz = asset.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out long parsedSz) ? parsedSz : 0;

                    if (string.Equals(name, preferredName, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedName = name;
                        matchedUrl = dl;
                        matchedSize = sz;
                        break;
                    }
                }
            }

            return new UpdateCheckResult
            {
                Success = true,
                HasUpdate = hasUpdate,
                CurrentVersionText = CurrentVersionTag,
                LatestTag = tag,
                ReleaseUrl = htmlUrl,
                ReleaseNotes = body.Trim(),
                AssetName = matchedName,
                DownloadUrl = matchedUrl,
                AssetSizeBytes = matchedSize,
                IsStandaloneEdition = isStandalone
            };
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersionText = CurrentVersionTag,
                IsStandaloneEdition = isStandalone,
                ErrorMessage = "检查更新已取消"
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                Success = false,
                CurrentVersionText = CurrentVersionTag,
                IsStandaloneEdition = isStandalone,
                ErrorMessage = $"连接 GitHub 失败：{ex.Message}"
            };
        }
    }

    public static async Task<UpdateDownloadOutcome> DownloadAndApplyUpdateAsync(
        UpdateCheckResult info,
        IProgress<double> progress,
        Action requestImmediateShutdown,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.DownloadUrl))
        {
            return new UpdateDownloadOutcome
            {
                Success = false,
                ErrorMessage = "未找到对应版本的直链资产，请前往 Releases 页面手动下载。"
            };
        }

        string? currentExe = Environment.ProcessPath;
        bool canSelfReplace = CanReplaceInPlace(currentExe);

        string targetFile;
        if (canSelfReplace && currentExe != null)
        {
            string dir = Path.GetDirectoryName(currentExe)!;
            targetFile = Path.Combine(dir, "pukeygoddess-pet.update.tmp");
        }
        else
        {
            string downloads = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");
            Directory.CreateDirectory(downloads);
            string safeName = string.IsNullOrWhiteSpace(info.AssetName)
                ? $"pukeygoddess-pet-{info.LatestTag}.exe"
                : info.AssetName;
            targetFile = Path.Combine(downloads, safeName);
        }

        try
        {
            if (File.Exists(targetFile))
                File.Delete(targetFile);

            using var resp = await DownloadHttp.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            long totalBytes = resp.Content.Headers.ContentLength ?? info.AssetSizeBytes;
            await using (var netStream = await resp.Content.ReadAsStreamAsync(ct))
            await using (var fileStream = new FileStream(targetFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long readTotal = 0;
                int n;
                while ((n = await netStream.ReadAsync(buffer, ct)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, n), ct);
                    readTotal += n;
                    if (totalBytes > 0)
                    {
                        progress.Report(Math.Clamp((double)readTotal / totalBytes, 0.0, 1.0));
                    }
                }
            }

            long finalSize = new FileInfo(targetFile).Length;
            if (finalSize < 512 * 1024 || (info.AssetSizeBytes > 0 && finalSize != info.AssetSizeBytes))
            {
                try { File.Delete(targetFile); } catch { }
                return new UpdateDownloadOutcome
                {
                    Success = false,
                    ErrorMessage = "下载的文件不完整，请重试或前往网页手动下载。"
                };
            }

            progress.Report(1.0);

            if (canSelfReplace && currentExe != null)
            {
                LaunchSelfReplaceHelper(currentExe, targetFile, Environment.ProcessId);
                requestImmediateShutdown();
                return new UpdateDownloadOutcome { Success = true, RestartingToApply = true };
            }
            else
            {
                // Fallback for read-only folder or dotnet run: highlight downloaded exe in Explorer
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{targetFile}\"")
                    {
                        UseShellExecute = true
                    });
                }
                catch { }
                return new UpdateDownloadOutcome
                {
                    Success = true,
                    RestartingToApply = false,
                    SavedFilePath = targetFile
                };
            }
        }
        catch (OperationCanceledException)
        {
            try { if (File.Exists(targetFile)) File.Delete(targetFile); } catch { }
            return new UpdateDownloadOutcome { Success = false, ErrorMessage = "已取消下载" };
        }
        catch (Exception ex)
        {
            try { if (File.Exists(targetFile)) File.Delete(targetFile); } catch { }
            return new UpdateDownloadOutcome
            {
                Success = false,
                ErrorMessage = $"下载失败：{ex.Message}"
            };
        }
    }

    public static void OpenReleasesPage(string? url = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo(string.IsNullOrWhiteSpace(url) ? ReleasesPageUrl : url)
            {
                UseShellExecute = true
            });
        }
        catch { }
    }

    private static bool CanReplaceInPlace(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
            return false;

        string fileName = Path.GetFileName(exePath);
        if (string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            return false;

        string? dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrWhiteSpace(dir)) return false;

        // Probe directory write access cleanly
        string probe = Path.Combine(dir, $".update_probe_{Environment.ProcessId}.tmp");
        try
        {
            File.WriteAllBytes(probe, Array.Empty<byte>());
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void LaunchSelfReplaceHelper(string currentExe, string newExeTemp, int pid)
    {
        string backupExe = currentExe + ".old";
        string scriptPath = Path.Combine(Path.GetTempPath(), $"pukeygoddess_update_{pid}.cmd");

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine("setlocal");
        sb.AppendLine($"set \"PID={pid}\"");
        sb.AppendLine($"set \"TARGET={currentExe}\"");
        sb.AppendLine($"set \"NEWFILE={newExeTemp}\"");
        sb.AppendLine($"set \"BAK={backupExe}\"");
        sb.AppendLine("set /a COUNT=0");
        sb.AppendLine(":waitloop");
        sb.AppendLine("tasklist /FI \"PID eq %PID%\" 2>nul | find \"%PID%\" >nul");
        sb.AppendLine("if errorlevel 1 goto swap");
        sb.AppendLine("set /a COUNT+=1");
        sb.AppendLine("if %COUNT% GEQ 15 goto swap");
        sb.AppendLine("ping -n 2 127.0.0.1 >nul");
        sb.AppendLine("goto waitloop");
        sb.AppendLine(":swap");
        sb.AppendLine("if exist \"%BAK%\" del /f /q \"%BAK%\" >nul 2>&1");
        sb.AppendLine("move /y \"%TARGET%\" \"%BAK%\" >nul 2>&1");
        sb.AppendLine("move /y \"%NEWFILE%\" \"%TARGET%\" >nul 2>&1");
        sb.AppendLine("if errorlevel 1 (");
        sb.AppendLine("  if exist \"%BAK%\" move /y \"%BAK%\" \"%TARGET%\" >nul 2>&1");
        sb.AppendLine("  goto cleanup");
        sb.AppendLine(")");
        sb.AppendLine("if exist \"%BAK%\" del /f /q \"%BAK%\" >nul 2>&1");
        sb.AppendLine("start \"\" \"%TARGET%\"");
        sb.AppendLine(":cleanup");
        sb.AppendLine("del /f /q \"%~f0\" >nul 2>&1");

        File.WriteAllText(scriptPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"\"{scriptPath}\"\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }

    private static bool TryParseTagVersion(string tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        string cleaned = tag.Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        var parts = cleaned.Split('.');
        if (parts.Length < 2) return false;
        if (!int.TryParse(parts[0], out int maj) || !int.TryParse(parts[1], out int min))
            return false;
        int pat = (parts.Length >= 3 && int.TryParse(parts[2], out int p)) ? p : 0;
        version = new Version(maj, min, pat);
        return true;
    }

    private static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"pukeygoddess-pet/{CurrentVersionTag}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
