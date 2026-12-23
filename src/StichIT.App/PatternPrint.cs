using System.Globalization;
using SkiaSharp;
using StichIT.Core;

namespace StichIT.App;

/// <param name="Color">Farbige Kästchen mit Symbolen, sonst schwarz auf weiß.</param>
/// <param name="CellMm">Kästchengröße auf dem Papier.</param>
/// <param name="Count">Stoff: Stiche je Zoll.</param>
/// <param name="Strands">Fäden in der Nadel.</param>
/// <param name="ListOnly">Nur die Garnliste.</param>
public sealed record PrintOptions(string Name, bool Color, double CellMm, double Count, int Strands, bool ListOnly);

/// <summary>Druckfassung auf A4: Übersicht, Garnliste mit Verbrauch, Muster auf mehreren Seiten.</summary>
public sealed class PatternPrint
{
    private const float Mm = 72 / 25.4f, PageW = 210 * Mm, PageH = 297 * Mm, Margin = 12 * Mm, HeadH = 9 * Mm, Ruler = 6 * Mm, FootH = 7 * Mm;
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
    private static readonly SKColor Dim = new(0x60, 0x66, 0x70), Rule = new(0xB8, 0xBE, 0xC6);

    private readonly Pattern _p;
    private readonly PrintOptions _o;
    private readonly float _cell;
    private readonly SKTypeface _regular = SKTypeface.FromFamilyName(null, SKFontStyle.Normal), _bold = SKTypeface.FromFamilyName(null, SKFontStyle.Bold);
    private readonly StitchLayer _layer;
    private readonly List<Action<SKCanvas>> _pages = new();

    /// <summary>Kästchen je Musterseite, immer volle Zehner.</summary>
    public int Columns { get; }
    public int Rows { get; }
    public int PageCount => _pages.Count;

    /// <param name="p">Wird gelesen, solange gedruckt wird; bei Bedarf vorher kopieren.</param>
    public PatternPrint(Pattern p, PrintOptions o)
    {
        _p = p; _o = o;
        _cell = (float)o.CellMm * Mm;
        Columns = Math.Max(10, (int)((PageW - 2 * Margin - Ruler) / _cell) / 10 * 10);
        Rows = Math.Max(10, (int)((PageH - 2 * Margin - HeadH - Ruler - FootH) / _cell) / 10 * 10);
        _layer = new StitchLayer(p, ViewMode.Both, -1, forPrint: true);

        var needs = ThreadUsage.Calculate(p, o.Count, o.Strands);
        const int perPage = 34;
        if (!o.ListOnly) _pages.Add(Overview);
        for (int i = 0; i < Math.Max(1, needs.Count); i += perPage)
        {
            var part = needs.Skip(i).Take(perPage).ToArray();
            bool last = i + perPage >= needs.Count;
            _pages.Add(c => ThreadList(c, part, needs, last));
        }
        if (o.ListOnly) return;
        for (int y = 0; y < p.Height; y += Rows)
            for (int x = 0; x < p.Width; x += Columns) { int cx = x, cy = y; _pages.Add(c => Chart(c, cx, cy)); }
    }

    public void WritePdf(Stream target)
    {
        using var stream = new SKManagedWStream(target);
        using var doc = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = _o.Name, Creator = "StichIT", Creation = DateTime.Now });
        for (int i = 0; i < _pages.Count; i++) { Draw(doc.BeginPage(PageW, PageH), i); doc.EndPage(); }
        doc.Close();
    }

    /// <summary>Eine Seite zeichnen (Maße in Punkt, 1/72 Zoll).</summary>
    public void Draw(SKCanvas c, int page)
    {
        _pages[page](c);
        Text(c, $"Seite {page + 1} von {_pages.Count}", PageW - Margin, PageH - Margin, 8, Dim, SKTextAlign.Right);
        Text(c, "Farben am Bildschirm und im Druck sind Näherungen, es gilt die DMC-Nummer.", Margin, PageH - Margin, 8, Dim);
    }

    private void Text(SKCanvas c, string s, float x, float y, float size, SKColor color, SKTextAlign align = SKTextAlign.Left, bool bold = false, float maxWidth = float.MaxValue)
    {
        using var font = new SKFont(bold ? _bold : _regular, size);
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        if (font.MeasureText(s, paint) > maxWidth)
        {
            while (s.Length > 1 && font.MeasureText(s + "…", paint) > maxWidth) s = s[..^1];
            s += "…";
        }
        c.DrawText(s, x, y, align, font, paint);
    }

    private static string N(int n) => n.ToString("N0", De);
    private static string F(double v, string f = "0.0") => v.ToString(f, De);
    private SKColor ColorOf(int slot) => new(_p.Colors[slot].Thread.Rgb | 0xFF000000);

    // ------------------------------------------------------------------ Übersicht

    private void Overview(SKCanvas c)
    {
        float y = Margin + 18;
        Text(c, _o.Name, Margin, y, 22, SKColors.Black, bold: true, maxWidth: PageW - 2 * Margin);
        double w = Pattern.SizeCm(_p.Width, _o.Count), h = Pattern.SizeCm(_p.Height, _o.Count);
        int colors = ThreadUsage.Calculate(_p, _o.Count, _o.Strands).Count;
        foreach (var s in new[]
        {
            $"{_p.Width} × {_p.Height} Stiche, {colors} Garne (DMC Mouliné)",
            $"Aida {_o.Count:0} ({F(_o.Count / 2.54)} Stiche/cm): gestickt {F(w)} × {F(h)} cm, Stoff mit 5 cm Rand {F(w + 10)} × {F(h + 10)} cm",
            $"Kreuzstich mit {_o.Strands} {(_o.Strands == 1 ? "Faden" : "Fäden")}" + (_p.BackStitches.Count > 0 ? ", Rückstich mit 1 Faden" : ""),
        }) Text(c, s, Margin, y += 17, 11, SKColors.Black, maxWidth: PageW - 2 * Margin);

        float top = y + 16, maxW = PageW - 2 * Margin, maxH = PageH - Margin - FootH - top - 14;
        float scale = Math.Min(maxW / _p.Width, maxH / _p.Height);
        float x0 = Margin + (maxW - scale * _p.Width) / 2;
        var area = SKRect.Create(x0, top, scale * _p.Width, scale * _p.Height);
        using (var img = Preview()) c.DrawImage(img, area);
        _layer.DrawParts(c, PageW, PageH, scale, x0, top);
        _layer.DrawLines(c, PageW, PageH, scale, x0, top, null);

        // Seitenaufteilung
        using var line = new SKPaint { IsStroke = true, StrokeWidth = 0.7f, Color = SKColors.Black };
        c.DrawRect(area, line);
        int first = _pages.Count - (_p.Width + Columns - 1) / Columns * ((_p.Height + Rows - 1) / Rows), page = first;
        using var back = new SKPaint { Color = SKColors.White.WithAlpha(215), IsAntialias = true };
        for (int py = 0; py < _p.Height; py += Rows)
            for (int px = 0; px < _p.Width; px += Columns)
            {
                var r = SKRect.Create(x0 + px * scale, top + py * scale, Math.Min(Columns, _p.Width - px) * scale, Math.Min(Rows, _p.Height - py) * scale);
                c.DrawRect(r, line);
                page++;
                c.DrawCircle(r.MidX, r.MidY, 9, back);
                Text(c, page.ToString(), r.MidX, r.MidY + 3.5f, 10, SKColors.Black, SKTextAlign.Center, true);
            }
        Text(c, "Zahlen im Bild: Seite mit diesem Ausschnitt", Margin, area.Bottom + 12, 8, Dim);
    }

    private SKImage Preview()
    {
        // Grob vergrößert speichern, sonst zeichnen PDF-Programme die Kästchen verwaschen
        int k = Math.Max(1, 1500 / Math.Max(_p.Width, _p.Height));
        using var bmp = new SKBitmap(new SKImageInfo(_p.Width * k, _p.Height * k, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bmp))
        using (var paint = new SKPaint())
        {
            canvas.Clear(SKColors.White);
            Runs(0, 0, _p.Width, _p.Height, (x, y, n, slot) => { paint.Color = ColorOf(slot); canvas.DrawRect(x * k, y * k, n * k, k, paint); });
        }
        return SKImage.FromBitmap(bmp);
    }

    /// <summary>Waagerechte Stücke gleicher Farbe.</summary>
    private void Runs(int x0, int y0, int x1, int y1, Action<int, int, int, int> draw)
    {
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1;)
            {
                byte slot = _p[x, y]; int from = x;
                while (x < x1 && _p[x, y] == slot) x++;
                if (slot != Pattern.Empty) draw(from, y, x - from, slot);
            }
    }

    // ------------------------------------------------------------------ Garnliste

    private void ThreadList(SKCanvas c, ThreadNeed[] rows, IReadOnlyList<ThreadNeed> all, bool last)
    {
        float y = Margin + 16;
        Text(c, "Garnliste" + (_o.ListOnly ? $": {_o.Name}" : ""), Margin, y, 16, SKColors.Black, bold: true, maxWidth: PageW - 2 * Margin);
        y += 24;
        bool parts = all.Any(t => t.Parts > 0), lines = all.Any(t => t.Lines > 0);
        float xColor = Margin, xSymbol = Margin + 52, xName = Margin + 78, right = PageW - Margin;
        float xBuy = right, xMeters = right - 72, xLines = xMeters - 66, xParts = xLines - (lines ? 62 : 0), xCross = xParts - (parts ? 62 : 0);
        void Head(string s, float x, SKTextAlign a = SKTextAlign.Right) => Text(c, s, x, y, 9, Dim, a);
        Head("Symbol", xSymbol - 4, SKTextAlign.Left); Head("DMC", xName + 24, SKTextAlign.Left);
        Head("Kreuzstiche", xCross);
        if (parts) Head("Teilstiche", xParts);
        if (lines) Head("Rückstiche", xLines);
        Head("Faden", xMeters); Head("Stränge à 8 m", xBuy);
        using var rule = new SKPaint { Color = Rule, StrokeWidth = 0.5f, IsStroke = true };
        using var fill = new SKPaint();
        c.DrawLine(Margin, y + 5, right, y + 5, rule);
        foreach (var t in rows)
        {
            y += 19;
            fill.Color = new SKColor(t.Color.Thread.Rgb | 0xFF000000);
            c.DrawRect(xColor, y - 11, 42, 14, fill);
            c.DrawRect(xColor, y - 11, 42, 14, rule);
            Text(c, t.Color.Symbol.ToString(), xSymbol + 12, y, 12, SKColors.Black, SKTextAlign.Center, true);
            Text(c, t.Color.Thread.DisplayId, xName + 24, y, 12, SKColors.Black, bold: true);
            Text(c, N(t.Crosses), xCross, y, 11, SKColors.Black, SKTextAlign.Right);
            if (parts) Text(c, N(t.Parts), xParts, y, 11, SKColors.Black, SKTextAlign.Right);
            if (lines) Text(c, N(t.Lines), xLines, y, 11, SKColors.Black, SKTextAlign.Right);
            Text(c, t.Meters < 0.1 ? "< 0,1 m" : F(t.Meters) + " m", xMeters, y, 11, SKColors.Black, SKTextAlign.Right);
            Text(c, $"{t.SkeinsToBuy}  ({F(Math.Max(t.Skeins, 0.01), "0.00")})", xBuy, y, 11, SKColors.Black, SKTextAlign.Right);
            c.DrawLine(Margin, y + 5, right, y + 5, rule);
        }
        if (!last) return;
        y += 22;
        Text(c, $"Zusammen {all.Count} Garne, {all.Sum(t => t.SkeinsToBuy)} Stränge", Margin, y, 11, SKColors.Black, bold: true);
        Text(c, $"Geschätzt für Aida {_o.Count:0}, {_o.Strands} {(_o.Strands == 1 ? "Faden" : "Fäden")} beim Kreuzstich, 20 % Zuschlag. In Klammern der errechnete Anteil.", Margin, y + 14, 9, Dim);
    }

    // ------------------------------------------------------------------ Muster

    private void Chart(SKCanvas c, int x0, int y0)
    {
        int x1 = Math.Min(_p.Width, x0 + Columns), y1 = Math.Min(_p.Height, y0 + Rows);
        Text(c, _o.Name, Margin, Margin + 10, 11, SKColors.Black, bold: true, maxWidth: 260);
        Text(c, $"Spalten {x0 + 1}–{x1}, Reihen {y0 + 1}–{y1}", PageW - Margin, Margin + 10, 10, SKColors.Black, SKTextAlign.Right);

        float left = Margin + Ruler, top = Margin + HeadH + Ruler, w = (x1 - x0) * _cell, h = (y1 - y0) * _cell;
        float X(int x) => left + (x - x0) * _cell;
        float Y(int y) => top + (y - y0) * _cell;
        using var paint = new SKPaint();
        if (_o.Color) Runs(x0, y0, x1, y1, (x, y, n, slot) => { paint.Color = ColorOf(slot); c.DrawRect(X(x), Y(y), n * _cell, _cell, paint); });

        // Alle Kästchen eines Symbols in einem Zug: hält die Datei klein
        var spots = new Dictionary<int, List<SKPoint>>();
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (_p[x, y] is var slot && slot != Pattern.Empty)
                {
                    if (!spots.TryGetValue(slot, out var l)) spots[slot] = l = new();
                    l.Add(new SKPoint(X(x), Y(y)));
                }
        using var font = new SKFont(_bold, _cell * 0.74f);
        using var ink = new SKPaint { IsAntialias = true };
        foreach (var (slot, points) in spots)
        {
            string s = _p.Colors[slot].Symbol.ToString();
            font.MeasureText(s, out var b, ink);
            ushort glyph = font.GetGlyph(s[0]);
            float dx = _cell / 2 - b.MidX, dy = _cell / 2 - b.MidY;
            using var blob = SKTextBlob.CreatePositioned(new string(s[0], points.Count), font, points.Select(q => new SKPoint(q.X + dx, q.Y + dy)).ToArray());
            ink.Color = _o.Color && ColorOf(slot).ToLuma() < 0.5f ? SKColors.White : SKColors.Black;
            if (blob != null && glyph != 0) c.DrawText(blob, 0, 0, ink);
        }

        int clip = c.Save();
        c.ClipRect(SKRect.Create(left, top, w, h));
        float ox = left - x0 * _cell, oy = top - y0 * _cell;
        _layer.DrawParts(c, PageW, PageH, _cell, ox, oy);
        c.RestoreToCount(clip);

        using var line = new SKPaint { IsStroke = true };
        for (int x = x0; x <= x1; x++) { bool ten = x % 10 == 0; Pen(line, ten); c.DrawLine(X(x), top, X(x), top + h, line); }
        for (int y = y0; y <= y1; y++) { bool ten = y % 10 == 0; Pen(line, ten); c.DrawLine(left, Y(y), left + w, Y(y), line); }
        line.Color = SKColors.Black; line.StrokeWidth = 1.1f;
        c.DrawRect(left, top, w, h, line);
        for (int x = (x0 + 9) / 10 * 10; x <= x1; x += 10) if (x > 0) Text(c, x.ToString(), X(x), top - 4, 8, SKColors.Black, SKTextAlign.Center);
        for (int y = (y0 + 9) / 10 * 10; y <= y1; y += 10) if (y > 0) Text(c, y.ToString(), left - 3, Y(y) + 3, 8, SKColors.Black, SKTextAlign.Right);

        // Mitte des Musters: dort fängt man an
        line.Color = new SKColor(0xD0, 0x20, 0x20); line.StrokeWidth = 1.3f;
        using var dash = SKPathEffect.CreateDash([6, 4], 0);
        line.PathEffect = dash;
        float mx = _p.Width / 2f, my = _p.Height / 2f;
        if (mx >= x0 && mx < x1) c.DrawLine(left + (mx - x0) * _cell, top, left + (mx - x0) * _cell, top + h, line);
        if (my >= y0 && my < y1) c.DrawLine(left, top + (my - y0) * _cell, left + w, top + (my - y0) * _cell, line);

        clip = c.Save();
        // Etwas Luft, damit Linien auf dem Seitenrand nicht halbiert werden
        c.ClipRect(SKRect.Create(left - 2, top - 2, w + 4, h + 4));
        _layer.DrawLines(c, PageW, PageH, _cell, ox, oy, null);
        c.RestoreToCount(clip);
    }

    private static void Pen(SKPaint line, bool ten)
    {
        line.Color = ten ? SKColors.Black : new SKColor(0x90, 0x96, 0x9E);
        line.StrokeWidth = ten ? 0.9f : 0.35f;
    }
}
