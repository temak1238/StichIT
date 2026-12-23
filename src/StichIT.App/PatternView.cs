using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using StichIT.Core;

namespace StichIT.App;

public enum Tool
{
    /// <summary>Verschieben, Antippen meldet das Kästchen.</summary>
    Hand,
    Mark, Paint, Erase,
    /// <summary>Rückstich von Punkt zu Punkt ziehen.</summary>
    Line,
    /// <summary>Wirkt beim Antippen, Ziehen verschiebt.</summary>
    Fill, Pick,
}

/// <summary>Zeigt ein Muster. Was ein Finger, Stift oder die Maus tut, bestimmt das Werkzeug; zwei Finger verschieben
/// und zoomen immer, dazu Mausrad und rechte Maustaste.</summary>
public sealed class PatternView : Control
{
    private const float MaxScale = 90, TapSlop = 8;

    private Pattern? _pattern;
    private PatternEditor? _editor;
    private SKImage? _done;
    private StitchLayer? _layer;
    private int _layerVersion = -1;
    /// <summary>Rückstich, der gerade gezogen wird.</summary>
    private BackStitch? _line;
    private Point _erasedAt;
    private int _doneVersion = -1, _cellVersion = -1, _paletteVersion = -1;
    private int? _strokePointer;
    private bool _strokeByPen;
    private SKImage? _photo;
    private PatternScene? _scene;
    private ViewMode _mode = ViewMode.Both;
    private int _highlight = -1;
    private double _scale = 1, _ox, _oy;
    private bool _fitted = true;

    private readonly Dictionary<int, Point> _pointers = new();
    private Point _pressedAt;
    private bool _moved;
    private readonly FrameMeter _meter = new();

    /// <summary>Angetipptes Kästchen (Spalte, Zeile ab 0).</summary>
    public event Action<int, int>? CellTapped;
    /// <summary>Nach einer Bewegung: Bilder je Sekunde.</summary>
    public event Action<double>? SpeedMeasured;

    public PatternView() => ClipToBounds = true;

    public ViewMode Mode { get => _mode; set { if (_mode != value) { _mode = value; Rebuild(); } } }
    /// <summary>Hervorgehobene Farbe oder -1.</summary>
    public int Highlight { get => _highlight; set { if (_highlight != value) { _highlight = value; Rebuild(); } } }
    public double CellSize => _scale;
    public Tool Tool { get; set; }
    /// <summary>Platz der Malfarbe oder -1.</summary>
    public int PaintColor { get; set; } = -1;
    /// <summary>Stichart beim Malen.</summary>
    public StitchShape Shape { get; set; }
    /// <summary>Der Radierer entfernt Rückstiche statt Kreuz- und Teilstichen.</summary>
    public bool EraseLines { get; set; }
    /// <summary>Rückstiche rasten auch auf halben Kästchen ein, sonst nur auf den Ecken.</summary>
    public bool SnapToHalf { get; set; }

    public void Show(Pattern? pattern, PatternEditor? editor, SKImage? photo)
    {
        _strokePointer = null; _pointers.Clear(); _line = null;
        _editor = editor; _done = null; _doneVersion = -1;
        bool sameSize = _pattern != null && pattern != null && _pattern.Width == pattern.Width && _pattern.Height == pattern.Height;
        _pattern = pattern; _photo = photo; _highlight = -1;
        if (!sameSize) Fit();
        Rebuild();
    }

    public void Fit()
    {
        _fitted = true;
        if (_pattern == null || Bounds.Width <= 0) return;
        const double left = 34, top = 26, gap = 8;
        double w = Math.Max(1, Bounds.Width - left - gap), h = Math.Max(1, Bounds.Height - top - gap);
        _scale = Math.Min(w / _pattern.Width, h / _pattern.Height);
        _ox = left + (w - _pattern.Width * _scale) / 2;
        _oy = top + (h - _pattern.Height * _scale) / 2;
        InvalidateVisual();
    }

    public void Zoom(double factor, Point center)
    {
        if (_pattern == null) return;
        double min = Math.Min(1, 0.5 * Math.Min(Bounds.Width / _pattern.Width, Bounds.Height / _pattern.Height));
        double s = Math.Clamp(_scale * factor, min, MaxScale);
        _ox = center.X - (center.X - _ox) * s / _scale;
        _oy = center.Y - (center.Y - _oy) * s / _scale;
        _scale = s; _fitted = false;
        KeepVisible();
    }

    private void Pan(Vector d) { _ox += d.X; _oy += d.Y; _fitted = false; KeepVisible(); }

    /// <summary>Ein Stück des Musters bleibt immer im Bild.</summary>
    private void KeepVisible()
    {
        const double rest = 80;
        _ox = Math.Clamp(_ox, rest - _pattern!.Width * _scale, Math.Max(rest, Bounds.Width - rest));
        _oy = Math.Clamp(_oy, rest - _pattern.Height * _scale, Math.Max(rest, Bounds.Height - rest));
        InvalidateVisual();
    }

    private void Rebuild()
    {
        _scene = _pattern == null ? null : new PatternScene(_pattern, _mode, _highlight, _photo);
        _layer = null;
        if (_editor != null) { _editor.TakeDirty(); _cellVersion = _editor.CellVersion; _paletteVersion = _editor.PaletteVersion; }
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_fitted) Fit();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_pattern == null) return;
        var point = e.GetCurrentPoint(this);
        var p = point.Position;
        e.Handled = true;
        if (_strokePointer != null)
        {
            // Handballen neben dem Stift nicht beachten; ein zweiter Finger macht aus dem Abhaken eine Zoomgeste,
            // und der Stift hat Vorrang vor einem aufliegenden Finger
            if (_strokeByPen) return;
            _editor!.Cancel();
            _strokePointer = null; _line = null;
            _moved = true;
            InvalidateVisual();
        }
        bool pen = e.Pointer.Type == PointerType.Pen;
        if (pen) _pointers.Clear();
        StrokeKind? kind = Tool switch
        {
            Tool.Mark => StrokeKind.Mark,
            Tool.Paint when PaintColor >= 0 => point.Properties.IsEraser ? StrokeKind.Erase : StrokeKind.Paint,
            Tool.Erase => EraseLines ? StrokeKind.EraseLines : StrokeKind.Erase,
            Tool.Line when point.Properties.IsEraser => StrokeKind.EraseLines,
            _ => null,
        };
        bool line = Tool == Tool.Line && kind == null && PaintColor >= 0;
        if ((kind != null || line) && _editor != null && _mode != ViewMode.Photo && _pointers.Count == 0 && point.Properties is { IsRightButtonPressed: false, IsMiddleButtonPressed: false })
        {
            _strokePointer = e.Pointer.Id; _strokeByPen = pen;
            // Für den Fall, dass gleich ein zweiter Finger dazukommt
            if (!pen) _pointers[e.Pointer.Id] = p;
            _pressedAt = p; _moved = false; _meter.Start();
            if (line)
            {
                var (sx, sy) = Snap(p);
                _line = new BackStitch(sx, sy, sx, sy, PaintColor);
            }
            else
            {
                var k = kind!.Value;
                _quarter = k == StrokeKind.Paint && Shape == StitchShape.Quarter;
                var (cx, cy) = StrokeCell(p);
                _editor.Begin(k, cx, cy, k == StrokeKind.Mark ? _highlight : PaintColor, k == StrokeKind.Mark && point.Properties.IsEraser ? false : null, Shape);
                _erasedAt = p;
                Erase(p);
            }
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }
        if (_pointers.Count == 0) { _pressedAt = p; _moved = false; _meter.Start(); } else _moved = true;
        if (_pointers.Count < 2) _pointers[e.Pointer.Id] = p;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pattern == null) return;
        var now = e.GetPosition(this);
        if (_strokePointer == e.Pointer.Id)
        {
            foreach (var step in e.GetIntermediatePoints(this))
            {
                if (_line != null)
                {
                    var (sx, sy) = Snap(step.Position);
                    _line = _line with { X2 = sx, Y2 = sy };
                    continue;
                }
                var (cx, cy) = StrokeCell(step.Position);
                _editor!.Extend(cx, cy);
                Erase(step.Position);
            }
            if (_pointers.ContainsKey(e.Pointer.Id)) _pointers[e.Pointer.Id] = now;
            e.Handled = true;
            InvalidateVisual();
            return;
        }
        if (!_pointers.TryGetValue(e.Pointer.Id, out var old)) return;
        if (!_moved)
        {
            if (Distance(now, _pressedAt) < TapSlop) return;
            _moved = true;
        }
        if (_pointers.Count == 1) Pan(now - old);
        else
        {
            var other = _pointers.First(k => k.Key != e.Pointer.Id).Value;
            Point c0 = Middle(old, other), c1 = Middle(now, other);
            double d0 = Distance(old, other), d1 = Distance(now, other);
            Pan(c1 - c0);
            if (d0 > 10 && d1 > 10) Zoom(d1 / d0, c1);
        }
        _pointers[e.Pointer.Id] = now;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (EndStroke(e.Pointer, true)) return;
        if (!_pointers.Remove(e.Pointer.Id) || _pointers.Count > 0 || _pattern == null) return;
        if (_moved) { if (_meter.Stop() is { } fps) SpeedMeasured?.Invoke(fps); return; }
        var (x, y) = CellAt(_pressedAt);
        if (x >= 0 && y >= 0 && x < _pattern.Width && y < _pattern.Height) CellTapped?.Invoke(x, y);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (EndStroke(e.Pointer, false)) return;
        _pointers.Remove(e.Pointer.Id);
    }

    /// <param name="finished">false = vom System abgebrochen; ein halb gezogener Rückstich verfällt dann.</param>
    private bool EndStroke(IPointer pointer, bool finished)
    {
        if (_strokePointer != pointer.Id) return false;
        _strokePointer = null;
        _pointers.Remove(pointer.Id);
        _editor!.End();
        if (_line is { } l)
        {
            _line = null;
            if (finished) _editor.AddLine(l);
            InvalidateVisual();
        }
        return true;
    }

    /// <summary>Radierer für Rückstiche entlang der Bewegung, auch bei schnellen Zügen lückenlos.</summary>
    private void Erase(Point to)
    {
        // Mindestens 10 Punkte Fangbereich, damit es auch klein gezoomt gelingt
        double radius = Math.Max(0.25, 10 / _scale);
        int n = Math.Max(1, (int)Math.Ceiling(Distance(_erasedAt, to) / _scale / radius));
        for (int i = 1; i <= n; i++)
        {
            var p = _erasedAt + (to - _erasedAt) * (i / (double)n);
            _editor!.EraseLines((p.X - _ox) / _scale, (p.Y - _oy) / _scale, radius);
        }
        _erasedAt = to;
    }

    private bool _quarter;

    /// <summary>Kästchen, bei Viertelstichen das Viertel (in halben Kästchen).</summary>
    private (int X, int Y) StrokeCell(Point p) => _quarter
        ? ((int)Math.Floor((p.X - _ox) / _scale * 2), (int)Math.Floor((p.Y - _oy) / _scale * 2)) : CellAt(p);

    /// <summary>Nächster Rasterpunkt in halben Kästchen, innerhalb des Musters.</summary>
    private (int X, int Y) Snap(Point p)
    {
        int step = SnapToHalf ? 1 : 2;
        int At(double v, int size) => Math.Clamp((int)Math.Round(v / _scale * 2 / step) * step, 0, size * 2);
        return (At(p.X - _ox, _pattern!.Width), At(p.Y - _oy, _pattern.Height));
    }

    private (int X, int Y) CellAt(Point p) => ((int)Math.Floor((p.X - _ox) / _scale), (int)Math.Floor((p.Y - _oy) / _scale));

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Zoom(Math.Pow(1.2, e.Delta.Y), e.GetPosition(this));
        e.Handled = true;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static Point Middle(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    public override void Render(DrawingContext context)
    {
        // Ohne gezeichnete Fläche bekäme die Ansicht keine Eingaben
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_scene == null) return;
        if (_editor != null && (_cellVersion != _editor.CellVersion || _paletteVersion != _editor.PaletteVersion))
        {
            var changed = _editor.TakeDirty();
            _scene = changed == null || _paletteVersion != _editor.PaletteVersion
                ? new PatternScene(_editor.Pattern, _mode, _highlight, _photo) : _scene.With(_editor.Pattern, changed);
            if (_paletteVersion != _editor.PaletteVersion) _layer = null;
            _cellVersion = _editor.CellVersion; _paletteVersion = _editor.PaletteVersion;
        }
        if (_editor != null && _doneVersion != _editor.DoneVersion)
        {
            _doneVersion = _editor.DoneVersion;
            _done = _editor.Done > 0 ? PatternScene.DoneOverlay(_editor.Pattern) : null;
        }
        if (_editor != null && (_layer == null || _layerVersion != _editor.LayerVersion))
        {
            _layerVersion = _editor.LayerVersion;
            _layer = new StitchLayer(_editor.Pattern, _mode, _highlight);
        }
        context.Custom(new DrawOperation(new Rect(Bounds.Size), _scene, _done, _layer, _line, _meter, (float)_scale, (float)_ox, (float)_oy));
    }

    private sealed class DrawOperation(Rect bounds, PatternScene scene, SKImage? done, StitchLayer? layer, BackStitch? preview, FrameMeter meter, float scale, float ox, float oy) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            scene.Draw(lease.SkCanvas, (float)bounds.Width, (float)bounds.Height, scale, ox, oy, done, layer, preview);
            meter.Frame();
        }
    }

    /// <summary>Zählt gezeichnete Bilder während einer Bewegung. Pausen ohne Bewegung zählen nicht mit.</summary>
    private sealed class FrameMeter
    {
        private readonly object _lock = new();
        private long _last; private double _seconds; private int _frames;

        public void Start() { lock (_lock) { _last = 0; _seconds = 0; _frames = 0; } }

        public void Frame()
        {
            lock (_lock)
            {
                long now = Stopwatch.GetTimestamp();
                if (_last != 0 && Stopwatch.GetElapsedTime(_last, now).TotalSeconds is var s and < 0.25) { _seconds += s; _frames++; }
                _last = now;
            }
        }

        public double? Stop() { lock (_lock) return _frames >= 10 ? _frames / _seconds : null; }
    }
}
