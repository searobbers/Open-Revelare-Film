using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenRevelare.Core;
using OpenRevelare.Gui.Controls;
using OpenRevelare.Gui.Interop;
using OpenRevelare.Gui.Models;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenRevelare.Gui.Services;

/// <summary>Draws the full roll index and its single-strip library preview.</summary>
internal static partial class FilmIndexCover
{
    // 135 geometry and the default index layout follow Judian99/film-index-generator.
    private const double StandardWidth = 36;
    private const double StandardPitch = 38;
    private const double SprocketPitch = 4.75;
    private const double HoleWidth = 1.98;
    private const double HoleHeight = 2.80;
    private const double SprocketInset = 2.00;
    private const double SheetInset = StandardWidth * .18;
    private const double RowGap = StandardWidth * .14;
    private const int StandardVisibleFrames = 4;
    private const double PreviewInset = 2;
    private const double PreviewHeight = 48;
    private const double PreviewCanisterWidth = 27;
    private const double PreviewLeaderShoulder = 12;
    private static readonly Layout ReferenceLayout = Plan("135") with { Leader = 44 };
    private static Layout PreviewLayout(string format)
    {
        var layout = Plan(format);
        if (!layout.Perforated)
            return layout with { FrameW = 56 * layout.FrameW / layout.FrameH, FrameH = 56, Band = 2.5, Gap = 3, Inset = 2 };
        // Two half-frame exposures share the same eight perforations as a full frame.
        if (layout.FrameW == 18) return layout with { Gap = 1, Leader = 44 };
        if (layout.FrameW != 36) return layout with { Leader = 44 };
        return layout with { FrameW = 36.25, FrameH = 24.3, Band = 5.35, Gap = 1.75, Leader = 44 };
    }
    private static readonly IBrush BlackFilm = new SolidColorBrush(Color.FromRgb(6, 6, 6));
    private static readonly IBrush IndexFilm = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = new GradientStops
        {
            new(Color.FromRgb(35, 30, 25), 0),
            new(Color.FromRgb(22, 19, 17), .12),
            new(Color.FromRgb(25, 21, 18), .5),
            new(Color.FromRgb(21, 18, 16), .88),
            new(Color.FromRgb(36, 31, 26), 1),
        },
    };
    private static double PreviewWidth => PreviewInset * 2 + PreviewCanisterWidth
        + ReferenceLayout.RowWidth(StandardVisibleFrames, ReferenceLayout.Leader);
    internal static double PreviewAspect => PreviewWidth / PreviewHeight;
    private static readonly string[] CanisterColors = ["#C87B35", "#B64343", "#3D865C", "#3C72A3", "#9170A1", "#C6A34A"];
    private const int DxModules = 31;
    private const double DxHalfPitch = 4 * SprocketPitch;
    private const double DxBandHeight = 2.17;

    internal sealed record Layout(double FrameW, double FrameH, double Gap, int Columns, int FirstColumns,
                                  double CanisterSpace, double Leader, double Inset, double Band, bool Perforated)
    {
        public double StripH => FrameH + Band * 2;
        public double Advance => FrameW + Gap;
        public double RowWidth(int frames, double leader) => Inset * 2 + frames * Advance - Gap + leader;
    }

    private sealed record Row(Rect Strip, int Start, int Count, double Leader, double LeadingFilm);

    internal const string CacheFormatPrefix = ProductIdentity.Name + " film index: ";
    private const string LegacyCacheFormatPrefix = "OpenRevelare film index: ";

    internal static Layout Plan(string format)
    {
        string key = format.Trim().ToLowerInvariant().Replace('×', 'x');
        if (key.StartsWith("120", StringComparison.Ordinal) || key.StartsWith("220", StringComparison.Ordinal))
        {
            (double ratio, int columns) = key[3..].Trim(' ', '(', ')') switch
            {
                "645" or "6x4.5" => (41.5 / 56, 4),
                "6x7" => (69.5 / 56, 2),
                "6x9" => (84.0 / 56, 2),
                "6x12" => (2, 3),
                "6x17" => (3, 2),
                _ => (1, 3),
            };
            double height = StandardWidth / ratio;
            return new Layout(StandardWidth, height, height * .085, columns, columns - 1, StandardWidth + height * .085, 0,
                              height * .05, height * .034, false);
        }

        double frameW = key switch
        {
            "135 half-frame" or "half" or "半格" => 18,
            "135 square" => 24,
            "135 xpan" or "xpan" => 65,
            "135-69" or "84x24" => 84,
            _ => StandardWidth,
        };
        const double normalFrameArea = 6 * StandardWidth + 5 * (StandardPitch - StandardWidth);
        bool half = frameW == 18;
        double gap = half ? (normalFrameArea - 12 * frameW) / 11 : StandardPitch - StandardWidth;
        int count = half ? 12 : (int)((normalFrameArea + gap) / (frameW + gap));
        double leader = half ? 2 * (frameW + gap) : StandardPitch;
        int firstColumns = half ? 10 : Math.Max(1, (int)((normalFrameArea - leader + gap) / (frameW + gap)));
        return new Layout(frameW, 24, gap, count, firstColumns, leader, leader, StandardWidth * (.085 - .04),
                          (35.0 - 24) / 2, true);
    }

    internal static RenderTargetBitmap Compose(IReadOnlyList<ImageBuffer?> frames, RollNotes notes, string rollId,
        int maxEdge, bool exporting = false)
    {
        ArgumentOutOfRangeException.ThrowIfZero(frames.Count);
        Layout layout = Plan(notes.Format);
        var canister = Canister(notes, rollId, frames.Count, !layout.Perforated);
        using var artwork = canister.LibraryArtwork ?? canister.Artwork;
        var guides = FilmConnectionGuides.From(notes.Canister);
        Rect box = exporting
            ? CanisterBounds(canister, guides, layout.StripH, new Point(SheetInset, SheetInset))
            : new Rect(SheetInset, SheetInset, layout.CanisterSpace - RowGap / 2, layout.StripH);
        var rows = IndexRows(layout, frames.Count, attachment: exporting ? (box, guides.TopIn(box)) : null);
        double width = Math.Max(rows.Max(row => row.Strip.Right), box.Right) + SheetInset;
        double height = Math.Max(rows[^1].Strip.Bottom, box.Bottom) + SheetInset;
        double pixel = Math.Max(width, height) / maxEdge;
        string label = FilmLabel(notes);
        return Render(width, height, maxEdge, (ctx, images) =>
        {
            var paper = new SolidColorBrush(Color.FromRgb(247, 241, 230));
            var paperLines = new SolidColorBrush(Color.FromArgb(9, 45, 40, 32));
            ctx.FillRectangle(paper, new Rect(0, 0, width + pixel, height + pixel));
            for (double y = 0; y < height; y += 18.0 * StandardWidth / 420)
                ctx.FillRectangle(paperLines, new Rect(0, y, width, pixel));
            if (!exporting) canister.Draw(ctx, box);
            foreach (var row in rows)
                DrawRow(ctx, row.Strip, layout, row.Start, row.Count, row.Leader, label,
                    (index, slot) => DrawFrame(ctx, frames[index], slot, images), fullIndex: true,
                    leadingFilm: row.LeadingFilm, squareStart: exporting && row.Start == 0);
            if (exporting) canister.Draw(ctx, box);
        });
    }

    // Retain separate photos. A single bitmap for a long roll exceeds GPU texture
    // limits, and changing the gauge must never bake the previous gate into a photo.
    internal static FilmStrip CreateStrip(Bitmap?[] photos, RollNotes notes, string rollId)
    {
        var layout = PreviewLayout(notes.Format);
        var canister = Canister(notes, rollId, photos.Length, !layout.Perforated, displaySize: 1200);
        var (box, strip, width, height) = PreviewGeometry(canister, notes, photos.Length, layout);
        var label = FilmLabel(notes);
        return new FilmStrip(photos, canister.LibraryArtwork ?? canister.Artwork, new Size(width, height), strip.Left,
            ctx => canister.Draw(ctx, box),
            ctx => DrawRow(ctx, strip, layout, 0, photos.Length, layout.Leader, label,
                (index, slot) =>
                {
                    if (photos[index] is { } photo) FitPhoto(ctx, photo, slot);
                }, fullIndex: false, leaderShoulder: layout.Perforated ? PreviewLeaderShoulder : 0));
    }

    internal static double ReferenceWidth => PreviewWidth;

    private static (Rect Box, Rect Strip, double Width, double Height) PreviewGeometry(
        RollCanisterPreview canister, RollNotes notes, int count, Layout layout)
    {
        var guides = FilmConnectionGuides.From(notes.Canister);
        Rect box = CanisterBounds(canister, guides, layout.StripH, new Point(PreviewInset, PreviewInset));
        double height = Math.Max(PreviewHeight, box.Height + 2 * PreviewInset);
        box = new Rect(box.X, (height - box.Height) / 2, box.Width, box.Height);
        var strip = new Rect(guides.TopIn(box), new Size(layout.RowWidth(count, layout.Leader), layout.StripH));
        double width = Math.Max(PreviewWidth, Math.Max(box.Right, strip.Right) + PreviewInset);
        return (box, strip, width, height);
    }

    private static Rect CanisterBounds(RollCanisterPreview canister, FilmConnectionGuides guides,
        double filmHeight, Point origin)
    {
        double height = filmHeight / guides.Span;
        return new Rect(origin, new Size(height * canister.ArtworkAspect, height));
    }

    internal static void DrawConnectionSample(DrawingContext ctx, Point topLeft, double filmHeight, bool mediumFormat)
    {
        var layout = PreviewLayout(mediumFormat ? "120" : "135");
        double scale = filmHeight / layout.StripH;
        using var transform = ctx.PushTransform(Matrix.CreateScale(scale, scale)
            * Matrix.CreateTranslation(topLeft.X, topLeft.Y));
        var strip = new Rect(0, 0, 26, layout.StripH);
        ctx.FillRectangle(BlackFilm, strip);
        if (layout.Perforated) DrawSprockets(ctx, strip, layout, 0);
    }

    // Recover preview pixels from a matching cached film index when upgrading the library.
    // The JPEG keeps the finished crops even if the originals are offline.
    internal static ImageBuffer?[]? ReadCachedFrames(string path, string format, int frameCount, IReadOnlyList<int> indices)
    {
        if (frameCount <= 0) return null;
        bool halfFrame = Plan(format).FrameW == 18;
        using var jpeg = SixLabors.ImageSharp.Image.Load<Rgb24>(path);
        if (jpeg.Metadata.ExifProfile is { } exif
            && exif.TryGetValue(ExifTag.UserComment, out var comment))
        {
            string text = comment.Value.Text;
            if (text.StartsWith(CacheFormatPrefix, StringComparison.Ordinal))
                format = text[CacheFormatPrefix.Length..];
            else if (text.StartsWith(LegacyCacheFormatPrefix, StringComparison.Ordinal))
                format = text[LegacyCacheFormatPrefix.Length..];
        }
        Layout layout = Plan(format);
        var rows = IndexRows(layout, frameCount);
        var (width, height) = IndexSize(rows);
        double scale = SheetStore.MaxLong / Math.Max(width, height);
        if (jpeg.Width != (int)Math.Ceiling(width * scale) || jpeg.Height != (int)Math.Ceiling(height * scale))
        {
            rows = IndexRows(layout, frameCount, initialLeader: true);
            (width, height) = IndexSize(rows);
            scale = SheetStore.MaxLong / Math.Max(width, height);
            if (jpeg.Width != (int)Math.Ceiling(width * scale) || jpeg.Height != (int)Math.Ceiling(height * scale))
                return null;
        }
        if (jpeg.Width < 3 || jpeg.Height < 3) return null;
        Rgb24 paper = jpeg[2, 2];
        if (paper.R < 235 || paper.G < 225 || paper.B < 211 || paper.R - paper.B is < 9 or > 25) return null;

        var photos = new ImageBuffer?[frameCount];
        foreach (int index in indices)
        {
            Row row = rows.Last(r => r.Start <= index);
            int x = (int)Math.Ceiling((row.Strip.X + layout.Inset + (index - row.Start) * layout.Advance) * scale);
            int y = (int)Math.Ceiling((row.Strip.Y + layout.Band) * scale);
            int w = (int)Math.Floor(layout.FrameW * scale) - 1;
            int h = (int)Math.Floor(layout.FrameH * scale) - 1;
            if (w <= 0 || h <= 0) continue;
            var frame = new ImageBuffer(w, h);
            jpeg.ProcessPixelRows(accessor =>
            {
                for (int i = 0; i < h; i++)
                {
                    var pixels = accessor.GetRowSpan(y + i).Slice(x, w);
                    for (int j = 0; j < pixels.Length; j++)
                    {
                        int offset = (i * w + j) * 3;
                        var pixel = pixels[j];
                        frame.Data[offset] = pixel.R / 255f;
                        frame.Data[offset + 1] = pixel.G / 255f;
                        frame.Data[offset + 2] = pixel.B / 255f;
                    }
                }
            });
            // Old full-frame sheets rotated portrait shots clockwise to fit.
            // Undo that rotation when the user relabels the roll as half-frame.
            photos[index] = halfFrame && w > h ? Core.Geometry.ApplyOrientation(frame, 3, false, false) : frame;
        }
        return photos;
    }

    private static List<Row> IndexRows(Layout layout, int frameCount, bool initialLeader = false,
        (Rect Artwork, Point Seam)? attachment = null)
    {
        var rows = new List<Row>();
        double columnX = attachment?.Artwork.Right ?? SheetInset;
        double firstY = attachment?.Seam.Y ?? SheetInset;
        for (int start = 0; start < frameCount;)
        {
            bool first = start == 0;
            int count = Math.Min(first && attachment is null && (!initialLeader || layout.Perforated)
                                     ? layout.FirstColumns : layout.Columns,
                                 frameCount - start);
            double leader = !initialLeader && start + count == frameCount ? layout.Leader : 0;
            double x = columnX;
            double leadingFilm = 0;
            if (first)
            {
                x = attachment?.Seam.X ?? SheetInset + (initialLeader ? layout.Leader : layout.CanisterSpace);
                if (attachment is not null)
                    leadingFilm = columnX - x;
            }
            double y = firstY + rows.Count * (layout.StripH + RowGap);
            var strip = new Rect(x, y, layout.RowWidth(count, leader) + leadingFilm, layout.StripH);
            rows.Add(new Row(strip, start, count, leader, leadingFilm));
            start += count;
        }
        return rows;
    }

    private static (double Width, double Height) IndexSize(List<Row> rows) =>
        (rows.Max(row => row.Strip.Right) + SheetInset, rows[^1].Strip.Bottom + SheetInset);

    private static string FilmLabel(RollNotes notes)
    {
        string label = CanisterCatalog.BrandedName(notes.FilmStock, notes.Canister);
        return label.Length == 0 ? ProductIdentity.Name : label;
    }

    private static RollCanisterPreview Canister(RollNotes notes, string rollId, int frameCount, bool mediumFormat, int? displaySize = null)
    {
        Project.RollCanister canister = notes.Canister ?? FallbackCanister(rollId);
        var libraryArtwork = canister.UseLibraryImage ? CanisterCatalog.LoadArtwork(CanisterCatalog.Find(canister.LibraryId), displaySize) : null;
        return new RollCanisterPreview
        {
            Film = FilmLabel(notes), Date = notes.DevDate, Process = notes.DevProcess, Count = frameCount,
            MediumFormat = mediumFormat, Silver = canister.Style == "silver",
            Accent = Color.TryParse(canister.Color, out var accent) ? accent : Color.Parse("#C87B35"),
            LibraryArtwork = libraryArtwork,
            Artwork = libraryArtwork is null && canister.UseImage ? RollCanisterPreview.LoadArtwork(canister.LabelImage) : null,
        };
    }

    private static RenderTargetBitmap Render(double width, double height, int maxEdge,
        Action<DrawingContext, List<WriteableBitmap>> draw)
    {
        double scale = maxEdge / Math.Max(width, height);
        var size = new PixelSize((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale));
        var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        var images = new List<WriteableBitmap>();
        try
        {
            using DrawingContext ctx = bitmap.CreateDrawingContext();
            using var transform = ctx.PushTransform(Matrix.CreateScale(scale, scale));
            using var options = ctx.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
            draw(ctx, images);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
        finally
        {
            foreach (WriteableBitmap image in images) image.Dispose();
        }
    }

    internal static Project.RollCanister FallbackCanister(string rollId)
    {
        // Vary the fallback by roll while keeping it stable across regenerations and launches.
        byte[] sample = SHA256.HashData(Encoding.UTF8.GetBytes(rollId));
        return new(Color: CanisterColors[sample[0] % CanisterColors.Length],
                   Style: (sample[1] & 1) == 0 ? "black" : "silver");
    }

    private static void DrawRow(DrawingContext ctx, Rect strip, Layout layout,
                                int start, int count, double leader, string label, Action<int, Rect> drawFrame,
                                bool fullIndex, double leaderShoulder = 0,
                                double leadingFilm = 0, bool squareStart = false)
    {
        var outline = StripOutline(strip, leader, leaderShoulder, layout.Perforated, squareStart || !fullIndex);
        if (leader > 0)
            outline.Transform = new MatrixTransform(new Matrix(1, 0, 0, -1, 0, strip.Top + strip.Bottom));
        if (fullIndex)
        {
            using var shadow = ctx.PushTransform(Matrix.CreateTranslation(0, .65));
            ctx.DrawGeometry(new SolidColorBrush(Color.FromArgb(53, 25, 20, 12)),
                new Pen(new SolidColorBrush(Color.FromArgb(19, 25, 20, 12)), 1.8), outline);
        }
        ctx.DrawGeometry(fullIndex ? IndexFilm : BlackFilm, null, outline);
        using var clip = ctx.PushGeometryClip(outline);
        if (leader > 0 && fullIndex)
            ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(6, 5, 4)),
                new Rect(strip.Right - leader, strip.Y, leader, strip.Height));
        double firstX = strip.X + layout.Inset + leadingFilm;
        for (int i = 0; i < count; i++)
        {
            var slot = new Rect(firstX + i * layout.Advance, strip.Y + layout.Band, layout.FrameW, layout.FrameH);
            drawFrame(start + i, slot);
        }
        double unit = layout.Perforated ? 1 : layout.FrameH / 56;
        using (ctx.PushTransform(Matrix.CreateScale(unit, unit) * Matrix.CreateTranslation(firstX, strip.Top)))
            DrawEdgeText(ctx, layout, start, count, label, unit);
        if (layout.Perforated) DrawSprockets(ctx, strip, layout, leader - leaderShoulder, leadingFilm);
    }

    private static StreamGeometry StripOutline(Rect strip, double leader, double leaderShoulder, bool perforated, bool squareStart)
    {
        var outline = new StreamGeometry();
        using var path = outline.Open();
        double x = strip.X, y = strip.Y, right = strip.Right, bottom = strip.Bottom;
        double r = StandardWidth * (perforated ? .015 : .004);
        double startRadius = squareStart ? 0 : r;
        path.BeginFigure(new Point(x, y + startRadius), true);
        if (!squareStart) path.QuadraticBezierTo(new Point(x, y), new Point(x + r, y));
        if (leader > 0)
        {
            double cutY = y + strip.Height * .48;
            double foot = right - leader + leaderShoulder;
            double curveW = cutY - y;
            double tongue = r * 3;
            path.LineTo(new Point(foot, y));
            path.CubicBezierTo(new Point(foot + curveW / 2, y), new Point(foot + curveW / 2, cutY),
                               new Point(foot + curveW, cutY));
            path.LineTo(new Point(right - tongue, cutY));
            path.QuadraticBezierTo(new Point(right, cutY), new Point(right, cutY + tongue));
            path.LineTo(new Point(right, bottom - tongue));
            path.QuadraticBezierTo(new Point(right, bottom), new Point(right - tongue, bottom));
        }
        else
        {
            path.LineTo(new Point(right - r, y));
            path.QuadraticBezierTo(new Point(right, y), new Point(right, y + r));
            path.LineTo(new Point(right, bottom - r));
            path.QuadraticBezierTo(new Point(right, bottom), new Point(right - r, bottom));
        }
        path.LineTo(new Point(x + startRadius, bottom));
        if (!squareStart) path.QuadraticBezierTo(new Point(x, bottom), new Point(x, bottom - r));
        path.EndFigure(true);
        return outline;
    }

    private static void DrawFrame(DrawingContext ctx, ImageBuffer? frame, Rect slot, List<WriteableBitmap> images)
    {
        if (frame is null)
        {
            ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(29, 27, 23)), slot);
            return;
        }

        if (frame.Width != frame.Height && (frame.Width < frame.Height) != (slot.Width < slot.Height))
            frame = Core.Geometry.ApplyOrientation(frame, 1, false, false);
        var image = BitmapConvert.ToBitmap(frame);
        images.Add(image);
        FitPhoto(ctx, image, slot);
    }

    private static void FitPhoto(DrawingContext ctx, Bitmap image, Rect slot)
    {
        double ratio = Math.Min(slot.Width / image.Size.Width, slot.Height / image.Size.Height);
        double width = image.Size.Width * ratio, height = image.Size.Height * ratio;
        ctx.DrawImage(image, new Rect(slot.Center.X - width / 2, slot.Center.Y - height / 2, width, height));
    }

    private static void DrawSprockets(DrawingContext ctx, Rect strip, Layout layout, double leader, double leadingFilm = 0)
    {
        var hole = new SolidColorBrush(Color.FromRgb(244, 237, 223));
        double first = strip.X + leadingFilm + layout.Inset - layout.Gap / 2 + (SprocketPitch - HoleWidth) / 2;
        while (first - SprocketPitch >= strip.X) first -= SprocketPitch;
        if (first < strip.X) first += SprocketPitch;
        const double r = .50;
        for (double x = first; x + HoleWidth <= strip.Right + 1e-6; x += SprocketPitch)
        {
            ctx.DrawRectangle(hole, null, new Rect(x, strip.Y + SprocketInset, HoleWidth, HoleHeight), r, r);
            if (x + HoleWidth <= strip.Right - leader + HoleWidth * .75)
                ctx.DrawRectangle(hole, null, new Rect(x, strip.Bottom - SprocketInset - HoleHeight, HoleWidth, HoleHeight), r, r);
        }
    }

    private static void DrawDxCode(DrawingContext ctx, IBrush ink, double x, double bottom, double width,
        int stockCode, int frame, bool suffix)
    {
        uint payload = (uint)((stockCode >> 4) << 15 | (stockCode & 15) << 10 | Math.Clamp(frame, 0, 63) << 4);
        if (suffix) payload |= 1u << 3;
        payload |= (uint)(System.Numerics.BitOperations.PopCount(payload) & 1) << 1;
        const uint clock = 0b11111_01010101010101010101010_111;
        uint data = 0b10101u << 26 | payload << 3 | 0b101u;
        double module = width / DxModules;
        DrawTrack(clock, bottom - DxBandHeight, 1.31);
        DrawTrack(data, bottom - .87, .87);

        void DrawTrack(uint row, double top, double height)
        {
            int bit = DxModules - 1;
            while (bit >= 0)
            {
                if ((row & (1u << bit)) == 0) { bit--; continue; }
                int first = bit;
                while (bit >= 0 && (row & (1u << bit)) != 0) bit--;
                ctx.FillRectangle(ink, new Rect(x + (DxModules - 1 - first) * module, top, (first - bit) * module, height));
            }
        }
    }

}
