using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using OpenRevelare.Gui.Services;

namespace OpenRevelare.Gui.Controls;

public sealed class FilmStripView : Control
{
    public static readonly StyledProperty<FilmStrip?> StripProperty =
        AvaloniaProperty.Register<FilmStripView, FilmStrip?>(nameof(Strip));

    public FilmStrip? Strip
    {
        get => GetValue(StripProperty);
        set => SetValue(StripProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != StripProperty) return;
        if (change.OldValue is FilmStrip old) old.Changed -= InvalidateVisual;
        if (this.IsAttachedToVisualTree() && change.NewValue is FilmStrip strip) strip.Changed += InvalidateVisual;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Strip is { } strip) strip.Changed += InvalidateVisual;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (Strip is { } strip) strip.Changed -= InvalidateVisual;
        base.OnDetachedFromVisualTree(e);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        Strip is { } strip && double.IsFinite(Width) ? new Size(Width, Width * strip.Size.Height / strip.Size.Width) : default;

    public override void Render(DrawingContext context)
    {
        if (Strip is not { } strip || !double.IsFinite(Width) || Width <= 0) return;
        // Use the unrounded layout width so a long roll and its fixed spool share one scale.
        double scale = Width / strip.Size.Width;
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale));
        strip.DrawFilm(context);
    }
}

public sealed class FilmStripScroller : ScrollViewer
{
    protected override Type StyleKeyOverride => typeof(ScrollViewer);
    private double _target;
    private TimeSpan? _previous;
    private bool _running;
    private bool _horizontal;

    public static readonly StyledProperty<FilmStrip?> StripProperty =
        FilmStripView.StripProperty.AddOwner<FilmStripScroller>();

    public FilmStrip? Strip
    {
        get => GetValue(StripProperty);
        set => SetValue(StripProperty, value);
    }

    static FilmStripScroller()
    {
        AffectsRender<FilmStripScroller>(StripProperty);
        AffectsArrange<FilmStripScroller>(StripProperty);
    }

    // Keep the full viewport for scrolling and hit testing. Only clip the moving
    // layer at the roll's actual attachment point, including user-defined guides.
    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        if (Presenter is { } presenter)
        {
            double seam = Math.Min(size.Width, (Strip?.SeamX ?? 0) * size.Width / FilmIndexCover.ReferenceWidth);
            var clip = new Rect(seam, 0, size.Width - seam, size.Height);
            if (presenter.Clip is not RectangleGeometry current || current.Rect != clip)
                presenter.Clip = new RectangleGeometry(clip);
        }
        return size;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Strip is not { } strip || Bounds.Width <= 0) return;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        double scale = Bounds.Width / FilmIndexCover.ReferenceWidth;
        using var transform = context.PushTransform(Matrix.CreateScale(scale, scale));
        strip.DrawCanister(context);
    }

    public FilmStripScroller()
    {
        AddHandler(PointerWheelChangedEvent, ScrollStrip, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => { _target = 0; Offset = default; };
    }

    private void ScrollStrip(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        double limit = Extent.Width - Viewport.Width;
        if (limit <= 0) return;
        _horizontal = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y);
        double delta = _horizontal ? e.Delta.X : e.Delta.Y;
        if (delta == 0) return;
        double from = _running ? _target : Offset.X;
        double next = Math.Clamp(from - delta * (_horizontal ? 64 : 120), 0, limit);
        // At either end, let a vertical wheel continue to the next roll.
        if (next == from && !_horizontal && !_running) return;
        if (TopLevel.GetTopLevel(this) is not { } window) return;
        _target = next;
        e.Handled = true;
        if (SegmentedTrack.ReduceMotion())
        {
            Offset = new Vector(next, 0);
            return;
        }
        if (_running) return;
        _running = true;
        window.RequestAnimationFrame(Advance);
    }

    private void Advance(TimeSpan now)
    {
        double dt = _previous is { } last ? Math.Clamp((now - last).TotalSeconds, .001, .05) : 1d / 60;
        _previous = now;
        _target = Math.Clamp(_target, 0, Math.Max(0, Extent.Width - Viewport.Width));
        double remaining = _target - Offset.X;
        // Trackpads already send momentum. Follow those events more closely than wheel ticks.
        if (Math.Abs(remaining) > .3 && TopLevel.GetTopLevel(this) is { } window)
        {
            Offset = new Vector(_target - remaining * Math.Exp(-dt / (_horizontal ? .032 : .085)), 0);
            window.RequestAnimationFrame(Advance);
        }
        else
        {
            Offset = new Vector(_target, 0);
            _running = false;
            _previous = null;
        }
    }
}
