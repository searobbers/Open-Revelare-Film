using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using OpenRevelare.Core;

namespace OpenRevelare.Gui.Controls;

/// <summary>
/// Interactive tone-curve canvas for ONE channel — port of Python
/// <c>gui/curve_widget.py::_CurveCanvas</c>. Left-click empty space adds a point,
/// left-drag moves it, right-click deletes it. Points are (x,y) in [0,1] with y up.
/// The preview curve uses the same monotone PCHIP the pipeline's ApplyCurves uses,
/// so what you draw is what renders.
/// </summary>
public sealed class CurveCanvas : Control
{
    private const double Pad = 8, HitRadius = 9;
    private const int CurveSamples = 256;

    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private static readonly Cursor ArrowCursor = new(StandardCursorType.Arrow);

    public static readonly StyledProperty<IBrush> PlotBrushProperty =
        AvaloniaProperty.Register<CurveCanvas, IBrush>(nameof(PlotBrush), Brushes.Transparent);
    public static readonly StyledProperty<IBrush> GridBrushProperty =
        AvaloniaProperty.Register<CurveCanvas, IBrush>(nameof(GridBrush), Brushes.Gray);
    public static readonly StyledProperty<IBrush> ReferenceBrushProperty =
        AvaloniaProperty.Register<CurveCanvas, IBrush>(nameof(ReferenceBrush), Brushes.Gray);
    public static readonly StyledProperty<IBrush> CurveBrushProperty =
        AvaloniaProperty.Register<CurveCanvas, IBrush>(nameof(CurveBrush), Brushes.White);

    static CurveCanvas() => AffectsRender<CurveCanvas>(PlotBrushProperty, GridBrushProperty, ReferenceBrushProperty, CurveBrushProperty);

    public IBrush PlotBrush { get => GetValue(PlotBrushProperty); set => SetValue(PlotBrushProperty, value); }
    public IBrush GridBrush { get => GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public IBrush ReferenceBrush { get => GetValue(ReferenceBrushProperty); set => SetValue(ReferenceBrushProperty, value); }
    public IBrush CurveBrush { get => GetValue(CurveBrushProperty); set => SetValue(CurveBrushProperty, value); }

    private List<Point> _points = new();
    private int? _dragIdx, _hoverIdx;
    private Vector _grabOffset;
    private float[]? _hist;   // normalised [0,1] backdrop histogram (x = input level)

    /// <summary>Normalised [0,1] histogram drawn behind the curve; null = none.</summary>
    public void SetHistogram(float[]? hist) { _hist = hist; InvalidateVisual(); }

    public event EventHandler? PointsChanged;
    public event EventHandler? EditBegan;
    public event EventHandler? EditEnded;

    public CurveCanvas()
    {
        MinHeight = 200;
        Focusable = true;
    }

    /// <summary>Bind the canvas to a channel's point list (shared reference — edits write through).</summary>
    public void SetPoints(List<Point> pts)
    {
        FinishDrag();
        _points = pts;
        _hoverIdx = null;
        Cursor = ArrowCursor;
        // A different channel (or frame) is a different curve: whether ITS ends are materialised
        // is its own business, decided the next time this one is clicked.
        _hasEndpoints = false;
        InvalidateVisual();
    }

    /// <summary>
    /// Give the curve real endpoint handles, so the two ends can be dragged like every other point.
    ///
    /// The ends used to be SYNTHESISED at draw time — <see cref="BuildCurveGeometry"/> prepends
    /// (0,0) and appends (1,1) when the point list does not reach the edges — which drew the right
    /// curve but left nothing for <see cref="Hit"/> to find there. Setting a black or white point
    /// on the curve, the most ordinary thing there is to do with one, was simply impossible: a
    /// click near a corner landed on empty canvas and ADDED a stray point instead.
    ///
    /// Materialising them costs nothing downstream: an explicit (0,0)/(1,1) is exactly what the
    /// synthesiser would have inserted, and both this canvas and <c>Stage2.BuildLut</c> anchor
    /// only when the list does NOT already reach the edge, so a curve with real endpoints and one
    /// with implied ones evaluate identically.
    ///
    /// Idempotent, and only ever called on a list already bound to a channel — a curve the user
    /// has moved off the corners keeps the points it has.
    /// </summary>
    private void EnsureEndpoints()
    {
        // Already has endpoints of its own — leave them exactly where the user put them.
        //
        // This guard is the whole method. Without it, every pointer press re-ran the "does the
        // list reach the edge?" test against a curve whose end had been DRAGGED INWARD, decided it
        // did not, and appended a fresh (1,1) — silently converting the white point the user had
        // just set back into an ordinary interior point. Adjusting one end and then reaching for
        // the other therefore always found the first one undone, and the curve bowed because the
        // re-added corner is a knot. The endpoints must be seeded ONCE, on a curve that has none.
        if (_hasEndpoints) return;

        if (_points.Count == 0)
        {
            _points.Add(new Point(0, 0));
            _points.Add(new Point(1, 1));
        }
        else
        {
            // A legacy curve (interior points only, corners implied): give it the corners it has
            // always been drawn with, so they become grabbable without changing what it renders.
            if (_points[0].X > 0.0) _points.Insert(0, new Point(0, 0));
            if (_points[^1].X < 1.0) _points.Add(new Point(1, 1));
        }
        _hasEndpoints = true;
    }

    /// <summary>
    /// Whether <see cref="_points"/> already carries the two endpoint handles.
    ///
    /// Tracked as state rather than re-derived from the geometry because the two are genuinely
    /// indistinguishable: a last point at (0.8, 1.0) is a dragged white point, but it looks exactly
    /// like an interior point of a curve whose corner is implied. Reset by
    /// <see cref="SetPoints"/> — a different channel's list is a different curve — and set once the
    /// ends have been materialised.
    /// </summary>
    private bool _hasEndpoints;

    /// <summary>True when <paramref name="idx"/> is one of the two endpoint handles.</summary>
    private bool IsEndpoint(int idx) => idx == 0 || idx == _points.Count - 1;

    public void Reset()
    {
        // Back to a bare identity: no interior points and both ends at the corners. Left EMPTY
        // rather than re-seeded with endpoints so the channel still serialises as "no curve" —
        // an empty list is what the params treat as untouched, and a stored (0,0)/(1,1) pair
        // would make every reset frame look edited. The endpoints reappear the moment the canvas
        // is clicked, via EnsureEndpoints.
        FinishDrag();
        _points.Clear();
        _hoverIdx = null;
        Cursor = ArrowCursor;
        _hasEndpoints = false;   // emptied: the ends are seeded again on the next click
        PointsChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    // ── coordinate helpers ─────────────────────────────────────────────────────
    private Rect Plot()
    {
        double m = Pad;
        return new Rect(m, m, Math.Max(1, Bounds.Width - 2 * m), Math.Max(1, Bounds.Height - 2 * m));
    }

    private Point ToWidget(double ux, double uy)
    {
        Rect r = Plot();
        return new Point(r.Left + ux * r.Width, r.Bottom - uy * r.Height);
    }

    private (double X, double Y) ToUnit(Point p)
    {
        Rect r = Plot();
        double x = Math.Clamp((p.X - r.Left) / r.Width, 0.0, 1.0);
        double y = Math.Clamp((r.Bottom - p.Y) / r.Height, 0.0, 1.0);
        return (x, y);
    }

    private int? Hit(Point pos)
    {
        int count = _points.Count == 0 ? 2 : _points.Count;
        for (int i = 0; i < count; i++)
        {
            Point p = HandlePoint(i);
            var offset = pos - ToWidget(p.X, p.Y);
            if (offset.X * offset.X + offset.Y * offset.Y <= HitRadius * HitRadius) return i;
        }
        return null;
    }

    private Point HandlePoint(int index) => _points.Count == 0 ? new Point(index, index) : _points[index];

    // ── interaction ────────────────────────────────────────────────────────────
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Point pos = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        // Both buttons act on the endpoints too, so they have to exist before the hit test.
        EnsureEndpoints();
        if (props.IsRightButtonPressed)
        {
            // Endpoints are not deletable: a curve with no start or end has no domain, and the
            // synthesiser would put them straight back on the next repaint anyway. Right-click
            // RESETS them to the corners instead, which is the useful meaning of "remove" here
            // and the only way back to a neutral curve once an end has been dragged.
            if (Hit(pos) is int di)
            {
                if (IsEndpoint(di))
                {
                    _points[di] = di == 0 ? new Point(0, 0) : new Point(1, 1);
                }
                else _points.RemoveAt(di);
                _dragIdx = null;
                PointsChanged?.Invoke(this, EventArgs.Empty);
                InvalidateVisual();
            }
            e.Handled = true;
            return;
        }
        // Left button
        if (Hit(pos) is int idx)
        {
            _dragIdx = idx;
            Point point = _points[idx];
            _grabOffset = pos - ToWidget(point.X, point.Y);
            EditBegan?.Invoke(this, EventArgs.Empty);
        }
        else if (Plot().Contains(pos))
        {
            var (ux, uy) = ToUnit(pos);
            // Insert in x order rather than appending. The list used to be sorted only at draw
            // time, which was enough while every point was interchangeable; now that index 0 and
            // index ^1 MEAN the two endpoints, an out-of-order append would make a mid-curve click
            // masquerade as an endpoint and drag the black point around.
            int at = _points.FindIndex(p => p.X > ux);
            if (at < 0) at = _points.Count;
            _points.Insert(at, new Point(ux, uy));
            _dragIdx = at;
            _grabOffset = default;
            EditBegan?.Invoke(this, EventArgs.Empty);
            PointsChanged?.Invoke(this, EventArgs.Empty);
        }
        if (_dragIdx is not null) e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        Point pos = e.GetPosition(this);
        if (_dragIdx is int di)
        {
            var (ux, uy) = ToUnit(pos - _grabOffset);
            if (IsEndpoint(di))
            {
                // An endpoint owns one axis and is pinned on the other, exactly as Lightroom's
                // curve ends behave: the LEFT end may slide right along the floor (raising the
                // black point — everything below it clips to the shadow value) and may lift off
                // the floor (a matte/faded black), but it may never leave x=0 heading left nor
                // cross the neighbour it must stay behind. The right end mirrors that.
                //
                // Clamping against the INNER neighbour rather than against 0/1 is what keeps the
                // x sequence strictly increasing, which BuildLut requires and silently refuses a
                // curve for when it is violated — the curve would just stop applying.
                const double MinGap = 1e-3;
                if (di == 0)
                {
                    double lim = _points.Count > 1 ? _points[1].X - MinGap : 1.0;
                    _points[0] = new Point(Math.Clamp(ux, 0.0, Math.Max(0.0, lim)), uy);
                }
                else
                {
                    double lim = _points.Count > 1 ? _points[^2].X + MinGap : 0.0;
                    _points[di] = new Point(Math.Clamp(ux, Math.Min(1.0, lim), 1.0), uy);
                }
            }
            else
            {
                // Interior points keep their old freedom, but must not slide past an endpoint —
                // now that the ends are real entries, overtaking one would reorder the list.
                double lo = _points[di - 1].X + 1e-3, hi = _points[di + 1].X - 1e-3;
                _points[di] = new Point(lo <= hi ? Math.Clamp(ux, lo, hi) : ux, uy);
            }
            PointsChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
        else
        {
            int? hit = Hit(pos);
            if (hit != _hoverIdx)
            {
                _hoverIdx = hit;
                Cursor = hit is not null ? HandCursor : ArrowCursor;
                InvalidateVisual();
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
        FinishDrag();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => FinishDrag();

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hoverIdx = null;
        Cursor = ArrowCursor;
        InvalidateVisual();
    }

    private void FinishDrag()
    {
        if (_dragIdx is null) return;
        _dragIdx = null;
        EditEnded?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    // ── rendering ──────────────────────────────────────────────────────────────
    public override void Render(DrawingContext ctx)
    {
        Rect r = Plot();
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        ctx.DrawRectangle(PlotBrush, null, r, 6, 6);

        if (_hist is { Length: > 1 } h)
        {
            var histogram = new StreamGeometry();
            using (var gc = histogram.Open())
            {
                gc.BeginFigure(r.BottomLeft, true);
                for (int i = 0; i < h.Length; i++)
                {
                    double x = r.Left + (double)i / (h.Length - 1) * r.Width;
                    double y = r.Bottom - Math.Clamp(h[i], 0.0, 1.0) * r.Height * 0.92;
                    gc.LineTo(new Point(x, y));
                }
                gc.LineTo(r.BottomRight);
                gc.EndFigure(true);
            }
            using (ctx.PushClip(new RoundedRect(r, 6)))
            using (ctx.PushOpacity(0.17))
                ctx.DrawGeometry(CurveBrush, null, histogram);
        }

        var grid = new Pen(GridBrush);
        for (int i = 1; i < 4; i++)
        {
            double fraction = i / 4.0;
            double x = r.Left + fraction * r.Width, y = r.Top + fraction * r.Height;
            ctx.DrawLine(grid, new Point(x, r.Top), new Point(x, r.Bottom));
            ctx.DrawLine(grid, new Point(r.Left, y), new Point(r.Right, y));
        }

        if (_points.Count > 0)
            ctx.DrawLine(new Pen(ReferenceBrush, 1, DashStyle.Dash), r.BottomLeft, r.TopRight);
        ctx.DrawGeometry(null, new Pen(CurveBrush, 1.6), BuildCurveGeometry());

        var ring = new Pen(CurveBrush, 1.5);
        var activeOutline = new Pen(PlotBrush, 1.5);
        int count = _points.Count == 0 ? 2 : _points.Count;
        for (int i = 0; i < count; i++)
        {
            Point p = HandlePoint(i);
            Point center = ToWidget(p.X, p.Y);
            bool active = i == _dragIdx || i == _hoverIdx;
            double radius = active ? 4.75 : 3.5;
            IBrush fill = active ? CurveBrush : PlotBrush;
            IPen outline = active ? activeOutline : ring;
            if (i == 0 || i == count - 1)
                ctx.DrawRectangle(fill, outline, new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2), 1.5, 1.5);
            else
                ctx.DrawEllipse(fill, outline, center, radius, radius);
        }
    }

    private StreamGeometry BuildCurveGeometry()
    {
        var geo = new StreamGeometry();
        using var gc = geo.Open();

        // Sanitise to strictly-increasing x, then hold outside the ends — the exact rule
        // Stage2.BuildLut applies to a curve with endpoints, so the drawn curve is the one that
        // renders. NO anchoring: the canvas materialises both ends (EnsureEndpoints) and the
        // params it feeds carry CurveHasEndpoints, so the first and last point are the curve's own
        // black and white point. Anchoring them would add a knot that bends the straight line
        // between two dragged ends — see the note in BuildLut.
        var ordered = _points.OrderBy(p => p.X).ToList();
        var xs = new List<double>();
        var ys = new List<double>();
        foreach (var p in ordered)
        {
            if (xs.Count > 0 && p.X <= xs[^1] + 1e-6) continue; // drop duplicate/backward x
            xs.Add(p.X); ys.Add(p.Y);
        }
        // An empty channel is the identity, drawn corner to corner by the fallback below.
        if (xs.Count == 0) { xs.Add(0); ys.Add(0); }

        bool first = true;
        if (xs.Count >= 2)
        {
            double x0 = xs[0], x1 = xs[^1];
            double y0 = Math.Clamp(ys[0], 0.0, 1.0), y1 = Math.Clamp(ys[^1], 0.0, 1.0);
            var pchip = new Pchip(xs.ToArray(), ys.ToArray());
            for (int i = 0; i < CurveSamples; i++)
            {
                double t = (double)i / (CurveSamples - 1);
                double v = t <= x0 ? y0
                         : t >= x1 ? y1
                         : Math.Clamp(pchip.Eval(t), 0.0, 1.0);
                Point wp = ToWidget(t, v);
                if (first) { gc.BeginFigure(wp, false); first = false; }
                else gc.LineTo(wp);
            }
        }
        else
        {
            gc.BeginFigure(ToWidget(0, 0), false);
            gc.LineTo(ToWidget(1, 1));
        }
        gc.EndFigure(false);
        return geo;
    }
}
