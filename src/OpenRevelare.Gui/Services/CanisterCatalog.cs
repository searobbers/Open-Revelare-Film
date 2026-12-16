using System.Collections.Concurrent;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OpenRevelare.Core;
using OpenRevelare.Gui.Interop;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenRevelare.Gui.Services;

internal static class CanisterCatalog
{
    internal sealed record Attributes(string Manufacturer, string FilmType, int? Iso);

    internal sealed record Stock(string Id, string Name, Attributes Attrs, string[] Tags, string Notes, string Original)
    {
        internal bool HasArtwork => !string.IsNullOrEmpty(Original);
        internal bool Matches(string type, string gauge) => TypeKey == type && Tags.Contains(gauge);

        internal string EnglishBrand => Attrs.Manufacturer switch
        {
            "岳CrystalFilm" => "CrystalFilm",
            "乐凯LUCKY" => "Lucky",
            "喏斯ROSFILM" => "ROSFILM",
            "菲林啃噬者" => "",
            "Ilford" when Name.StartsWith("HARMAN ", StringComparison.OrdinalIgnoreCase) => "Harman",
            "Kodak" when Name == "QuickSnap" => "Fujifilm",
            _ => Attrs.Manufacturer,
        };

        internal string DisplayName => WithBrand(Name, EnglishBrand);

        internal bool MatchesModel(string? model) =>
            string.Equals(model, Name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(model, DisplayName, StringComparison.OrdinalIgnoreCase);

        public string TypeKey => Attrs.FilmType switch
        {
            "彩色负片" => "color-negative",
            "彩色反转片" => "color-positive",
            "黑白负片" => "mono-negative",
            "黑白反转片" => "mono-positive",
            _ => "",
        };
    }

    private sealed record CatalogData(Stock[] Items);
    internal sealed record Cutout(byte[] Rgba, int Width, int Height)
    {
        internal Bitmap ToBitmap() => BitmapConvert.ToRgbaOverlay(Rgba, Width, Height);
    }
    private static readonly Lazy<CatalogData> Data = new(() =>
    {
        using var file = Open("index.json");
        return JsonSerializer.Deserialize<CatalogData>(file, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    });

    internal static IEnumerable<Stock> Stocks
    {
        get
        {
            var edits = Settings.Current.FilmStockEdits;
            foreach (var item in Data.Value.Items)
                if (!edits.ContainsKey(item.Id)) yield return item;
            foreach (var stock in edits.Values) yield return stock;
        }
    }

    internal static Stock Custom(string name, string type, string gauge) =>
        new(Guid.NewGuid().ToString("N"), name, new Attributes("", type, null), [gauge], "", "");

    internal static void Save(Stock stock)
    {
        // Replace the dictionary as a unit. Previews can read the catalog on a worker thread.
        Settings.Current.FilmStockEdits = new(Settings.Current.FilmStockEdits) { [stock.Id] = stock };
        Settings.Save();
    }

    internal static Stock? Find(string? id) => id is null ? null : Stocks.FirstOrDefault(s => s.Id == id);

    internal static string BrandedName(string? model, Project.RollCanister? canister) =>
        BrandedName(model, canister?.LibraryId, canister?.FilmType);

    internal static string BrandedName(string? model, string? libraryId, string? filmType)
    {
        model = model?.Trim() ?? "";
        var linked = Find(libraryId);
        if (linked is not null)
        {
            if (model.Length == 0 || linked.MatchesModel(model)) return linked.DisplayName;
            // Project files keep the stock name they were saved with, even after a catalog edit.
            if (Settings.Current.FilmStockEdits.ContainsKey(linked.Id)) return model;
            return WithBrand(model, linked.EnglishBrand);
        }
        if (model.Length == 0) return model;

        // Old projects can have just a typed model. Shared model names such as C200
        // only identify a brand when the matching entries agree.
        var brands = Stocks.Where(stock => (string.IsNullOrEmpty(filmType) || stock.TypeKey == filmType) && stock.MatchesModel(model))
            .Select(stock => stock.EnglishBrand).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        return brands.Length == 1 ? WithBrand(model, brands[0]) : model;
    }

    private static string WithBrand(string label, string brand)
    {
        if (brand.Length == 0) return label;
        for (int offset = 0; (offset = label.IndexOf(brand, offset, StringComparison.OrdinalIgnoreCase)) >= 0; offset++)
        {
            int after = offset + brand.Length;
            if ((offset == 0 || !char.IsAsciiLetterOrDigit(label[offset - 1])) &&
                (after == label.Length || !char.IsAsciiLetterOrDigit(label[after])))
                return label;
        }
        return $"{brand} {label}";
    }

    internal static Bitmap? LoadArtwork(Stock? stock, int? displaySize = null)
        => stock is { HasArtwork: true } ? LoadCutout(stock, displaySize).ToBitmap() : null;

    // The picker shows the same embedded artwork on every visit. Only keep its
    // small RGBA cutouts, never the decoded 4K originals or a window-owned bitmap.
    private static readonly ConcurrentDictionary<string, Cutout> PickerPreviews = new();
    internal static Cutout PickerPreview(Stock stock)
        => PickerPreviews.GetOrAdd(Path.GetFileName(stock.Original), static name => ReadCutout(name, 192, false));

    private static readonly Lazy<Cutout> EmptyCanister = new(() => ReadCutout("empty-canister-135.png", 1200, spool: false));
    internal static Bitmap LoadEmptyCanister() => EmptyCanister.Value.ToBitmap();

    private static readonly Lazy<Cutout> EmptySpool = new(() => ReadCutout("empty-spool-120.png", 1200, true));
    internal static Bitmap LoadEmptySpool() => EmptySpool.Value.ToBitmap();

    internal static Cutout LoadCutout(Stock stock, int? displaySize = null)
        => ReadCutout(Path.GetFileName(stock.Original), displaySize, false);

    private static Cutout ReadCutout(string name, int? displaySize, bool spool)
    {
        using var file = Open(name);
        var options = new DecoderOptions { TargetSize = displaySize is int edge ? new Size(edge, edge) : null };
        using var image = Image.Load<Rgba32>(options, file);
        var pixels = new Rgba32[image.Width * image.Height];
        image.CopyPixelDataTo(pixels);
        // The empty spool has a white opening through its centre, disconnected
        // from the backdrop. Its black plastic has no white label to protect.
        if (spool)
            for (int i = 0; i < pixels.Length; i++)
            {
                ref var p = ref pixels[i];
                int light = Math.Min(p.R, Math.Min(p.G, p.B));
                p.A = (byte)Math.Clamp((227 - light) * 6, 0, 255);
            }
        return RenderCutout(pixels, image.Width, image.Height);
    }

    private static Stream Open(string name) => AssetLoader.Open(new Uri($"avares://OpenRevelare/Assets/canisters/{name}"));

    // Key only the near-white exterior of opaque source images. The original alpha and white
    // printing inside the artwork are preserved. The bounds use the visible subject so the
    // connection guides line up with the actual canister across different source crops.
    private static Cutout RenderCutout(Rgba32[] pixels, int width, int height)
    {
        var edges = new List<int>(2 * (width + height));
        for (int x = 0; x < width; x++)
        {
            edges.Add(x);
            edges.Add((height - 1) * width + x);
        }
        for (int y = 1; y < height - 1; y++)
        {
            edges.Add(y * width);
            edges.Add(y * width + width - 1);
        }

        if (edges.Count(i => pixels[i].A < 24) < edges.Count / 2)
        {
            var queue = new Queue<int>();
            foreach (int edge in edges) Visit(edge);
            while (queue.TryDequeue(out int i))
            {
                if (i % width > 0) Visit(i - 1);
                if (i % width < width - 1) Visit(i + 1);
                if (i >= width) Visit(i - width);
                if (i < pixels.Length - width) Visit(i + width);
            }

            void Visit(int i)
            {
                var pixel = pixels[i];
                if (pixel.A == 0) return;
                int low = Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
                int high = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
                if (low < 228 || high - low > 20) return;
                pixels[i].A = 0;
                queue.Enqueue(i);
            }
        }

        int left = width, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            if (pixels[y * width + x].A < 24) continue;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        if (right < left) return new Cutout(new byte[4], 1, 1);
        int w = right - left + 1, h = bottom - top + 1;
        byte[] rgba = new byte[w * h * 4];
        var target = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Rgba32>(rgba);
        for (int y = 0; y < h; y++)
            pixels.AsSpan((top + y) * width + left, w).CopyTo(target[(y * w)..]);
        return new Cutout(rgba, w, h);
    }
}
