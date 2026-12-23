using SkiaSharp;
using StichIT.Core;

namespace StichIT.App;

/// <summary>Teil- und Rückstiche zum Zeichnen über dem Raster; Kopie des Stands, weil im Render-Thread gezeichnet wird.</summary>
public sealed class StitchLayer
{
    private static readonly SKColor DoneColor = new(0xE4, 0xE8, 0xEC), CheckColor = new(0x12, 0x6B, 0x2E);
    private static readonly SKTypeface Bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);

    private readonly PartStitch[] _parts;
    private readonly BackStitch[] _lines;
    private readonly SKColor[] _colors;
    private readonly string[] _symbols;
    private readonly int _highlight;
    private readonly bool _showSymbols;
    private readonly float _symbolsFrom;

    public StitchLayer(Pattern p, ViewMode mode, int highlight, bool forPrint = false)
    {
        _parts = [.. p.PartStitches]; _lines = [.. p.BackStitches];
        _colors = p.Colors.Select(c => new SKColor(c.Thread.Rgb | 0xFF000000)).ToArray();
        _symbols = p.Colors.Select(c => c.Symbol.ToString()).ToArray();
        _highlight = highlight;
        _symbolsFrom = forPrint ? 0 : 18;
        _showSymbols = mode != ViewMode.Color;
    }

    private bool Faded(int color) => _highlight >= 0 && _highlight != color;

    /// <summary>Fadenweg im Kästchen: ein halber Stich von Ecke zu Ecke, ein Viertel von der Ecke zur Mitte.</summary>
    private static (float X1, float Y1, float X2, float Y2) Path(PartKind k) => k switch
    {
        PartKind.HalfUp => (0, 1, 1, 0),
        PartKind.HalfDown => (0, 0, 1, 1),
        PartKind.QuarterTopLeft => (0, 0, 0.5f, 0.5f),
        PartKind.QuarterTopRight => (1, 0, 0.5f, 0.5f),
        PartKind.QuarterBottomLeft => (0, 1, 0.5f, 0.5f),
        _ => (1, 1, 0.5f, 0.5f),
    };

    public void DrawParts(SKCanvas canvas, float width, float height, float scale, float ox, float oy)
    {
        if (_parts.Length == 0) return;
        using var line = new SKPaint { IsStroke = true, IsAntialias = true, StrokeCap = SKStrokeCap.Butt };
        using var text = new SKPaint { IsAntialias = true };
        using var font = new SKFont(Bold, scale * 0.34f);
        foreach (var s in _parts)
        {
            float x = ox + s.X * scale, y = oy + s.Y * scale;
            if (x > width || y > height || x + scale < 0 || y + scale < 0) continue;
            var (ax, ay, bx, by) = Path(s.Kind);
            // Etwas Abstand zu den Ecken, damit der Stich im Kästchen bleibt
            const float inset = 0.14f;
            float dx = Math.Sign(bx - ax) * inset, dy = Math.Sign(by - ay) * inset;
            bool half = s.Kind is PartKind.HalfUp or PartKind.HalfDown;
            ax += dx; ay += dy;
            if (half) { bx -= dx; by -= dy; }
            // Auf Papier zählt der Fortschritt nicht
            bool done = s.Done && _symbolsFrom > 0;
            var c = done ? DoneColor : _colors[s.Color];
            byte alpha = (byte)(Faded(s.Color) ? 50 : 255);
            if (scale >= 7)
            {
                line.Color = SKColors.Black.WithAlpha((byte)(alpha * 0.55f));
                line.StrokeWidth = scale * 0.34f + 1.4f;
                canvas.DrawLine(x + ax * scale, y + ay * scale, x + bx * scale, y + by * scale, line);
            }
            line.Color = c.WithAlpha(alpha);
            line.StrokeWidth = scale * 0.34f;
            canvas.DrawLine(x + ax * scale, y + ay * scale, x + bx * scale, y + by * scale, line);
            float cx = half ? 0.5f : (ax + bx) / 2, cy = half ? 0.5f : (ay + by) / 2;
            if (done && scale >= 11)
            {
                float u = scale * 0.13f, mx = x + cx * scale, my = y + cy * scale;
                line.Color = CheckColor.WithAlpha(alpha); line.StrokeWidth = Math.Max(1.2f, scale * 0.07f);
                canvas.DrawLine(mx - u, my, mx - u * 0.25f, my + u * 0.7f, line);
                canvas.DrawLine(mx - u * 0.25f, my + u * 0.7f, mx + u, my - u * 0.8f, line);
            }
            if (!_showSymbols || scale < _symbolsFrom || done) continue;
            text.Color = (c.ToLuma() < 0.5f ? SKColors.White : SKColors.Black).WithAlpha(alpha);
            font.MeasureText(_symbols[s.Color], out var b, text);
            canvas.DrawText(_symbols[s.Color], x + cx * scale - b.MidX, y + cy * scale - b.MidY, SKTextAlign.Left, font, text);
        }
    }

    /// <param name="preview">Rückstich, der gerade gezogen wird.</param>
    public void DrawLines(SKCanvas canvas, float width, float height, float scale, float ox, float oy, BackStitch? preview)
    {
        if (_lines.Length == 0 && preview == null) return;
        using var paint = new SKPaint { IsStroke = true, IsAntialias = true, StrokeCap = SKStrokeCap.Round };
        float w = Math.Max(1.4f, scale * 0.15f);
        foreach (var l in _lines) Line(l, Faded(l.Color) ? (byte)60 : (byte)255);
        if (preview != null)
        {
            Line(preview, 255);
            paint.IsStroke = false; paint.Color = new SKColor(0x5B, 0x8D, 0xEF);
            canvas.DrawCircle(ox + preview.X1 * scale / 2, oy + preview.Y1 * scale / 2, Math.Max(5, w), paint);
            canvas.DrawCircle(ox + preview.X2 * scale / 2, oy + preview.Y2 * scale / 2, Math.Max(5, w), paint);
        }

        void Line(BackStitch l, byte alpha)
        {
            float x1 = ox + l.X1 * scale / 2, y1 = oy + l.Y1 * scale / 2, x2 = ox + l.X2 * scale / 2, y2 = oy + l.Y2 * scale / 2;
            if (Math.Max(x1, x2) < -w || Math.Max(y1, y2) < -w || Math.Min(x1, x2) > width + w || Math.Min(y1, y2) > height + w) return;
            var c = _colors[l.Color];
            if (scale >= 4)
            {
                // Heller oder dunkler Saum, sonst verschwindet die Linie auf gleichfarbigen Stichen
                paint.Color = (c.ToLuma() < 0.5f ? SKColors.White : SKColors.Black).WithAlpha((byte)(alpha * 0.75f));
                paint.StrokeWidth = w + Math.Clamp(scale * 0.08f, 1.2f, 3);
                canvas.DrawLine(x1, y1, x2, y2, paint);
            }
            paint.Color = c.WithAlpha(alpha);
            paint.StrokeWidth = w;
            canvas.DrawLine(x1, y1, x2, y2, paint);
        }
    }
}
