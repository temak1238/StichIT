using System.Collections.Concurrent;
using SkiaSharp;
using StichIT.Core;

namespace StichIT.App;

public enum ViewMode { Color, Symbol, Both, Photo }

/// <summary>Alles, was zum Zeichnen eines Musters vorbereitet werden kann. Wird im Render-Thread gezeichnet und nach
/// dem Erzeugen nicht mehr geändert (die Symbolblöcke entstehen dort beim ersten Gebrauch).</summary>
public sealed class PatternScene
{
    private const int Glyph = 64, AtlasColumns = 8, Block = 32;
    private static readonly SKSamplingOptions Sharp = new(SKFilterMode.Nearest), Soft = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private readonly int _width, _height;
    private readonly byte[] _data;   // Kopie: Der Render-Thread liest, während weiter gemalt wird
    private readonly ViewMode _mode;
    private readonly SKImage _cells, _atlas;
    private readonly SKImage? _paper;
    private readonly SKImage? _photo;
    private readonly SKColor[] _fill, _pale, _ink;
    private readonly ConcurrentDictionary<int, SymbolBlock> _blocks = new();
    private sealed record SymbolBlock(SKRect[] Sprites, SKRotationScaleMatrix[] Places, SKColor[] Colors);

    public PatternScene(Pattern p, ViewMode mode, int highlight, SKImage? photo)
    {
        _width = p.Width; _height = p.Height; _data = (byte[])p.Cells.Clone(); _mode = mode; _photo = photo;
        var fill = _fill = new SKColor[p.Colors.Count]; var pale = _pale = new SKColor[p.Colors.Count];
        _ink = new SKColor[p.Colors.Count];
        for (int i = 0; i < fill.Length; i++)
        {
            var c = new SKColor(p.Colors[i].Thread.Rgb | 0xFF000000);
            bool faded = highlight >= 0 && highlight != i;
            fill[i] = faded ? Mix(c, 0.12f) : c;
            // Reine Symbolansicht: weißes Papier, die gewählte Farbe gelb wie mit dem Textmarker
            pale[i] = highlight == i ? new SKColor(0xFF, 0xE8, 0x6B) : SKColors.White;
            bool dark = (mode == ViewMode.Symbol ? pale[i] : fill[i]).ToLuma() < 0.5f;
            _ink[i] = faded ? new SKColor(0xC4, 0xC8, 0xCE) : dark ? SKColors.White : SKColors.Black;
        }
        _cells = Raster(fill);
        _paper = mode == ViewMode.Symbol ? Raster(pale) : null;
        _atlas = Atlas(p);
    }

    /// <summary>Gleiche Farben und Ansicht, nur einzelne Kästchen geändert.</summary>
    private PatternScene(PatternScene old, Pattern p, int[] changed)
    {
        _width = p.Width; _height = p.Height; _data = (byte[])p.Cells.Clone();
        (_mode, _photo, _fill, _pale, _ink, _atlas) = (old._mode, old._photo, old._fill, old._pale, old._ink, old._atlas);
        _cells = Raster(_fill);
        _paper = _mode == ViewMode.Symbol ? Raster(_pale) : null;
        var stale = changed.Select(i => Key(i % _width / Block, i / _width / Block)).ToHashSet();
        foreach (var (key, block) in old._blocks) if (!stale.Contains(key)) _blocks[key] = block;
    }

    public PatternScene With(Pattern p, int[] changed) => new(this, p, changed);

    private static int Key(int bx, int by) => by * 1000 + bx;

    private static SKColor Mix(SKColor c, float share)
    {
        byte M(byte v) => (byte)(236 + (v - 236) * share);
        return new SKColor(M(c.Red), M(c.Green), M(c.Blue));
    }

    /// <summary>Ein Bildpunkt je Kästchen; vergrößert wird beim Zeichnen.</summary>
    private SKImage Raster(SKColor[] colors)
    {
        using var bmp = new SKBitmap(new SKImageInfo(_width, _height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var table = new uint[256];
        Array.Fill(table, 0xFFFFFFFFu);
        for (int i = 0; i < colors.Length; i++) table[i] = 0xFF000000u | (uint)colors[i].Blue << 16 | (uint)colors[i].Green << 8 | colors[i].Red;   // ABGR
        var px = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bmp.GetPixelSpan());
        for (int i = 0; i < px.Length; i++) px[i] = table[_data[i]];
        return SKImage.FromBitmap(bmp);
    }

    /// <summary>Überzug für abgehakte Kästchen: blassgrün, die Garnfarbe schimmert noch durch.</summary>
    public static SKImage DoneOverlay(Pattern p)
    {
        using var bmp = new SKBitmap(new SKImageInfo(p.Width, p.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var px = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bmp.GetPixelSpan());
        for (int i = 0; i < px.Length; i++) px[i] = p.Done[i] ? 0xD8C8ECC4u : 0;   // ABGR
        return SKImage.FromBitmap(bmp);
    }

    private static SKImage Atlas(Pattern p)
    {
        int rows = Math.Max(1, (p.Colors.Count + AtlasColumns - 1) / AtlasColumns);
        using var bmp = new SKBitmap(new SKImageInfo(AtlasColumns * Glyph, rows * Glyph, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        using var font = new SKFont(SKTypeface.FromFamilyName(null, SKFontStyle.Bold), Glyph * 0.72f);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        for (int i = 0; i < p.Colors.Count; i++)
        {
            string s = p.Colors[i].Symbol.ToString();
            font.MeasureText(s, out var b, paint);
            canvas.DrawText(s, (i % AtlasColumns + 0.5f) * Glyph - b.MidX, (i / AtlasColumns + 0.5f) * Glyph - b.MidY, SKTextAlign.Left, font, paint);
        }
        canvas.Flush();
        return SKImage.FromBitmap(bmp);
    }

    /// <param name="scale">Kästchenbreite in Einheiten der Ansicht.</param>
    public void Draw(SKCanvas canvas, float width, float height, float scale, float ox, float oy, SKImage? done = null, StitchLayer? layer = null, BackStitch? preview = null)
    {
        using var paint = new SKPaint();
        paint.Color = new SKColor(0x16, 0x1A, 0x21);
        canvas.DrawRect(0, 0, width, height, paint);
        paint.Color = SKColors.Black;
        var area = new SKRect(ox, oy, ox + _width * scale, oy + _height * scale);
        if (_mode == ViewMode.Photo && _photo != null) { canvas.DrawImage(_photo, area, Soft, paint); return; }

        bool symbols = _mode != ViewMode.Color && scale >= 7;
        canvas.DrawImage(_paper != null && symbols ? _paper : _cells, area, scale < 1 ? Soft : Sharp, paint);

        int x0 = Math.Max(0, (int)MathF.Floor(-ox / scale)), x1 = Math.Min(_width, (int)MathF.Ceiling((width - ox) / scale));
        int y0 = Math.Max(0, (int)MathF.Floor(-oy / scale)), y1 = Math.Min(_height, (int)MathF.Ceiling((height - oy) / scale));
        if (x0 >= x1 || y0 >= y1) return;

        if (symbols)
        {
            int saved = canvas.Save();
            canvas.Translate(ox, oy);
            canvas.Scale(scale);
            for (int by = y0 / Block; by <= (y1 - 1) / Block; by++)
                for (int bx = x0 / Block; bx <= (x1 - 1) / Block; bx++)
                    if (BlockAt(bx, by) is { Sprites.Length: > 0 } b)
                        canvas.DrawAtlas(_atlas, b.Sprites, b.Places, b.Colors, SKBlendMode.Modulate, Soft, paint);
            canvas.RestoreToCount(saved);
        }
        if (done != null) canvas.DrawImage(done, area, Sharp, paint);
        layer?.DrawParts(canvas, width, height, scale, ox, oy);
        DrawGrid(canvas, paint, area, scale, ox, oy, x0, x1, y0, y1);
        layer?.DrawLines(canvas, width, height, scale, ox, oy, preview);
        DrawRulers(canvas, paint, width, height, scale, ox, oy, x0, x1, y0, y1);
    }

    private SymbolBlock BlockAt(int bx, int by)
    {
        int key = Key(bx, by);
        if (_blocks.TryGetValue(key, out var block)) return block;
        var sprites = new List<SKRect>(Block * Block); var places = new List<SKRotationScaleMatrix>(Block * Block); var colors = new List<SKColor>(Block * Block);
        for (int y = by * Block; y < Math.Min(_height, (by + 1) * Block); y++)
            for (int x = bx * Block; x < Math.Min(_width, (bx + 1) * Block); x++)
            {
                byte c = _data[y * _width + x];
                if (c == Pattern.Empty) continue;
                sprites.Add(SKRect.Create(c % AtlasColumns * Glyph, c / AtlasColumns * Glyph, Glyph, Glyph));
                places.Add(new SKRotationScaleMatrix(1f / Glyph, 0, x, y));
                colors.Add(_ink[c]);
            }
        return _blocks[key] = new SymbolBlock(sprites.ToArray(), places.ToArray(), colors.ToArray());
    }

    private static void DrawGrid(SKCanvas canvas, SKPaint paint, SKRect area, float scale, float ox, float oy, int x0, int x1, int y0, int y1)
    {
        // Feines Raster erst, wenn es nicht alles zudeckt; Zehnerlinien immer ab gut 2 Punkten je Kästchen
        for (int pass = 0; pass < 2; pass++)
        {
            int step = pass == 0 ? 1 : 10;
            if (scale < (pass == 0 ? 6 : 2.2f)) continue;
            paint.Color = pass == 0 ? new SKColor(0, 0, 0, 70) : new SKColor(0, 0, 0, 200);
            paint.StrokeWidth = pass == 0 ? 0.6f : scale >= 6 ? 1.6f : 0.8f;
            for (int x = (x0 + step - 1) / step * step; x <= x1; x += step) canvas.DrawLine(ox + x * scale, area.Top, ox + x * scale, area.Bottom, paint);
            for (int y = (y0 + step - 1) / step * step; y <= y1; y += step) canvas.DrawLine(area.Left, oy + y * scale, area.Right, oy + y * scale, paint);
        }
    }

    private static readonly SKFont RulerFont = new(SKTypeface.Default, 12);

    private static void DrawRulers(SKCanvas canvas, SKPaint paint, float width, float height, float scale, float ox, float oy, int x0, int x1, int y0, int y1)
    {
        const float band = 22;
        int step = 10;
        while (step * scale < 34) step *= step.ToString()[0] == '2' ? 5 : 2;
        paint.Color = new SKColor(0x16, 0x1A, 0x21);
        canvas.DrawRect(0, 0, width, band, paint);
        canvas.DrawRect(0, band, band + 8, height, paint);
        paint.Color = new SKColor(0xD5, 0xDB, 0xE3);
        paint.IsAntialias = true;
        for (int x = (x0 + step - 1) / step * step; x <= x1; x += step)
            if (ox + x * scale > band + 20) canvas.DrawText(x.ToString(), ox + x * scale, 15, SKTextAlign.Center, RulerFont, paint);
        for (int y = (y0 + step - 1) / step * step; y <= y1; y += step)
            if (oy + y * scale > band + 10) canvas.DrawText(y.ToString(), band + 4, oy + y * scale + 4, SKTextAlign.Right, RulerFont, paint);
        paint.IsAntialias = false;
    }
}

internal static class ColorExtensions
{
    public static float ToLuma(this SKColor c) => (0.299f * c.Red + 0.587f * c.Green + 0.114f * c.Blue) / 255f;
}
