using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenRevelare.Gui.Controls;
using OpenRevelare.Gui.Services;
using IconPath = Avalonia.Controls.Shapes.Path;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private Cursor? _eyedropperCursor;

    private static bool IsEyedropperMode(SampleMode mode) =>
        mode is SampleMode.FilmBase or SampleMode.DMax or SampleMode.NeutralGrey or SampleMode.DisplayNeutral;

    private void ShowEyedropperCursor(SampleMode mode)
    {
        var icon = (Icon)ToggleFor(mode)!.Content!;
        var size = new Size(double.IsNaN(icon.Width) ? 16 : icon.Width,
                            double.IsNaN(icon.Height) ? 16 : icon.Height);
        var glyph = new IconPath
        {
            Data = icon.Data,
            Stroke = (IBrush)this.FindResource(ActualThemeVariant, "TextDimBrush")!,
            StrokeThickness = icon.StrokeThickness,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
        };
        glyph.Measure(size);
        glyph.Arrange(new Rect(size));

        // AppKit sizes custom cursor images in points. The other platforms use device pixels.
        double scale = OperatingSystem.IsMacOS() ? 1 : RenderScaling;
        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(size, scale), new Vector(96 * scale, 96 * scale));
        bitmap.Render(glyph);
        var hotspot = PixelPoint.FromPoint(new Point(2, 14), scale);
        var previous = _eyedropperCursor;
        Overlay.Cursor = _eyedropperCursor = new Cursor(bitmap, hotspot);
        previous?.Dispose();
    }

    private void OnSampleFilmBaseClick(object? sender, RoutedEventArgs e) =>
        ToggleSampling(sender, SampleMode.FilmBase,
            Vm?.IsPositiveFilm == true
                ? Loc.T("点击光源透光区取样。按 Esc 取消。")
                : Loc.T("片基采样：在负片上点击最亮的橙色片基。按 Esc 取消。"),
            useNegative: true);

    private void OnSampleDMaxClick(object? sender, RoutedEventArgs e) =>
        ToggleSampling(sender, SampleMode.DMax,
            Vm?.IsPositiveFilm == true
                ? Loc.T("点击未曝光黑片基取样。按 Esc 取消。")
                : Loc.T("高光采样：在负片上点击最暗处（正片高光）。按 Esc 取消。"),
            useNegative: true);

    private void SampleEyedropperAt(Point point)
    {
        if (Vm is not { IsBusy: false } vm || NormFromOverlay(point) is not { X: >= 0 and < 1, Y: >= 0 and < 1 } hit)
            return;

        var mode = _mode;
        // Map the click while the negative is still visible so its geometry is applied in reverse.
        var raw = vm.UnorientNegativeSampleRect((hit.X, hit.Y, 0, 0));
        ExitMode();
        if (mode == SampleMode.DisplayNeutral)
        {
            vm.SampleDisplayNeutralPoint(hit.X, hit.Y);
            return;
        }
        vm.SampleDensityPoint(raw.X, raw.Y, mode switch
        {
            SampleMode.DMax => vm.SampleDMax,
            SampleMode.NeutralGrey => vm.SampleNeutralGrey,
            _ => vm.SampleFilmBase,
        });
    }

    private void OnAutoFilmBaseClick(object? sender, RoutedEventArgs e)
    {
        if (IsEyedropperMode(_mode)) ExitMode();
        Vm?.AutoFilmBase();
    }

    private void OnAutoWbHighClick(object? sender, RoutedEventArgs e)
    {
        if (IsEyedropperMode(_mode)) ExitMode();
        Vm?.AutoWbHigh();
    }
}
