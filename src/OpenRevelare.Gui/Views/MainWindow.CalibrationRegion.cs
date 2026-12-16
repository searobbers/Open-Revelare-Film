using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using OpenRevelare.Gui.Models;

using OpenRevelare.Presentation;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private (string Handle, Point Start, Rect Bounds, RollFrame Frame)? _calibrationResize;
    private (double X, double Y, double W, double H)? _calibrationResizeDraft;

    private const double CalibrationBarLength = 24, CalibrationBarThickness = 4;
    private static readonly string[] CalibrationHandleDirections = ["tl", "t", "tr", "r", "br", "b", "bl", "l"];

    private (double X, double Y, double W, double H)? CalibrationOutlineRegion =>
        !_splitOpening && _mode is not (SampleMode.ManualSplit or SampleMode.Crop) &&
        Vm is { HasImage: true, ShowCalibrationRegion: true } vm
            ? _calibrationResizeDraft ?? vm.VisibleCalibrationRegion ?? (0d, 0d, 1d, 1d)
            : null;

    private PreviewRect? CalibrationOutlineBounds()
    {
        if (CalibrationOutlineRegion is not { } region || LetterboxRect() is not { } image) return null;
        return new PreviewRect(image.X + region.X * image.Width, image.Y + region.Y * image.Height,
            region.W * image.Width, region.H * image.Height);
    }

    private string? CalibrationHitHandle(Point pointer)
    {
        if (Vm is not { IsBusy: false, HasLongTask: false, IsLibraryMode: false }
            || CalibrationOutlineBounds() is not { } outline) return null;

        double tolerance = HandleGrabTol / _zoom;
        double nearest = double.PositiveInfinity;
        string? handle = null;
        foreach (var bar in CalibrationHandleBars(outline, 1 / _zoom))
        {
            if (!bar.Bounds.Inflate(tolerance).Contains(pointer)) continue;
            var center = bar.Anchor;
            var offset = pointer - new Point(center.X, center.Y);
            double distance = offset.X * offset.X + offset.Y * offset.Y;
            if (distance < nearest)
            {
                nearest = distance;
                handle = bar.Direction;
            }
        }
        return handle;
    }

    private bool BeginCalibrationResize(PointerPressedEventArgs e)
    {
        Point pointer = e.GetPosition(Overlay);
        if (CalibrationHitHandle(pointer) is not { } handle || NormFromOverlay(pointer) is not { } start
            || CalibrationOutlineRegion is not { } region || Vm?.CurrentFrame is not { } frame) return false;
        _calibrationResize = (handle, start, new Rect(region.X, region.Y, region.W, region.H), frame);
        Overlay.Focusable = true;
        Overlay.Focus();
        CaptureOverlayPointer(e.Pointer);
        Overlay.Cursor = CropCursorFor(handle);
        e.Handled = true;
        return true;
    }

    private void ResizeCalibrationRegion(Point pointer)
    {
        if (_calibrationResize is not { } drag || NormFromOverlay(pointer) is not { } position) return;
        var (handle, start, box, _) = drag;
        double dx = position.X - start.X, dy = position.Y - start.Y;
        double minWidth = Math.Min(.01, box.Width), minHeight = Math.Min(.01, box.Height);
        double left = handle.Contains('l') ? Math.Clamp(box.X + dx, 0, Math.Max(0, box.Right - minWidth)) : box.X;
        double right = handle.Contains('r') ? Math.Clamp(box.Right + dx, Math.Min(1, box.X + minWidth), 1) : box.Right;
        double top = handle.Contains('t') ? Math.Clamp(box.Y + dy, 0, Math.Max(0, box.Bottom - minHeight)) : box.Y;
        double bottom = handle.Contains('b') ? Math.Clamp(box.Bottom + dy, Math.Min(1, box.Y + minHeight), 1) : box.Bottom;
        if (left == box.X && right == box.Right && top == box.Y && bottom == box.Bottom)
            _calibrationResizeDraft = null;
        else _calibrationResizeDraft = (left, top, right - left, bottom - top);
        RenderCalibrationRegion();
    }

    private void EndCalibrationResize(bool commit = false)
    {
        if (_calibrationResize is not { } drag) return;
        var draft = _calibrationResizeDraft;
        _calibrationResize = null;
        _calibrationResizeDraft = null;
        if (commit && draft is { } region && Vm is { ShowCalibrationRegion: true } vm
            && ReferenceEquals(drag.Frame, vm.CurrentFrame)) vm.SetCalibrationRegion(region);
        RenderCalibrationRegion();
    }

    private void RenderCalibrationRegion()
    {
        CalibrationRegionLayer.Children.Clear();
        if (CalibrationOutlineBounds() is { } box && LetterboxRect() is { } image)
        {
            var shade = new GeometryGroup { FillRule = FillRule.EvenOdd };
            shade.Children.Add(new RectangleGeometry(image));
            shade.Children.Add(new RectangleGeometry(new Rect(box.X, box.Y, box.Width, box.Height)));
            CalibrationRegionLayer.Children.Add(new Avalonia.Controls.Shapes.Path
            {
                Data = shade, Fill = PreviewOverlayStyle.CalibrationDimBrush, Stretch = Stretch.None,
            });
            foreach (var bar in CalibrationHandleBars(box, 1 / _zoom))
            {
                var bounds = bar.Bounds;
                var rectangle = new Rectangle { Width = bounds.Width, Height = bounds.Height, Fill = Brushes.White };
                Canvas.SetLeft(rectangle, bounds.X);
                Canvas.SetTop(rectangle, bounds.Y);
                CalibrationRegionLayer.Children.Add(rectangle);
            }
        }
        QueueWindowsPresentation();
    }

    private void AddCalibrationRegionPrimitives(List<PresentationRasterPrimitive> primitives,
        PreviewViewportGeometry geometry, double renderScaling)
    {
        if (CalibrationOutlineRegion is not { } region) return;
        var box = geometry.NormalizedToPhysical(new PreviewRect(region.X, region.Y, region.W, region.H));
        // Native presentation blends in linear light. Match the encoded preview's dim strength.
        float opacity = 1f - MathF.Pow(1f - PreviewOverlayStyle.CalibrationDim.A / 255f, 2.2f);
        var dim = new PremultipliedLinearRgba(0, 0, 0, opacity);
        var image = geometry.DisplayedImagePhysical;
        // Keep the joins between shade bands on physical pixel boundaries.
        double top = Math.Clamp(Math.Round(box.Y), image.Y, image.Bottom);
        double bottom = Math.Clamp(Math.Round(box.Bottom), top, image.Bottom);
        AddSolid(primitives, image.X, image.Y, image.Width, top - image.Y, dim);
        AddSolid(primitives, image.X, bottom, image.Width, image.Bottom - bottom, dim);
        AddSolid(primitives, image.X, top, box.X - image.X, bottom - top, dim);
        AddSolid(primitives, box.Right, top, image.Right - box.Right, bottom - top, dim);
        var white = SrgbPremultiplied(Colors.White);
        foreach (var bar in CalibrationHandleBars(box, renderScaling))
            AddSolid(primitives, bar.Bounds.X, bar.Bounds.Y, bar.Bounds.Width, bar.Bounds.Height, white);
    }

    private static IEnumerable<(Rect Bounds, PreviewPoint Anchor, string Direction)> CalibrationHandleBars(PreviewRect box, double scale)
    {
        double lengthX = Math.Min(CalibrationBarLength * scale, box.Width / 5);
        double lengthY = Math.Min(CalibrationBarLength * scale, box.Height / 5);
        double thickness = Math.Min(CalibrationBarThickness * scale, Math.Min(lengthX, lengthY) / 3);
        int index = 0;
        foreach (var anchor in FrameHandleCenters(box))
        {
            string direction = CalibrationHandleDirections[index++];
            bool left = direction.Contains('l'), right = direction.Contains('r');
            bool top = direction.Contains('t'), bottom = direction.Contains('b');
            if (top || bottom)
            {
                double x = left ? anchor.X : right ? anchor.X - lengthX : anchor.X - lengthX / 2;
                double y = top ? anchor.Y : anchor.Y - thickness;
                yield return (new Rect(x, y, lengthX, thickness), anchor, direction);
            }
            if (left || right)
            {
                double x = left ? anchor.X : anchor.X - thickness;
                double y = top ? anchor.Y + thickness : bottom ? anchor.Y - lengthY : anchor.Y - lengthY / 2;
                double height = top || bottom ? lengthY - thickness : lengthY;
                yield return (new Rect(x, y, thickness, height), anchor, direction);
            }
        }
    }
}
