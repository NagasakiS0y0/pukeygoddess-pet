using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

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
    public const string ReleasesLatestUrl = "https://github.com/NagasakiS0y0/pukeygoddess-pet/releases/latest";
    public const string ReleasesDownloadBaseUrl = "https://github.com/NagasakiS0y0/pukeygoddess-pet/releases/download";
    public const string ReleasesPageUrl = "https://github.com/NagasakiS0y0/pukeygoddess-pet/releases";

    private static readonly HashSet<string> AllowedReleaseHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com"
    };

    private static bool IsAllowedGitHubUri(Uri? uri)
    {
        return uri != null &&
               string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               AllowedReleaseHosts.Contains(uri.Host);
    }

    // No-auto-redirect client to read GitHub's 302 Location header without touching rate-limited api.github.com!
    private static readonly HttpClient RedirectProbeHttp = CreateHttpClient(TimeSpan.FromSeconds(12), allowAutoRedirect: false);
    private static readonly HttpClient DownloadHttp = CreateHttpClient(TimeSpan.FromMinutes(10), allowAutoRedirect: true);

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
            // Probe https://github.com/.../releases/latest (302 -> .../releases/tag/vX.Y.Z).
            // Completely avoids api.github.com's 60 req/hr per-IP rate limit (no 403 on shared proxy/campus IPs!).
            using var req = new HttpRequestMessage(HttpMethod.Head, ReleasesLatestUrl);
            using var resp = await RedirectProbeHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

            string? redirectUrl = resp.Headers.Location?.ToString();
            if (string.IsNullOrWhiteSpace(redirectUrl))
            {
                // Fallback to GET without redirect if a proxy strips HEAD redirect
                using var getReq = new HttpRequestMessage(HttpMethod.Get, ReleasesLatestUrl);
                using var getResp = await RedirectProbeHttp.SendAsync(getReq, HttpCompletionOption.ResponseHeadersRead, ct);
                redirectUrl = getResp.Headers.Location?.ToString();
            }

            if (string.IsNullOrWhiteSpace(redirectUrl) || !redirectUrl.Contains("/releases/tag/", StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersionText = CurrentVersionTag,
                    IsStandaloneEdition = isStandalone,
                    ErrorMessage = $"无法获取最新版本信息（状态 {(int)resp.StatusCode}），可点击 Releases 查看"
                };
            }

            int tagPos = redirectUrl.LastIndexOf("/releases/tag/", StringComparison.OrdinalIgnoreCase);
            string tag = Uri.UnescapeDataString(redirectUrl[(tagPos + "/releases/tag/".Length)..]).Trim().TrimEnd('/');
            int qIdx = tag.IndexOf('?');
            if (qIdx >= 0) tag = tag[..qIdx];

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
            string htmlUrl = redirectUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? redirectUrl
                : $"https://github.com{redirectUrl}";
            if (!Uri.TryCreate(htmlUrl, UriKind.Absolute, out var releaseUri) ||
                !IsAllowedGitHubUri(releaseUri) ||
                !releaseUri.AbsolutePath.Contains("/NagasakiS0y0/pukeygoddess-pet/releases/tag/", StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersionText = CurrentVersionTag,
                    IsStandaloneEdition = isStandalone,
                    ErrorMessage = "检测到异常的更新跳转地址，已拒绝继续"
                };
            }

            string[] candidateNames = isStandalone
                ? new[]
                {
                    "pukeygoddess-pet-win-x64-standalone.exe",
                    $"pukeygoddess-pet-{tag}-win-x64-standalone.exe",
                    $"pukeygoddess-pet-{tag}-standalone.exe"
                }
                : new[]
                {
                    "pukeygoddess-pet-win-x64.exe",
                    $"pukeygoddess-pet-{tag}-win-x64.exe",
                    $"pukeygoddess-pet-{tag}.exe"
                };

            string preferredName = candidateNames[0];
            string downloadUrl = $"{ReleasesDownloadBaseUrl}/{Uri.EscapeDataString(tag)}/{preferredName}";

            long assetSize = 0;
            if (hasUpdate)
            {
                // Probe versioned asset filename first, falling back to legacy unversioned asset names
                string? resolvedName = null;
                string? resolvedUrl = null;
                bool anyHttpResponse = false;

                foreach (string name in candidateNames)
                {
                    string probeUrl = $"{ReleasesDownloadBaseUrl}/{Uri.EscapeDataString(tag)}/{name}";
                    try
                    {
                        using var headReq = new HttpRequestMessage(HttpMethod.Head, probeUrl);
                        using var headResp = await DownloadHttp.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, ct);
                        anyHttpResponse = true;
                        if (headResp.IsSuccessStatusCode && IsAllowedGitHubUri(headResp.RequestMessage?.RequestUri))
                        {
                            resolvedName = name;
                            resolvedUrl = probeUrl;
                            assetSize = headResp.Content.Headers.ContentLength ?? 0;
                            break;
                        }
                    }
                    catch
                    {
                        // Ignore transient HEAD probe error and try next candidate
                    }
                }

                if (resolvedUrl != null && resolvedName != null)
                {
                    preferredName = resolvedName;
                    downloadUrl = resolvedUrl;
                }
                else if (anyHttpResponse)
                {
                    downloadUrl = string.Empty;
                }
            }

            return new UpdateCheckResult
            {
                Success = true,
                HasUpdate = hasUpdate,
                CurrentVersionText = CurrentVersionTag,
                LatestTag = tag,
                ReleaseUrl = htmlUrl,
                AssetName = preferredName,
                DownloadUrl = string.IsNullOrEmpty(downloadUrl) ? null : downloadUrl,
                AssetSizeBytes = assetSize,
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

            if (!Uri.TryCreate(info.DownloadUrl, UriKind.Absolute, out var dlUri) || !IsAllowedGitHubUri(dlUri))
            {
                return new UpdateDownloadOutcome
                {
                    Success = false,
                    ErrorMessage = "下载地址不在受信任的 GitHub 域名白名单内，已拒绝下载。"
                };
            }

            using var resp = await DownloadHttp.GetAsync(dlUri, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            if (!IsAllowedGitHubUri(resp.RequestMessage?.RequestUri))
            {
                return new UpdateDownloadOutcome
                {
                    Success = false,
                    ErrorMessage = "下载跳转至非 GitHub 域名，已中止下载。"
                };
            }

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
                string finalTargetExe = ResolveUpdatedExePath(currentExe, info.LatestTag);
                LaunchSelfReplaceHelper(currentExe, finalTargetExe, targetFile, Environment.ProcessId);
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
            string target = ReleasesPageUrl;
            if (!string.IsNullOrWhiteSpace(url) &&
                Uri.TryCreate(url, UriKind.Absolute, out var parsed) &&
                IsAllowedGitHubUri(parsed))
            {
                target = parsed.AbsoluteUri;
            }
            Process.Start(new ProcessStartInfo(target)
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

    private static string ResolveUpdatedExePath(string currentExe, string latestTag)
    {
        if (string.IsNullOrWhiteSpace(latestTag))
            return currentExe;

        string dir = Path.GetDirectoryName(currentExe) ?? string.Empty;
        string fileName = Path.GetFileName(currentExe);
        string normalizedTag = latestTag.StartsWith("v", StringComparison.OrdinalIgnoreCase)
            ? "v" + latestTag[1..]
            : "v" + latestTag;

        // If the running exe carries a version tag (e.g. pukeygoddess-pet-v1.5.0-win-x64-standalone.exe),
        // bump the version tag in the filename cleanly during self-update.
        string updatedFileName = Regex.Replace(
            fileName,
            @"-v\d+\.\d+(?:\.\d+)?(?=[-\.])",
            $"-{normalizedTag}",
            RegexOptions.IgnoreCase);

        if (string.Equals(updatedFileName, fileName, StringComparison.OrdinalIgnoreCase))
            return currentExe;

        return Path.Combine(dir, updatedFileName);
    }

    private static void LaunchSelfReplaceHelper(string oldExe, string targetExe, string newExeTemp, int pid)
    {
        string backupExe = targetExe + ".old";
        string scriptPath = Path.Combine(Path.GetTempPath(), $"pukeygoddess_update_{pid}.cmd");

        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine("setlocal");
        sb.AppendLine($"set \"PID={pid}\"");
        sb.AppendLine($"set \"OLDFILE={oldExe}\"");
        sb.AppendLine($"set \"TARGET={targetExe}\"");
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
        sb.AppendLine("if exist \"%TARGET%\" move /y \"%TARGET%\" \"%BAK%\" >nul 2>&1");
        sb.AppendLine("move /y \"%NEWFILE%\" \"%TARGET%\" >nul 2>&1");
        sb.AppendLine("if errorlevel 1 (");
        sb.AppendLine("  if exist \"%BAK%\" move /y \"%BAK%\" \"%TARGET%\" >nul 2>&1");
        sb.AppendLine("  goto cleanup");
        sb.AppendLine(")");
        sb.AppendLine("if exist \"%BAK%\" del /f /q \"%BAK%\" >nul 2>&1");
        sb.AppendLine("if /I not \"%OLDFILE%\"==\"%TARGET%\" if exist \"%OLDFILE%\" del /f /q \"%OLDFILE%\" >nul 2>&1");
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

    private static HttpClient CreateHttpClient(TimeSpan timeout, bool allowAutoRedirect)
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = allowAutoRedirect,
            UseDefaultCredentials = false
        };
        var client = new HttpClient(handler) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"pukeygoddess-pet/{CurrentVersionTag}");
        return client;
    }
}
