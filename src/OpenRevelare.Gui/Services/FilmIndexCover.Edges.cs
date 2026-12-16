// Adapted from SpektraLab FilmLayout and FilmEdgeStock (GPL-3.0-or-later).
// Coordinates are millimetres from the first gate and the top edge of the film.
using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace OpenRevelare.Gui.Services;

internal static partial class FilmIndexCover
{
    private enum Printer { Kodak, FujiNegative, FujiSlide, Ilford, Cine, CineStill }

    private sealed record Imprint(string Text, int Dx = 0, Printer Face = Printer.Kodak,
        uint Ink = 0xffcc80, bool Light = false, bool Blocks = false);

    private static Imprint IdentifyStock(string label, bool medium)
    {
        string name = label == OpenRevelare.Core.ProductIdentity.Name ? label : label.ToUpperInvariant();
        string key = name.Replace("-", "").Replace(" ", "");
        if (key.Contains("PORTRA") && (key.Contains("NC") || key.Contains("VC")))
        {
            bool slow = key.Contains("160");
            string code = (slow ? "160" : "400") + (key.Contains("NC") ? "NC" : "VC");
            if (medium) code += slow ? "-2" : "-3";
            return new("KODAK " + code, slow ? 1275 : 1277, Ink: medium ? 0xff9c6eu : 0xffd499u, Blocks: true);
        }
        return key switch
        {
            _ when key.Contains("GOLD200") => new(medium ? "KODAK 200" : "KODAK GB 200-7", 1548, Ink: medium ? 0xffd4adu : 0xffcc80u),
            _ when key.Contains("PORTRA400") => new("KODAK PORTRA 400", 1277, Ink: medium ? 0xffd499u : 0xffcc80u),
            _ when key.Contains("PORTRA160") => new("KODAK PORTRA 160", 1534, Ink: 0xffd16e),
            _ when key.Contains("PORTRA800") => new(medium ? "KODAK PORTRA 800" : "KODAK PORTRA 800-3", 1278, Ink: 0xffbd59),
            _ when key.Contains("ULTRAMAX400") => new("KODAK GC 400", 1313, Ink: 0xffcc91),
            _ when key.Contains("EKTAR100") => new("KODAK EKTAR 100", 1307, Ink: 0xffc475),
            _ when key.Contains("EKTACHROME") => new("KODAK E100", 382, Ink: 0xfff2eb),
            _ when key.Contains("FUJI") && key.Contains("C200") => new("FUJI 200", 1550, Light: true, Ink: 0xffc482),
            _ when key.Contains("XTRA400") => new(medium ? "FUJI S-400" : "S-400", 628, Printer.FujiNegative, 0xfff291),
            _ when key.Contains("PRO400H") => new(medium ? "FUJI PRO400H" : "PRO400H", 584, Printer.FujiNegative, 0xffc736),
            _ when key.Contains("PROVIA") => new("FUJI RDPIII", Face: Printer.FujiSlide, Ink: medium ? 0xffa640u : 0xffcc52u),
            _ when key.Contains("VELVIA") => new((medium ? "FUJI " : "") + (key.Contains("50") ? "RVP50" : "RVP100"),
                Face: Printer.FujiSlide, Ink: medium ? 0xff9e2eu : 0xffe369u),
            _ when key.Contains("ACROS") => new("FUJI 100 ACROS II", Face: Printer.FujiSlide, Ink: 0xffffff),
            _ when key.Contains("HP5") => new("ILFORD HP5 PLUS", 1753, Printer.Ilford, 0xffffff),
            _ when key.Contains("TRIX") || key.Contains("400TX") => new("KODAK 400TX", Ink: 0xffffff, Light: true),
            _ when key.Contains("TMAX100") => new("KODAK 100TMX", Ink: 0xffffff),
            _ when key.Contains("CINESTILL") => new(name, Face: Printer.CineStill, Ink: 0xff7300),
            _ when key.Contains("VISION3") || key.Contains("AHU52") => new("EASTMAN " + CinemaCode(key), Face: Printer.Cine, Ink: 0xdbdbff),
            _ => new(name, Ink: medium ? 0xffcc8cu : 0xffcc80u),
        };
    }

    private static string CinemaCode(string key)
    {
        foreach (string code in new[] { "5203", "5207", "5213", "5219" })
            if (key.Contains(code)) return code;
        if (key.EndsWith("250D")) return "5207";
        if (key.EndsWith("50D")) return "5203";
        return key.EndsWith("200T") ? "5213" : "5219";
    }

    private static readonly FontFamily EdgeFont = new("Helvetica Neue, Helvetica, Arial, PingFang SC, sans-serif");

    private static void DrawEdgeText(DrawingContext ctx, Layout layout, int start, int count, string label,
        double unit)
    {
        var print = IdentifyStock(label, !layout.Perforated);
        var ink = new SolidColorBrush(Color.FromUInt32(0xff000000u | print.Ink));
        double length = count * layout.Advance / unit;
        int Frame(int i) => start + i + 1;
        if (!layout.Perforated)
        {
            // The contact-sheet layout uses a smaller rebate than the physical preview.
            double height = layout.StripH / unit;
            if (print.Face is Printer.FujiSlide or Printer.FujiNegative)
                DrawFuji120(ctx, ink, print, length, Frame(0));
            else if (print.Face == Printer.CineStill)
                Text(ctx, ink, print.Text, 4, 1.6, 1.13);
            else
                DrawKodak120(ctx, ink, print.Text, length, height, Frame(0));
            return;
        }

        if (print.Face == Printer.FujiNegative)
        {
            foreach (double edge in new[] { 0d, 35d })
            {
                double sign = edge == 0 ? 1 : -1;
                ctx.FillRectangle(Brushes.ForestGreen, new Rect(0, edge + sign * 2.83 - .165, length, .33));
                for (double x = 0; x < length; x += 38)
                    ctx.FillRectangle(Brushes.Firebrick, new Rect(x, edge + sign * 3.73 - .325, 19, .65));
            }
        }

        for (int i = 0; i < length / StandardPitch; i++)
        {
            int slot = Math.Min(count - 1, (int)Math.Round(i * StandardPitch / layout.Advance));
            int number = Frame(slot);
            if (layout.FrameW == 18) number = (number + 1) / 2;
            using var move = ctx.PushTransform(Matrix.CreateTranslation(i * StandardPitch, 0));
            if (print.Face == Printer.Cine)
            {
                ctx.FillRectangle(ink, new Rect(2.06, 34.09, 1.16, .22));
                if (i % 2 == 0) MatrixText(ctx, ink, print.Text, 12.16, 34.53, .88);
            }
            else if (print.Face == Printer.CineStill)
                Text(ctx, ink, print.Text, 5, 1.53, 1.22);
            else if (print.Face == Printer.Ilford)
            {
                using var turn = ctx.PushTransform(new Matrix(-1, 0, 0, -1, 38, 35));
                MatrixText(ctx, ink, print.Text, 8.7, 1.85, 1.50);
                for (int j = 0; j < 2; j++)
                {
                    DrawDxCode(ctx, ink, j * 19, 35, 13.06, print.Dx, number, j == 1);
                    MatrixText(ctx, ink, number + (j == 1 ? "A" : ""), j * 19 + 14.6, 34.65, j == 1 ? 1.2 : 1.6);
                }
            }
            else if (print.Face is Printer.FujiSlide or Printer.FujiNegative)
                DrawFuji135(ctx, ink, print, number);
            else DrawKodak135(ctx, ink, print, number);
        }
    }

    private static void DrawKodak135(DrawingContext ctx, IBrush ink, Imprint print, int number)
    {
        string digits = number.ToString(CultureInfo.InvariantCulture);
        double cap = print.Light ? 1.07 : 1.22;
        double baseline = print.Light ? 1.69 : 1.53;
        double stretch = print.Light ? 1 : 1.25;
        var weight = print.Light ? FontWeight.Normal : FontWeight.Bold;
        double x = print.Light ? 5.1 : 6.4;
        double end = Text(ctx, ink, print.Text, x, baseline, cap, maxWidth: 27);
        if (print.Blocks)
        {
            ctx.FillRectangle(ink, new Rect(end + .58, baseline - cap, 1.09, cap));
            ctx.FillRectangle(ink, new Rect(end + 2.1, baseline - cap, 1.09, cap));
        }
        Text(ctx, ink, digits, 35.9, baseline, cap, stretch, weight);
        if (print.Dx != 0)
        {
            DrawDxCode(ctx, ink, 0, 35, 12.7, print.Dx, number, false);
            DrawDxCode(ctx, ink, DxHalfPitch, 35, 12.7, print.Dx, number, true);
        }
        Text(ctx, ink, digits, 16, 34.86, 1.4, stretch, weight);
        Text(ctx, ink, digits + "A", 34.3, 34.16, .9, stretch, weight);
        WindArrow(ctx, ink, 33.47, 37.07, 34.72, .6, .26);
    }

    private static void DrawKodak120(DrawingContext ctx, IBrush ink, string name, double length, double height, int start)
    {
        string[] words = name.Split(' ', 2);
        bool light = name.Contains("PORTRA");
        const double period = 49.5;
        const double cap = 1.13;
        var maker = Lettering(words[0], cap);
        var model = words.Length == 2 ? Lettering(words[1], cap, light ? FontWeight.Medium : FontWeight.Bold) : null;
        double width = maker.Width * 1.3 + (model is null ? 0 : 2.5 + model.Width * 1.05);
        double fit = Math.Min(1, 35.7 / width);
        for (int i = 0; i * period < length; i++)
        {
            double x = 1 + i * period;
            double end = Text(ctx, ink, (start + i).ToString(CultureInfo.InvariantCulture), x, 1.60, cap, 1.3);
            double left = (end + x + period - width * fit) / 2;
            DrawLetters(ctx, ink, maker, left, 1.60, 1.3 * fit);
            if (model is not null) DrawLetters(ctx, ink, model, left + (maker.Width * 1.3 + 2.5) * fit, 1.60, 1.05 * fit);
        }
        for (int i = 0; i * 29 < length; i++)
        {
            double x = 1 + 29 * i;
            Triangle(ctx, ink, x, height - 1.10, 2.05, .56);
            if (i % 2 == 0) Text(ctx, ink, (start + i / 2).ToString(CultureInfo.InvariantCulture), x + 2.8, height - .54, 1.15, 1.3);
        }
    }

    private static FormattedText Lettering(string text, double cap, FontWeight weight = FontWeight.Bold) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(EdgeFont, weight: weight),
            cap / .714, Brushes.White);

    private static double Text(DrawingContext ctx, IBrush ink, string text, double x, double baseline,
        double cap, double stretch = 1, FontWeight weight = FontWeight.Bold, double maxWidth = 36)
    {
        var letters = Lettering(text, cap, weight);
        return DrawLetters(ctx, ink, letters, x, baseline, Math.Min(stretch, maxWidth / letters.Width));
    }

    private static double DrawLetters(DrawingContext ctx, IBrush ink, FormattedText letters, double x, double baseline, double stretch)
    {
        letters.SetForegroundBrush(ink);
        using var position = ctx.PushTransform(Matrix.CreateScale(stretch, 1) * Matrix.CreateTranslation(x, baseline - letters.Baseline));
        ctx.DrawText(letters, default);
        return x + letters.Width * stretch;
    }

    private static void WindArrow(DrawingContext ctx, IBrush ink, double left, double tip, double y, double head, double halfHeight)
    {
        ctx.FillRectangle(ink, new Rect(left, y - .09, tip - left - .75 * head, .18));
        Triangle(ctx, ink, tip - head, y, head, halfHeight);
    }

    private static void Triangle(DrawingContext ctx, IBrush ink, double x, double y, double width, double halfHeight)
    {
        var shape = new StreamGeometry();
        using (var arrow = shape.Open())
        {
            arrow.BeginFigure(new Point(x, y - halfHeight), true);
            arrow.LineTo(new Point(x + width, y));
            arrow.LineTo(new Point(x, y + halfHeight));
            arrow.EndFigure(true);
        }
        ctx.DrawGeometry(ink, null, shape);
    }

    private static void DrawFuji135(DrawingContext ctx, IBrush ink, Imprint print, int number)
    {
        const double pitch = .1155;
        const double row = .0984;
        const double diameter = .114;
        string n = number.ToString(CultureInfo.InvariantCulture);
        if (print.Face == Printer.FujiNegative)
        {
            for (int j = 0; j < 2; j++)
            {
                double x = j * DxHalfPitch;
                string digits = j == 0 ? n : n + "A";
                DrawDxCode(ctx, ink, x, 35, 14.1, print.Dx, number, j == 1);
                Dots(ctx, ink, FilmEdgeDots.Small, digits, x + (j == 0 ? 15.75 : 16.38), 1.6, .09, row, diameter, 10);
                Dots(ctx, ink, FilmEdgeDots.Small, digits, x + (j == 0 ? 15.25 : 16.10), j == 0 ? 34.69 : 34.59, .09, row, diameter, 10);
            }
            Dots(ctx, ink, FilmEdgeDots.Names, print.Text, 5.5, 1.50, pitch, row, diameter, 9);
            WindArrow(ctx, ink, 33.6, 34.85, 34, .55, .30);
            return;
        }

        Dots(ctx, ink, FilmEdgeDots.Numbers, n, 1, 1.80, pitch, row, diameter, 14);
        Dots(ctx, ink, FilmEdgeDots.Numbers, n, 1.1, 34.73, pitch, row, diameter, 14);
        Dots(ctx, ink, FilmEdgeDots.Names, print.Text.Replace(" II", " Ⅱ"), 17, 1.77, pitch, row, diameter, 9, space: 10);
        Pattern(ctx, ink, ["###", "..#", ".##", "..#", "###"], 15.75, 34.6, .135, row, diameter);
        Pattern(ctx, ink, [".##", "#..", "###", "#.#", "###"], 16.29, 34.6, .135, row, diameter);
        Pattern(ctx, ink, FilmEdgeDots.Arrow, 17.05, 34.60, pitch, row, diameter);
        Dots(ctx, ink, FilmEdgeDots.Small, n + "A", 19.88, 34.60, pitch, row, diameter, 10);
    }

    private static void DrawFuji120(DrawingContext ctx, IBrush ink, Imprint print, double length, int start)
    {
        string[] words = print.Text.Split(' ', 2);
        double Line(string text, double x) => Dots(ctx, ink, FilmEdgeDots.Matrix, text, x, 1.6, .161, .148, .15, 6);
        for (int i = 0; i * 41.1 < length; i++)
        {
            double x = 8 + i * 41.1;
            int number = start + i;
            string before = number % 2 == 0 ? words[0] : ((start * 31) % 1000).ToString("000", CultureInfo.InvariantCulture);
            Line(before, x - 3.7 - before.Length * .966);
            double marker = Line(number.ToString(CultureInfo.InvariantCulture), x) + 1.45;
            Pattern(ctx, ink, FilmEdgeDots.Tack, marker, 1.6, .161, .148, .15);
            Line(words[^1], marker + 4.95);
            if (print.Dx == 584) Dots(ctx, ink, FilmEdgeDots.Matrix, "EFCDCD", marker + 18.15, 1.6, .1155, .0984, .114, 6);
        }
    }

    private static void MatrixText(DrawingContext ctx, IBrush ink, string text, double x, double baseline, double cap)
    {
        double pitch = cap / 7;
        Dots(ctx, ink, FilmEdgeDots.Matrix, text.Replace('0', 'O'), x, baseline, pitch, pitch, pitch, 6, squares: true);
    }

    private static double Dots(DrawingContext ctx, IBrush ink, Dictionary<char, string[]> face, string text,
        double x, double baseline, double pitch, double row, double diameter, int advance, int space = 4, bool squares = false)
    {
        foreach (char c in text.Replace("III", "Ⅲ"))
        {
            if (face.TryGetValue(c, out var pattern))
                Pattern(ctx, ink, pattern, x, baseline, pitch, row, diameter, squares);
            x += (c == ' ' ? space : advance) * pitch;
        }
        return x - pitch;
    }

    private static void Pattern(DrawingContext ctx, IBrush ink, string[] glyph, double x, double baseline,
        double pitch, double row, double diameter, bool squares = false)
    {
        double radius = diameter / 2;
        for (int y = 0; y < glyph.Length; y++)
        for (int column = 0; column < glyph[y].Length; column++)
        {
            if (glyph[y][column] != '#') continue;
            double left = x + column * pitch;
            double top = baseline - diameter - (glyph.Length - 1 - y) * row;
            if (squares) ctx.FillRectangle(ink, new Rect(left, top, diameter, diameter));
            else ctx.DrawEllipse(ink, null, new Point(left + radius, top + radius), radius, radius);
        }
    }
}
