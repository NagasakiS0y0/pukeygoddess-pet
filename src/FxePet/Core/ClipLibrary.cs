using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;

namespace FxePet.Core;

public sealed class ClipMetadata
{
    public string Id { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public int FrameWidth { get; set; }
    public int FrameHeight { get; set; }
    public int Cols { get; set; }
    public int FrameCount { get; set; }
    public int[] DurationsMs { get; set; } = Array.Empty<int>();
    public double HeightRatioToStanding { get; set; } = 1.0;

    public double AspectRatio => FrameHeight > 0 ? (double)FrameWidth / FrameHeight : 1.0;
}

public sealed class LoadedClip
{
    public ClipMetadata Meta { get; }
    public BitmapSource[] Frames { get; }

    public LoadedClip(ClipMetadata meta, BitmapSource[] frames)
    {
        Meta = meta;
        Frames = frames;
    }

    public double GetFrameDurationSec(int frameIndex)
    {
        if (Meta.DurationsMs.Length == 0) return 0.08;
        int ms = Meta.DurationsMs[Math.Clamp(frameIndex, 0, Meta.DurationsMs.Length - 1)];
        return Math.Max(0.03, ms / 1000.0);
    }
}

/// <summary>
/// Loads pre-normalized event animation sprite sheets and per-frame timing metadata from embedded resources.
/// Clips are lazy-decoded on first play and cached as frozen BitmapSources for instant zero-allocation rendering.
/// </summary>
public sealed class ClipLibrary
{
    private readonly Dictionary<string, ClipMetadata> _metadata;
    private readonly Dictionary<string, LoadedClip> _cache = new();

    public static readonly string[] MusicClipIds = { "jump_1", "jump_2", "shake_1", "shake_2", "shake_3" };

    public ClipLibrary()
    {
        var streamInfo = System.Windows.Application.GetResourceStream(
            new Uri("pack://application:,,,/Assets/Clips/clips.json", UriKind.Absolute));
        if (streamInfo == null)
        {
            _metadata = new Dictionary<string, ClipMetadata>();
            return;
        }

        using var reader = new StreamReader(streamInfo.Stream);
        string json = reader.ReadToEnd();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        _metadata = JsonSerializer.Deserialize<Dictionary<string, ClipMetadata>>(json, options)
                    ?? new Dictionary<string, ClipMetadata>();
    }

    public bool HasClip(string clipId) => _metadata.ContainsKey(clipId);

    public ClipMetadata? GetMetadata(string clipId) =>
        _metadata.TryGetValue(clipId, out var meta) ? meta : null;

    public LoadedClip? GetClip(string clipId)
    {
        if (_cache.TryGetValue(clipId, out var existing))
            return existing;

        if (!_metadata.TryGetValue(clipId, out var meta))
            return null;

        try
        {
            var sheet = new BitmapImage();
            sheet.BeginInit();
            sheet.UriSource = new Uri($"pack://application:,,,/Assets/Clips/{clipId}.png", UriKind.Absolute);
            sheet.CacheOption = BitmapCacheOption.OnLoad;
            sheet.EndInit();
            sheet.Freeze();

            int count = Math.Max(1, meta.FrameCount);
            int cols = Math.Max(1, meta.Cols);
            int fw = meta.FrameWidth;
            int fh = meta.FrameHeight;

            var frames = new BitmapSource[count];
            for (int i = 0; i < count; i++)
            {
                int r = i / cols;
                int c = i % cols;
                var crop = new CroppedBitmap(sheet, new Int32Rect(c * fw, r * fh, fw, fh));
                crop.Freeze();
                frames[i] = crop;
            }

            var loaded = new LoadedClip(meta, frames);
            _cache[clipId] = loaded;
            return loaded;
        }
        catch
        {
            return null;
        }
    }
}
