using System.IO.Compression;
using Avalonia.Media.Imaging;
using OpenRevelare.Core;

namespace OpenRevelare.Gui.Services;

/// <summary>
/// Cached full-roll frame renders and ordered frame thumbnails for the library.
///
/// Lives in %LOCALAPPDATA% (or a user-chosen directory), NOT in the config dir: it is regenerable
/// cache, and cache does not belong in the folder that holds the license and the settings. Losing
/// it costs one re-render, never an adjustment.
/// </summary>
public static class SheetStore
{
    /// <summary>Long edge of the stored sheet. 2048 is what the export path already uses, and a
    /// roll cover is never displayed larger than a card — storing 3072 would nearly double the
    /// footprint to sharpen an image nothing zooms into.</summary>
    public const int MaxLong = 2048;

    /// <summary>Quality 82: at this size the difference from 88 is invisible on a cover and worth
    /// ~20% of the file. The exported sheet the user actually keeps is still written at 92.</summary>
    private const int Quality = 82;

    public static string Dir => string.IsNullOrWhiteSpace(Settings.Current.SheetCacheDirectory)
        ? DefaultDir : Settings.Current.SheetCacheDirectory;

    public static string DefaultDir
    {
        get
        {
            string local = OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                : Environment.GetEnvironmentVariable("XDG_CACHE_HOME")
                  ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
            return Path.Combine(local, "OpenRevelare", "sheets");
        }
    }

    public static string PathFor(string rollId) => Path.Combine(Dir, rollId + ".jpg");
    internal static string PreviewPathFor(string rollId) => Path.Combine(Dir, rollId + ".preview-v10.zip");

    private static IEnumerable<string> LegacyPreviewPaths(string rollId)
    {
        for (int version = 9; version >= 4; version--)
            yield return Path.Combine(Dir, $"{rollId}.preview-v{version}.png");
    }

    internal static bool HasPreview(string rollId) => File.Exists(PreviewPathFor(rollId));

    // Entries use the frame index, not the source filename: several split frames can
    // share a file. Leave an empty entry on a failed decode to preserve frame order.
    internal static void SaveFrames(string path, IReadOnlyList<ImageBuffer?> frames)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ExportFile.Write(path, stage =>
        {
            using var stream = File.Create(stage);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
            for (int i = 0; i < frames.Count; i++)
            {
                using var entry = zip.CreateEntry($"{i}.jpg", CompressionLevel.NoCompression).Open();
                if (frames[i] is { } photo) entry.Write(JpegIO.EncodeJpeg(photo));
            }
        });
    }

    internal static Bitmap?[]? ReadFrames(string path, int count)
    {
        if (!File.Exists(path)) return null;
        var frames = new Bitmap?[count];
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.Entries.Count != count) return null;
            for (int i = 0; i < count; i++)
            {
                var entry = zip.GetEntry($"{i}.jpg") ?? throw new InvalidDataException();
                if (entry.Length == 0) continue;
                using var data = entry.Open();
                using var stream = new MemoryStream();
                data.CopyTo(stream);
                stream.Position = 0;
                frames[i] = new Bitmap(stream);
            }
            return frames;
        }
        catch (Exception)
        {
            foreach (var photo in frames) photo?.Dispose();
            return null;
        }
    }

    public static bool Exists(string rollId) => File.Exists(PathFor(rollId));

    /// <summary>Write a roll's sheet, then bring the store back under budget.</summary>
    internal static void Save(string rollId, ImageBuffer sheet, ImageBuffer?[] photos, string format)
    {
        Directory.CreateDirectory(Dir);
        // The temp-and-replace this used to do by hand now lives in ExportFile, which
        // JpegIO.ExportJpeg routes through — so the roll list still never sees a half-written
        // cover, and there is one implementation of the dance instead of two.
        JpegIO.ExportJpeg(sheet, PathFor(rollId), Quality, FilmIndexCover.CacheFormatPrefix + format);
        SaveFrames(PreviewPathFor(rollId), photos);
        DeleteLegacyPreviews(rollId);
        Trim();
    }

    public static void Delete(string rollId)
    {
        DeleteFile(PathFor(rollId));
        DeletePreview(rollId);
    }

    internal static void DeletePreview(string rollId)
    {
        DeleteFile(PreviewPathFor(rollId));
        DeleteLegacyPreviews(rollId);
    }

    private static void DeleteLegacyPreviews(string rollId)
    {
        foreach (string path in LegacyPreviewPaths(rollId)) DeleteFile(path);
        DeleteFile(Path.Combine(Dir, rollId + ".preview-v3.png"));
        DeleteFile(Path.Combine(Dir, rollId + ".preview-v2.png"));
        DeleteFile(Path.Combine(Dir, rollId + ".preview.png"));
        DeleteFile(Path.Combine(Dir, rollId + ".preview.jpg"));
    }

    private static void DeleteFile(string path)
    {
        try { File.Delete(path); } catch { /* already gone */ }
    }

    private static IEnumerable<FileInfo> CachedFiles(DirectoryInfo dir) =>
        dir.EnumerateFiles("*.jpg").Concat(dir.EnumerateFiles("*.preview*.png")).Concat(dir.EnumerateFiles("*.preview*.zip"));

    /// <summary>Total bytes on disk — shown in preferences so the cost is never a mystery.</summary>
    public static long TotalBytes()
    {
        try
        {
            return new DirectoryInfo(Dir).Exists
                ? CachedFiles(new DirectoryInfo(Dir)).Sum(f => f.Length)
                : 0;
        }
        catch { return 0; }
    }

    /// <summary>
    /// Drop least-recently-written sheets past the budget. At ~300 KB a roll the default 1 GB is
    /// some 3000 rolls, so this effectively never fires — it exists so a pathological catalog
    /// cannot quietly eat a disk. An evicted sheet costs one re-render when its roll is opened.
    /// </summary>
    public static void Trim()
    {
        long budget = Math.Max(1, Settings.Current.SheetCacheBudgetGb) * (1L << 30);
        try
        {
            var dir = new DirectoryInfo(Dir);
            if (!dir.Exists) return;
            // Sheets are rewritten constantly, so this is the one directory where a crash mid-write
            // is likely enough to be worth sweeping on the regular maintenance pass.
            ExportFile.CleanupStale(Dir);
            FileInfo[] files = CachedFiles(dir)
                .Where(file => !file.Name.StartsWith(ExportFile.TempPrefix, StringComparison.Ordinal))
                .ToArray();
            long total = files.Sum(f => f.Length);
            if (total <= budget) return;
            foreach (FileInfo f in files.OrderBy(f => f.LastWriteTimeUtc))
            {
                if (total <= budget) break;
                total -= f.Length;
                try { f.Delete(); } catch { /* in use → skip it */ }
            }
        }
        catch { /* cache maintenance is never worth an exception */ }
    }
}
