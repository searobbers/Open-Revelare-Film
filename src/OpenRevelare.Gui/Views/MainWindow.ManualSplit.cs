using Avalonia;
using Avalonia.Animation;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using OpenRevelare.Core;
using OpenRevelare.Gui.Controls;
using OpenRevelare.Gui.Models;
using OpenRevelare.Presentation;

namespace OpenRevelare.Gui.Views;

public partial class MainWindow
{
    private const double SplitToolbarExpandedWidth = 148;
    private const double SplitStroke = 1.8, SplitDashLength = 7.2, SplitDashGap = 5.4;
    private const double SplitScissorsScale = 1.2, SplitScissorsGap = 3.6;
    private const double SplitScissorsMargin = 18 * SplitScissorsScale + SplitScissorsGap + 4;
    private static readonly Color SplitLineColor = Colors.White;
    private static readonly Color SplitMaskColor = Color.FromArgb(26, 255, 0, 0);
    private static readonly (Point Start, Point End)[] SplitScissors = CreateSplitScissors().ToArray();
    private static readonly Cursor SplitMoveHorizontal = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor SplitMoveVertical = new(StandardCursorType.SizeNorthSouth);
    private ManualSplitDraft? _manualSplit;
    private RollFrame? _manualSplitFrame;
    private bool? _splitPlacementHorizontal;
    private double? _splitHover;
    private ManualSplitDraft.Line? _splitDragging;
    private double _splitDragOffset;
    private Point? _splitPointer;
    private readonly HashSet<Key> _splitShortcutKeys = [];
    private int? _splitControlRegion;
    private long _splitStartRequest;
    private bool _splitOpening;
    private readonly Transitions _splitToolbarTransitions = CreateToolbarWidthTransition();

    private bool HasAppliedSplit => Vm is { HasImage: true, CurrentFrame.Params: { } p }
        && (p.ManualSplitParentId.HasValue || p.ManualSplit is not null);

    private void UpdateSplitToolbar()
    {
        bool editing = _mode == SampleMode.ManualSplit;
        SplitToolbarControl.Transitions = SegmentedTrack.ReduceMotion() ? null : _splitToolbarTransitions;
        SplitToolbarControl.Width = editing ? SplitToolbarExpandedWidth : HasAppliedSplit ? ToolbarToolAppliedWidth : SplitBtn.Width;
        SplitModeTrack.IsHitTestVisible = ManualSplitOption.Focusable = AutoSplitOption.Focusable = editing;
        UpdateSplitToolbarContents();
    }

    private void UpdateSplitToolbarContents()
    {
        bool showModes = _mode == SampleMode.ManualSplit || SplitToolbarControl.Bounds.Width > ToolbarToolAppliedWidth + 0.5;
        bool applied = !showModes && HasAppliedSplit;
        SplitToolbarControl.Classes.Set("toolEditing", showModes);
        SplitToolbarControl.Classes.Set("toolApplied", applied);
        SplitBtn.Classes.Set("active", showModes || applied);
        SplitModeTrack.IsVisible = showModes;
        ClearToolbarSplitButton.IsVisible = applied;
    }

    private async void OnSplitToolbarClick(object? sender, RoutedEventArgs e)
    {
        if (_splitOpening || _mode == SampleMode.ManualSplit)
        {
            ExitMode();
            return;
        }
        if (Vm is not { CanManualSplit: true, CurrentFrame: { } frame } vm) return;
        if (_mode != SampleMode.None) ExitMode();
        if (ViewNegBtn.IsChecked == true) ToggleNegative();

        long request = ++_splitStartRequest;
        _splitOpening = true;
        RenderCalibrationRegion();
        FocusManualSplit();
        try
        {
            await vm.ScheduledRenderTask;
            if (request != _splitStartRequest || _mode != SampleMode.None || !ReferenceEquals(Vm, vm)
                || !ReferenceEquals(frame, vm.CurrentFrame) || !vm.CanManualSplit || vm.IsLibraryMode
                || vm.PreviewScene is not { } scene) return;
            EnterMode(SampleMode.ManualSplit,
                Loc.T("点击照片添加切分，Shift 切换方向。拖动剪刀调整，双击剪刀删除。鼠标悬停时按 Control 切换保留。回车应用，Esc 取消。"),
                useNegative: false);
            _manualSplit = new ManualSplitDraft(scene,
                frame.Params.ManualSplitParentId is null ? frame.Params.ManualSplit : null);
            _manualSplitFrame = frame;
            ResetZoom();
            UseManualSplitPlacement();
            UpdateSplitToolbar();
        }
        finally
        {
            if (request == _splitStartRequest)
            {
                _splitOpening = false;
                RenderCalibrationRegion();
            }
        }
    }

    private void OnManualSplitClick(object? sender, RoutedEventArgs e)
    {
        if (_manualSplit is { } draft && AutoSplitOption.Classes.Contains("active"))
        {
            EndOverlayGesture();
            _splitControlRegion = null;
            draft.ClearAutomaticCuts();
            if (Vm is { } vm) vm.StatusText = Loc.T("可手动放置切分线，按回车应用。");
        }
        UseManualSplitPlacement();
    }

    private void UseManualSplitPlacement()
    {
        if (_manualSplit is null) return;
        SelectSplitMode(automatic: false);
        SetSplitPlacement(_splitPlacementHorizontal ?? false);
        FocusManualSplit();
    }

    private void SelectSplitMode(bool automatic)
    {
        // Keep an active segment throughout the change so the indicator slides between them.
        AutoSplitOption.Classes.Set("active", automatic);
        ManualSplitOption.Classes.Set("active", !automatic);
    }

    private void FocusManualSplit()
    {
        Overlay.Focusable = true;
        Overlay.Focus();
    }

    private void OnAutoManualSplitClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { CanManualSplit: true } vm || _manualSplit is not { } draft) return;
        if (ViewNegBtn.IsChecked == true) ToggleNegative();
        if (vm.PreviewScene is not { } scene) return;
        SelectSplitMode(automatic: true);
        var bands = FilmBaseBandDetector.Detect(scene);
        if (bands.Count > 0)
        {
            draft.SetScene(scene);
            draft.AddFilmBaseBands(bands);
        }
        SetSplitPlacement(_splitPlacementHorizontal ?? false);
        FocusManualSplit();
        vm.StatusText = bands.Count == 0
            ? Loc.T("未识别到片基或扫描边框，可手动放置切分线。")
            : Loc.T("已沿检测到的边界放线，按回车应用切分。");
    }

    private async void OnAutoSplitRollClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { CanManualSplit: true } vm) return;
        if (_mode != SampleMode.None || _splitOpening) ExitMode();
        await vm.AutoSplitRollAsync();
    }

    private void OnClearManualSplitClick(object? sender, RoutedEventArgs e)
    {
        if (_mode == SampleMode.ManualSplit || _splitOpening) ExitMode();
        Vm?.ClearManualSplit();
    }

    private void SetSplitPlacement(bool? horizontal)
    {
        _splitPlacementHorizontal = horizontal;
        _splitHover = null;
        Overlay.Cursor = horizontal.HasValue ? CropCross : Cursor.Default;
        if (_splitPointer is { } point) MoveManualSplit(point);
        RenderManualSplit();
    }

    private bool CommitManualSplit()
    {
        if (_manualSplit is not { HasLines: true } draft || _manualSplitFrame is not { } frame || Vm is not { } vm)
        {
            if (Vm is { } editor) editor.StatusText = Loc.T("请先放置至少一条切分线。");
            return false;
        }
        if (!vm.CommitManualSplit(frame, draft.ToLayout(), AutoSplitOption.Classes.Contains("active"))) return false;
        if (_mode == SampleMode.ManualSplit) ExitMode();
        return true;
    }

    private void CloseManualSplit()
    {
        _splitStartRequest++;
        _splitOpening = false;
        if (_manualSplit is null) return;
        bool wasFitted = _zoom == FitZoom(ViewPort.Bounds.Size);
        _manualSplit = null;
        ViewPort.ClearValue(CursorProperty);
        _manualSplitFrame = null;
        _splitDragging = null;
        _splitPlacementHorizontal = null;
        _splitHover = null;
        _splitPointer = null;
        ResetSplitShortcuts();
        if (wasFitted) ResetZoom();
        else ApplyTransform();
    }

    private bool HandleSplitShortcut(KeyEventArgs e)
    {
        if (_manualSplit is not { } draft
            || e.Key is not (Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl)) return false;
        if (!_splitShortcutKeys.Add(e.Key)) return true;

        if (e.Key is Key.LeftShift or Key.RightShift)
        {
            if (_splitDragging is null) SetSplitPlacement(_splitPlacementHorizontal != true);
        }
        else if (_splitDragging is null && _splitPointer is { } point && LetterboxRect() is { } box
                 && box.Contains(point) && NormFromOverlay(point) is { } normal)
        {
            ToggleControlRegion(draft, normal);
        }
        return true;
    }

    private void ToggleControlRegion(ManualSplitDraft draft, Point normal)
    {
        if (!draft.HasLines) return;
        int index = draft.RegionIndex(normal.X, normal.Y);
        if (_splitControlRegion == index) return;
        _splitControlRegion = index;
        draft.ToggleRegion(index);
        RenderManualSplit();
    }

    private void ResetSplitShortcuts()
    {
        _splitShortcutKeys.Clear();
        _splitControlRegion = null;
    }

    private void RefreshManualSplitScene()
    {
        if (_manualSplit is not { } draft || Vm?.PreviewScene is not { } scene) return;
        draft.SetScene(scene);
        RenderManualSplit();
    }

    private ManualSplitDraft.Line? HitManualSplitLine(Point point, Rect box)
    {
        if (_manualSplit is not { } draft) return null;
        ManualSplitDraft.Line? nearest = null;
        bool inPhoto = box.Contains(point);
        double distance = (inPhoto ? 7 : 10) / _zoom;
        bool atRightScissors = point.X >= box.Right && point.X <= box.Right + SplitScissorsMargin / _zoom;
        bool atBottomScissors = point.Y >= box.Bottom && point.Y <= box.Bottom + SplitScissorsMargin / _zoom;
        for (int i = 0; (inPhoto || atRightScissors) && i < draft.Horizontal.Count; i++)
        {
            double delta = Math.Abs(box.Y + draft.Horizontal[i] * box.Height - point.Y);
            if (delta > distance) continue;
            nearest = new ManualSplitDraft.Line(true, i);
            distance = delta;
        }
        for (int i = 0; (inPhoto || atBottomScissors) && i < draft.Vertical.Count; i++)
        {
            double delta = Math.Abs(box.X + draft.Vertical[i] * box.Width - point.X);
            if (delta >= distance) continue;
            nearest = new ManualSplitDraft.Line(false, i);
            distance = delta;
        }
        return nearest;
    }

    // At fit zoom, some of the gutter lies beyond the scaled Overlay's input bounds.
    private void OnSplitGutterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_manualSplit is not null && ReferenceEquals(e.Source, ViewPort)
            && e.GetCurrentPoint(ViewPort).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed)
            PressManualSplit(e);
    }

    private void OnSplitGutterMoved(object? sender, PointerEventArgs e)
    {
        if (_manualSplit is null || LetterboxRect() is not { } box) return;
        var axis = ReferenceEquals(e.Source, ViewPort) ? HitManualSplitLine(e.GetPosition(Overlay), box) : null;
        Cursor? cursor = axis is { } line ? line.Horizontal ? SplitMoveVertical : SplitMoveHorizontal : null;
        if (!ReferenceEquals(ViewPort.Cursor, cursor)) ViewPort.Cursor = cursor;
    }

    private void PressManualSplit(PointerPressedEventArgs e)
    {
        Point pointer = e.GetPosition(Overlay);
        if (_manualSplit is not { } draft || LetterboxRect() is not { } box
            || NormFromOverlay(pointer) is not { } normal) return;
        var target = HitManualSplitLine(pointer, box);
        bool inPhoto = box.Contains(pointer);
        bool toggleRegion = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (!inPhoto && (target is null || toggleRegion)) return;
        Overlay.Focus();
        e.Handled = true;
        if (toggleRegion)
        {
            ToggleControlRegion(draft, normal);
            return;
        }
        if (target is { } line)
        {
            _splitHover = null;
            if (e.ClickCount == 2)
            {
                draft.RemoveLine(line);
                _splitDragging = null;
                ReleaseOverlayPointer();
            }
            else
            {
                _splitDragging = line;
                _splitDragOffset = line.Horizontal ? draft.Horizontal[line.Index] - normal.Y
                    : draft.Vertical[line.Index] - normal.X;
                CaptureOverlayPointer(e.Pointer);
            }
        }
        else if (_splitPlacementHorizontal is { } horizontal)
        {
            if (e.ClickCount != 2) draft.AddLine(horizontal, horizontal ? normal.Y : normal.X);
            _splitHover = null;
        }
        else draft.ToggleRegion(draft.RegionIndex(normal.X, normal.Y));
        RenderManualSplit();
    }

    private void MoveManualSplit(Point pointer)
    {
        _splitPointer = pointer;
        if (_manualSplit is not { } draft || LetterboxRect() is not { } box
            || NormFromOverlay(pointer) is not { } normal) return;
        var handle = _splitDragging ?? HitManualSplitLine(pointer, box);
        if (_splitDragging is { } line) draft.MoveLine(line, (line.Horizontal ? normal.Y : normal.X) + _splitDragOffset);
        double? hover = handle is null && box.Contains(pointer) && _splitPlacementHorizontal is { } horizontal
            ? horizontal ? normal.Y : normal.X : null;
        Cursor cursor = handle is { } hit ? hit.Horizontal ? SplitMoveVertical : SplitMoveHorizontal
            : _splitPlacementHorizontal.HasValue ? CropCross : Cursor.Default;
        if (!ReferenceEquals(Overlay.Cursor, cursor)) Overlay.Cursor = cursor;
        if (_splitDragging is null && hover == _splitHover) return;
        _splitHover = hover;
        RenderManualSplit();
    }

    private IEnumerable<(bool Horizontal, double Position)> ManualSplitLines()
    {
        if (_manualSplit is not { } draft) yield break;
        foreach (double y in draft.Horizontal) yield return (true, y);
        foreach (double x in draft.Vertical) yield return (false, x);
        if (_splitPlacementHorizontal is { } horizontal && _splitHover is { } position)
            yield return (horizontal, position);
    }

    private static IEnumerable<(Point Start, Point End)> CreateSplitScissors()
    {
        foreach (int side in new[] { -1, 1 })
        {
            yield return (new Point(0.9, -side * 4.5), new Point(12.6, side * 4.25));
            const int steps = 16;
            Point last = new(17.3, side * 5.4);
            for (int i = 1; i <= steps; i++)
            {
                double angle = 2 * Math.PI * i / steps;
                Point next = new(14.8 + 2.5 * Math.Cos(angle), side * (5.4 + 2.15 * Math.Sin(angle)));
                yield return (last, next);
                last = next;
            }
        }
    }

    private void RenderManualSplit()
    {
        if (_manualSplit is null && ManualSplitLayer.Children.Count == 0) return;
        ManualSplitLayer.Children.Clear();
        if (_manualSplit is { } draft && LetterboxRect() is { } box)
        {
            var fade = new SolidColorBrush(SplitMaskFade(ParseViewerBackground()));
            var red = new SolidColorBrush(SplitMaskColor);
            foreach (var region in draft.Regions.Where(region => region.Discarded))
            {
                AddMask(fade, region);
                AddMask(red, region);
            }
            var stroke = new SolidColorBrush(SplitLineColor);
            var dashes = new AvaloniaList<double> { SplitDashLength / SplitStroke, SplitDashGap / SplitStroke };
            double scale = 1 / _zoom;
            foreach (var (horizontal, position) in ManualSplitLines())
            {
                double axis = horizontal ? box.Y + box.Height * position : box.X + box.Width * position;
                double start = horizontal ? box.X : box.Y;
                double end = horizontal ? box.Right : box.Bottom;
                double iconStart = end + SplitScissorsGap * scale;
                double iconScale = SplitScissorsScale * scale;
                ManualSplitLayer.Children.Add(new Line
                {
                    StartPoint = SplitPoint(start, axis), EndPoint = SplitPoint(end, axis),
                    Stroke = stroke, StrokeThickness = SplitStroke * scale,
                    StrokeDashArray = dashes, StrokeLineCap = PenLineCap.Round,
                });
                var scissors = new StreamGeometry();
                using (var context = scissors.Open())
                {
                    foreach (var (from, to) in SplitScissors)
                    {
                        context.BeginFigure(IconPoint(from), isFilled: false);
                        context.LineTo(IconPoint(to));
                        context.EndFigure(isClosed: false);
                    }
                }
                ManualSplitLayer.Children.Add(new Avalonia.Controls.Shapes.Path
                {
                    Data = scissors, Stretch = Stretch.None, Stroke = stroke, StrokeThickness = SplitStroke * scale,
                    StrokeLineCap = PenLineCap.Round,
                });

                Point SplitPoint(double along, double across) => horizontal ? new(along, across) : new(across, along);
                Point IconPoint(Point point) => SplitPoint(iconStart + point.X * iconScale, axis + point.Y * iconScale);
            }

            void AddMask(IBrush brush, ManualSplitDraft.Region region)
            {
                var shade = new Rectangle { Width = region.W * box.Width, Height = region.H * box.Height, Fill = brush };
                Canvas.SetLeft(shade, box.X + region.X * box.Width);
                Canvas.SetTop(shade, box.Y + region.Y * box.Height);
                ManualSplitLayer.Children.Add(shade);
            }
        }
        QueueWindowsPresentation();
    }

    private static Color SplitMaskFade(Color backdrop) => Color.FromArgb(230, backdrop.R, backdrop.G, backdrop.B);

    private void AddManualSplitPrimitives(List<PresentationRasterPrimitive> primitives,
        PreviewViewportGeometry geometry, Color backdrop, double renderScaling)
    {
        if (_manualSplit is not { } draft) return;
        var fade = SrgbPremultiplied(SplitMaskFade(backdrop));
        var red = SrgbPremultiplied(SplitMaskColor);
        foreach (var region in draft.Regions.Where(region => region.Discarded))
        {
            var rect = geometry.NormalizedToPhysical(new PreviewRect(region.X, region.Y, region.W, region.H));
            primitives.Add(new PresentationSolidRect(rect, fade));
            primitives.Add(new PresentationSolidRect(rect, red));
        }

        PreviewRect image = geometry.DisplayedImagePhysical;
        var lineColor = SrgbPremultiplied(SplitLineColor);
        double stroke = SplitStroke * renderScaling;
        double dash = SplitDashLength * renderScaling;
        double period = (SplitDashLength + SplitDashGap) * renderScaling;
        foreach (var (horizontal, position) in ManualSplitLines())
        {
            double fixedAxis = horizontal ? image.Y + image.Height * position : image.X + image.Width * position;
            double fixedLimit = horizontal ? geometry.ViewportPhysicalSize.Height : geometry.ViewportPhysicalSize.Width;
            if (fixedAxis < 0 || fixedAxis > fixedLimit) continue;
            double start = horizontal ? image.X : image.Y;
            double end = horizontal ? image.Right : image.Bottom;
            double limit = horizontal ? geometry.ViewportPhysicalSize.Width : geometry.ViewportPhysicalSize.Height;
            double firstDash = start + Math.Max(0, Math.Floor((-stroke / 2 - start) / period)) * period;
            for (double next = firstDash; next < Math.Min(end, limit + stroke / 2); next += period)
            {
                double to = Math.Min(end, next + dash);
                if (to >= -stroke / 2)
                    primitives.Add(new PresentationLine(SplitPoint(next, fixedAxis), SplitPoint(to, fixedAxis), stroke, lineColor));
            }
            double iconStart = end + SplitScissorsGap * renderScaling;
            double iconScale = SplitScissorsScale * renderScaling;
            if (iconStart - stroke / 2 <= limit && iconStart + SplitScissorsMargin * renderScaling >= 0)
                foreach (var (from, to) in SplitScissors)
                    primitives.Add(new PresentationLine(IconPoint(from), IconPoint(to), stroke, lineColor));

            PreviewPoint SplitPoint(double along, double across) => horizontal ? new(along, across) : new(across, along);
            PreviewPoint IconPoint(Point point) => SplitPoint(iconStart + point.X * iconScale, fixedAxis + point.Y * iconScale);
        }
    }
}
