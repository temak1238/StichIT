using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using StichIT.Core;

namespace StichIT.App;

/// <summary>Foto mit Ausschnittrahmen. Ecken und Kanten ziehen ändert die Größe, im Rahmen ziehen verschiebt ihn.</summary>
public sealed class CropView : Control
{
    private const double Space = 24, Grab = 28;
    private SKImage? _photo;
    private PhotoAdjust _adjust = new();
    private SKColorFilter? _filter;
    private IPointer? _pointer;
    private Point _from;
    private PhotoAdjust _start = new();
    // Welche Seiten der Zug bewegt
    private bool _left, _top, _right, _bottom;

    public event Action? CropChanged;

    public CropView() => ClipToBounds = true;

    public PhotoAdjust Adjust
    {
        get => _adjust;
        set
        {
            if (_filter == null || (value.Brightness, value.Contrast) != (_adjust.Brightness, _adjust.Contrast))
                _filter = ImageLoader.ToneFilter(value);
            _adjust = value;
            InvalidateVisual();
        }
    }

    public void Show(SKImage? photo, PhotoAdjust adjust)
    {
        _photo = photo; _pointer = null;
        Adjust = adjust;
    }

    /// <summary>Lage des ganzen Fotos in der Ansicht.</summary>
    public Rect PhotoArea
    {
        get
        {
            if (_photo == null) return default;
            double w = Math.Max(1, Bounds.Width - 2 * Space), h = Math.Max(1, Bounds.Height - 2 * Space);
            double s = Math.Min(w / _photo.Width, h / _photo.Height);
            return new Rect((Bounds.Width - _photo.Width * s) / 2, (Bounds.Height - _photo.Height * s) / 2, _photo.Width * s, _photo.Height * s);
        }
    }

    private static Rect Frame(PhotoAdjust a, Rect area) =>
        new(area.X + a.X * area.Width, area.Y + a.Y * area.Height, a.Width * area.Width, a.Height * area.Height);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_photo == null || _pointer != null) return;
        var p = e.GetPosition(this);
        var r = Frame(_adjust, PhotoArea);
        if (!r.Inflate(Grab).Contains(p)) return;
        // Bei kleinem Rahmen gewinnt die nähere Seite, und innen bleibt Platz zum Verschieben
        double gx = Math.Min(Grab, r.Width / 3), gy = Math.Min(Grab, r.Height / 3);
        _left = p.X < r.X + gx; _right = !_left && p.X > r.Right - gx;
        _top = p.Y < r.Y + gy; _bottom = !_top && p.Y > r.Bottom - gy;
        _pointer = e.Pointer; _from = p; _start = _adjust;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pointer != e.Pointer || _photo == null) return;
        var area = PhotoArea;
        double dx = (e.GetPosition(this).X - _from.X) / area.Width, dy = (e.GetPosition(this).Y - _from.Y) / area.Height;
        bool move = !(_left || _right || _top || _bottom);
        // Kleinster Ausschnitt: 20 Bildpunkte oder ein Zwanzigstel
        var (x, w) = Side(_start.X, _start.Width, dx, _left, _right, move, Math.Min(1, Math.Max(0.05, 20.0 / _photo.Width)));
        var (y, h) = Side(_start.Y, _start.Height, dy, _top, _bottom, move, Math.Min(1, Math.Max(0.05, 20.0 / _photo.Height)));
        _adjust = _adjust with { X = x, Y = y, Width = w, Height = h };
        InvalidateVisual();
        CropChanged?.Invoke();
        e.Handled = true;
    }

    private static (double From, double Size) Side(double from, double size, double d, bool low, bool high, bool move, double min)
    {
        double to = from + size;
        if (move) { from = Math.Clamp(from + d, 0, 1 - size); return (from, size); }
        if (low) from = Math.Clamp(from + d, 0, Math.Max(0, to - min));
        if (high) to = Math.Clamp(to + d, Math.Min(1, from + min), 1);
        return (from, to - from);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (_pointer == e.Pointer) _pointer = null; }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); if (_pointer == e.Pointer) _pointer = null; }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_photo != null) context.Custom(new Operation(new Rect(Bounds.Size), _photo, _filter, PhotoArea.ToSKRect(), Frame(_adjust, PhotoArea).ToSKRect()));
    }

    private sealed class Operation(Rect bounds, SKImage photo, SKColorFilter? filter, SKRect area, SKRect frame) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => bounds.Contains(p);
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var c = lease.SkCanvas;
            using var paint = new SKPaint { ColorFilter = filter };
            c.DrawImage(photo, area, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            paint.ColorFilter = null;

            // Außerhalb abdunkeln
            paint.Color = new SKColor(0x0F, 0x11, 0x15, 185);
            c.DrawRect(new SKRect(area.Left, area.Top, area.Right, frame.Top), paint);
            c.DrawRect(new SKRect(area.Left, frame.Bottom, area.Right, area.Bottom), paint);
            c.DrawRect(new SKRect(area.Left, frame.Top, frame.Left, frame.Bottom), paint);
            c.DrawRect(new SKRect(frame.Right, frame.Top, area.Right, frame.Bottom), paint);

            paint.IsAntialias = true; paint.IsStroke = true;
            paint.Color = SKColors.White.WithAlpha(110); paint.StrokeWidth = 1;
            for (int i = 1; i < 3; i++)
            {
                float x = frame.Left + frame.Width * i / 3, y = frame.Top + frame.Height * i / 3;
                c.DrawLine(x, frame.Top, x, frame.Bottom, paint);
                c.DrawLine(frame.Left, y, frame.Right, y, paint);
            }
            foreach (var (color, width) in new[] { (SKColors.Black.WithAlpha(150), 4f), (SKColors.White, 2f) })
            {
                paint.Color = color; paint.StrokeWidth = width;
                c.DrawRect(frame, paint);
            }
            paint.IsStroke = false;
            foreach (float x in new[] { frame.Left, frame.MidX, frame.Right })
                foreach (float y in new[] { frame.Top, frame.MidY, frame.Bottom })
                {
                    if (x == frame.MidX && y == frame.MidY) continue;
                    paint.Color = SKColors.Black.WithAlpha(150); c.DrawCircle(x, y, 9, paint);
                    paint.Color = SKColors.White; c.DrawCircle(x, y, 7, paint);
                }
        }
    }
}
