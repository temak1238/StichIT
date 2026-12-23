using System.IO.Compression;
using System.Text;
using StichIT.Core;

namespace StichIT.Tests;

public class CoreTests
{
    private static RgbaImage Image(int w, int h, Func<int, int, uint> argb)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint c = argb(x, y); int i = (y * w + x) * 4;
                px[i] = (byte)(c >> 16); px[i + 1] = (byte)(c >> 8); px[i + 2] = (byte)c; px[i + 3] = (byte)(c >> 24);
            }
        return new RgbaImage(w, h, px);
    }

    private static uint Dmc_(string id) => Dmc.Find(id)!.Rgb | 0xFF000000;

    [Fact]
    public void Garnkarte_ist_vollständig_und_eindeutig()
    {
        Assert.Equal(482, Dmc.Threads.Count);
        Assert.Equal(482, Dmc.Threads.Select(t => t.Id).Distinct().Count());
        Assert.Equal("740", Dmc.Find("971")!.Id);
        Assert.Equal("ECRU", Dmc.Find("ecru")!.Id);
        Assert.Null(Dmc.Find("99999"));
    }

    [Theory]
    [InlineData("BLANC", 0.9, 1.01)]
    [InlineData("310", 0.0, 0.25)]
    public void Weiß_und_Schwarz_sind_neutral(string id, double min, double max)
    {
        var lab = Dmc.Find(id)!.Lab;
        Assert.InRange(lab.L, min, max);
        Assert.InRange(Math.Abs(lab.A) + Math.Abs(lab.B), 0, 0.02);
    }

    [Fact]
    public void Farben_liegen_im_richtigen_Bereich()
    {
        Assert.True(Dmc.Find("666")!.Lab.A > 0.15);    // Rot
        Assert.True(Dmc.Find("700")!.Lab.A < -0.08);   // Grün
        Assert.True(Dmc.Find("796")!.Lab.B < -0.08);   // Blau
        Assert.True(Dmc.Find("444")!.Lab.B > 0.12);    // Gelb
    }

    [Fact]
    public void Garnfarben_werden_genau_getroffen()
    {
        string[] ids = ["666", "310", "444", "BLANC"];
        var p = PatternConverter.Convert(Image(80, 40, (x, _) => Dmc_(ids[x / 20])), new ConvertOptions(40, 10));
        Assert.Equal((40, 20), (p.Width, p.Height));
        Assert.Equal(ids.Order(), p.Colors.Select(c => c.Thread.Id).Order());
        Assert.All(p.CountStitches(), n => Assert.Equal(200, n));
        Assert.Equal("666", p.Colors[p[0, 0]].Thread.Id);
        Assert.Equal("BLANC", p.Colors[p[39, 19]].Thread.Id);
    }

    [Fact]
    public void Farbzahl_wird_eingehalten_und_genutzt()
    {
        var img = Image(200, 200, (x, y) => 0xFF000000 | (uint)(x * 255 / 199) << 16 | (uint)(y * 255 / 199) << 8 | (uint)((x + y) * 255 / 398));
        foreach (int k in new[] { 2, 12, 60 })
        {
            var p = PatternConverter.Convert(img, new ConvertOptions(100, k, false));
            Assert.InRange(p.Colors.Count, k * 9 / 10, k);
            Assert.Equal(p.Colors.Count, p.Colors.Select(c => c.Thread.Id).Distinct().Count());
            Assert.Equal(p.Colors.Count, p.Colors.Select(c => c.Symbol).Distinct().Count());
            Assert.Equal(10000, p.CountStitches().Sum());
        }
    }

    [Fact]
    public void Glätten_entfernt_ähnliche_Einzelstiche_und_behält_Lichtpunkte()
    {
        var img = Image(20, 20, (x, y) => (x, y) switch { (5, 5) => Dmc_("3801"), (15, 15) => Dmc_("BLANC"), _ => Dmc_("666") });
        var smooth = PatternConverter.Convert(img, new ConvertOptions(20, 3));
        Assert.Equal("666", smooth.Colors[smooth[5, 5]].Thread.Id);
        Assert.Equal("BLANC", smooth.Colors[smooth[15, 15]].Thread.Id);
    }

    [Fact]
    public void Durchsichtig_bleibt_leer()
    {
        var p = PatternConverter.Convert(Image(20, 10, (x, _) => x < 10 ? 0u : 0xFF000000), new ConvertOptions(20, 5));
        Assert.Equal(Pattern.Empty, p[0, 0]);
        Assert.Equal(100, p.CountStitches().Sum());
        Assert.Empty(PatternConverter.Convert(Image(5, 5, (_, _) => 0u), new ConvertOptions(20, 5)).Colors);
    }

    [Fact]
    public void Hochkant_Bild_überschreitet_die_Höchstgröße_nicht()
    {
        var p = PatternConverter.Convert(Image(10, 100, (_, _) => 0xFF808080), new ConvertOptions(400, 2));
        Assert.InRange(p.Height, 900, Pattern.MaxSize);
    }

    [Fact]
    public void Symbole_reichen_und_sind_eindeutig()
    {
        var s = Enumerable.Range(0, Pattern.MaxColors).Select(Symbols.Get).ToArray();
        Assert.Equal(s.Length, s.Distinct().Count());
    }

    [Fact]
    public void Datei_enthält_alles_auch_Teil_und_Rückstiche()
    {
        var p = new Pattern(2, 2, [0, 1, Pattern.Empty, 0], [new(Dmc.Find("310")!, 'X'), new(Dmc.Find("09")!, '<')]);
        p.PartStitches.Add(new(0, 1, PartKind.QuarterTopLeft, 1));
        p.BackStitches.Add(new(0, 0, 4, 3, 0));
        using var mem = new MemoryStream();
        PatternFile.Save(p, mem);
        mem.Position = 0;
        var q = PatternFile.Load(mem);
        Assert.Equal(p.Cells, q.Cells);
        Assert.Equal(p.Colors, q.Colors);
        Assert.Equal(p.PartStitches, q.PartStitches);
        Assert.Equal(p.BackStitches, q.BackStitches);
    }

    [Theory]
    [InlineData("kein json")]
    [InlineData("{}")]
    [InlineData("""{"version":9,"width":1,"height":1,"colors":[],"cells":""}""")]
    [InlineData("""{"version":1,"width":5,"height":1,"colors":[],"cells":"AA=="}""")]
    [InlineData("""{"version":1,"width":1,"height":1,"colors":[{"dmc":"310","symbol":"X"}],"cells":"AA==","backs":[{"x1":0,"y1":0,"x2":9,"y2":0,"color":0}]}""")]
    public void Kaputte_Dateien_werden_abgelehnt(string json)
    {
        using var mem = new MemoryStream();
        using (var gz = new GZipStream(mem, CompressionLevel.Fastest, true)) gz.Write(Encoding.UTF8.GetBytes(json));
        mem.Position = 0;
        Assert.Throws<InvalidDataException>(() => PatternFile.Load(mem));
    }

    private static PatternEditor Progress() =>
        new(new Pattern(3, 2, [0, 1, Pattern.Empty, 0, 0, 1], [new(Dmc.Find("310")!, 'X'), new(Dmc.Find("666")!, 'O')]));

    [Fact]
    public void Abhaken_zählt_je_Farbe_und_lässt_sich_zurücknehmen()
    {
        var p = Progress();
        int changes = 0;
        p.Changed += () => changes++;
        p.Begin(StrokeKind.Mark, 0, 0); p.Extend(2, 0); p.Extend(9, 0);   // über den Rand hinaus und über ein leeres Kästchen
        Assert.Equal(2, p.End());
        Assert.Equal((2, 5, 1), (p.Done, p.Total, changes));
        Assert.Equal([1, 1], p.DoneByColor.Take(2));
        p.Begin(StrokeKind.Mark, 0, 1, 1); p.Extend(2, 1); p.End();
        Assert.Equal([1, 2], p.DoneByColor.Take(2));
        p.Undo(); p.Undo();
        Assert.Equal(0, p.Done);
        p.Redo();
        Assert.Equal(2, p.Done);
        p.ClearDone();
        Assert.False(p.CanRedo);
        p.Undo();
        Assert.Equal(2, p.Done);
        p.Begin(StrokeKind.Mark, 0, 1); p.Cancel();
        Assert.Equal(2, p.Done);
        Assert.Equal(p.Done, new PatternEditor(p.Pattern).Done);
    }

    [Fact]
    public void Fortschritt_steht_in_der_Datei_und_ohne_bleibt_sie_für_ältere_Versionen_lesbar()
    {
        var p = Progress();
        static (string Json, MemoryStream File) Write(Pattern x)
        {
            var mem = new MemoryStream();
            PatternFile.Save(x, mem);
            mem.Position = 0;
            using var gz = new StreamReader(new GZipStream(mem, CompressionMode.Decompress, true));
            var json = gz.ReadToEnd();
            mem.Position = 0;
            return (json, mem);
        }
        Assert.Contains("\"version\":1", Write(p.Pattern).Json);
        p.Begin(StrokeKind.Mark, 2, 1); p.End();
        var (text, file) = Write(p.Pattern);
        Assert.Contains("\"version\":2", text);
        file.Position = file.Length;
        file.Write(new byte[50]);   // Reste einer längeren alten Datei stören nicht
        file.Position = 0;
        Assert.Equal(p.Pattern.Done, PatternFile.Load(file).Done);
    }

    private static string Cells(PatternEditor e) => string.Concat(e.Pattern.Cells.Select(c => c == Pattern.Empty ? "." : c.ToString()));

    private static PatternEditor Editor(string cells, int w) => new(new Pattern(w, cells.Length / w,
        cells.Select(c => c == '.' ? Pattern.Empty : (byte)(c - '0')).ToArray(), [new(Dmc.Find("310")!, 'X'), new(Dmc.Find("666")!, 'O')]));

    [Fact]
    public void Malen_und_Radieren_entfernen_Haken_nur_bei_geänderten_Stichen()
    {
        var e = Editor("0101..", 6);
        e.Begin(StrokeKind.Mark, 0, 0); e.Extend(5, 0); e.End();
        Assert.Equal(4, e.Done);
        e.Begin(StrokeKind.Paint, 0, 0, 0); e.Extend(4, 0); e.End();
        Assert.Equal("00000.", Cells(e));
        Assert.Equal((2, 5), (e.Done, e.Total));
        e.Begin(StrokeKind.Erase, 0, 0); e.End();
        Assert.Equal((".0000.", 1, 4), (Cells(e), e.Done, e.Total));
        e.Undo(); e.Undo();
        Assert.Equal(("0101..", 4, 4), (Cells(e), e.Done, e.Total));
        Assert.Equal([2, 2], e.TotalByColor.Take(2));
        e.Begin(StrokeKind.Paint, 0, 0, 1); e.Extend(3, 0); e.Cancel();
        Assert.Equal(("0101..", 4), (Cells(e), e.Done));
        Assert.Throws<ArgumentOutOfRangeException>(() => e.Begin(StrokeKind.Paint, 0, 0, 7));
    }

    [Fact]
    public void Füllen_bleibt_in_der_Fläche()
    {
        var e = Editor("0010" + "0110" + "1000" + "..00", 4);
        Assert.Equal(3, e.Fill(0, 0, 1));   // die schräg anliegende Fläche rechts bleibt
        Assert.Equal("1110" + "1110" + "1000" + "..00", Cells(e));
        Assert.Equal(0, e.Fill(0, 0, 1));
        Assert.Equal(2, e.Fill(0, 3, 0));   // leere Fläche
        e.Undo(); e.Undo();
        Assert.Equal("0010" + "0110" + "1000" + "..00", Cells(e));
    }

    [Fact]
    public void Garn_ersetzen_tauscht_oder_legt_zusammen()
    {
        var e = Editor("0101", 4);
        e.Begin(StrokeKind.Mark, 0, 0); e.Extend(1, 0); e.End();
        Assert.Equal(1, e.ReplaceThread(1, Dmc.Find("700")!));
        Assert.Equal(("0101", "700", 'O', 2), (Cells(e), e.Pattern.Colors[1].Thread.Id, e.Pattern.Colors[1].Symbol, e.Done));
        Assert.Equal(0, e.ReplaceThread(1, Dmc.Find("310")!));
        Assert.Equal(("0000", 2, true), (Cells(e), e.Done, e.Pattern.Colors[1].Hidden));

        // Verborgene Plätze stehen nicht in der Datei
        using var mem = new MemoryStream();
        PatternFile.Save(e.Pattern, mem); mem.Position = 0;
        Assert.Equal("310", Assert.Single(PatternFile.Load(mem).Colors).Thread.Id);

        // … werden wiederverwendet und lassen sich trotzdem zurücknehmen
        Assert.Equal(1, e.AddThread(Dmc.Find("BLANC")!));
        Assert.Equal(2, e.AddThread(Dmc.Find("444")!));
        Assert.Equal(1, e.AddThread(Dmc.Find("BLANC")!));
        for (int i = 0; i < 4; i++) e.Undo();
        Assert.Equal(("0101", "666", 2), (Cells(e), e.Pattern.Colors[1].Thread.Id, e.Pattern.Colors.Count));
        while (e.CanRedo) e.Redo();
        Assert.Equal(("0000", 3), (Cells(e), e.Pattern.Colors.Count));
    }

    [Fact]
    public void Verborgener_Platz_vor_benutzten_verschiebt_beim_Speichern_nichts()
    {
        var e = Editor("0101", 4);
        int c = e.AddThread(Dmc.Find("444")!);
        e.Begin(StrokeKind.Paint, 3, 0, c); e.End();
        e.ReplaceThread(0, Dmc.Find("666")!);
        using var mem = new MemoryStream();
        PatternFile.Save(e.Pattern, mem); mem.Position = 0;
        var q = PatternFile.Load(mem);
        Assert.Equal(["666", "666", "666", "444"], q.Cells.Select(x => q.Colors[x].Thread.Id));
    }

    [Fact]
    public void Mehr_als_60_Garne_gehen_nicht()
    {
        var e = Editor("01", 2);
        var symbols = new HashSet<char>();
        foreach (var t in Dmc.Threads.Where(t => t.Id is not ("310" or "666")).Take(58)) Assert.True(e.AddThread(t) >= 0);
        Assert.All(e.Pattern.Colors, x => Assert.True(symbols.Add(x.Symbol)));
        Assert.Equal(-1, e.AddThread(Dmc.Threads[200]));
    }

    [Fact]
    public void Zufällige_Änderungen_lassen_sich_vollständig_zurücknehmen()
    {
        var rnd = new Random(5);
        var e = Editor(string.Concat(Enumerable.Range(0, 400).Select(_ => "01."[rnd.Next(3)])), 20);
        string before = Cells(e);
        int Slot() { int s; do s = rnd.Next(e.Pattern.Colors.Count); while (e.Pattern.Colors[s].Hidden); return s; }
        for (int i = 0; i < 300; i++)
            switch (rnd.Next(9))
            {
                case 0: e.AddThread(Dmc.Threads[rnd.Next(12)]); break;
                case 1: e.ReplaceThread(Slot(), Dmc.Threads[rnd.Next(12)]); break;
                case 2: e.Fill(rnd.Next(20), rnd.Next(20), Slot()); break;
                case 3: e.AddLine(new BackStitch(rnd.Next(41), rnd.Next(41), rnd.Next(41), rnd.Next(41), Slot())); break;
                case 4 when rnd.Next(4) == 0: e.Begin(StrokeKind.EraseLines, 0, 0); e.EraseLines(rnd.Next(20), rnd.Next(20), 1); e.End(); break;
                default:
                    e.Begin((StrokeKind)rnd.Next(3), rnd.Next(20), rnd.Next(20), Slot(), null, (StitchShape)rnd.Next(4)); e.Extend(rnd.Next(40), rnd.Next(40));
                    if (rnd.Next(5) == 0) e.Cancel(); else e.End();
                    break;
            }
        var fresh = new PatternEditor(e.Pattern);
        Assert.Equal((fresh.Done, fresh.Total), (e.Done, e.Total));
        Assert.Equal(fresh.TotalByColor, e.TotalByColor);
        Assert.Equal(fresh.DoneByColor, e.DoneByColor);
        Assert.Equal(fresh.LinesByColor, e.LinesByColor);
        Assert.NotEmpty(e.Pattern.PartStitches);
        Assert.All(e.Pattern.PartStitches, s => Assert.Equal(Pattern.Empty, e.Pattern[s.X, s.Y]));
        var (parts, lines) = (e.Pattern.PartStitches.ToHashSet(), e.Pattern.BackStitches.ToHashSet());
        string after = Cells(e);
        while (e.CanUndo) e.Undo();
        Assert.Equal((before, 0, 2), (Cells(e), e.Done, e.Pattern.Colors.Count));
        Assert.Empty(e.Pattern.PartStitches); Assert.Empty(e.Pattern.BackStitches);
        while (e.CanRedo) e.Redo();
        Assert.Equal(after, Cells(e));
        Assert.True(parts.SetEquals(e.Pattern.PartStitches)); Assert.True(lines.SetEquals(e.Pattern.BackStitches));
    }

    [Fact]
    public void Foto_und_Einstellungen_stehen_in_der_Datei()
    {
        var p = Editor("01", 2).Pattern;
        p.Source = new PatternSource([1, 2, 3], new ConvertOptions(120, 33, false), true);
        using var mem = new MemoryStream();
        PatternFile.Save(p, mem); mem.Position = 0;
        var s = PatternFile.Load(mem).Source!;
        Assert.Equal([1, 2, 3], s.Photo);
        Assert.Equal((new ConvertOptions(120, 33, false), true), (s.Options, s.Edited));
    }

    private static string Parts(PatternEditor e, int x, int y) => string.Join(" ", e.PartsAt(x, y).Select(s => $"{s.Kind}{s.Color}{(s.Done ? "*" : "")}").Order());

    [Fact]
    public void Teilstiche_weichen_nur_auf_demselben_Fadenweg()
    {
        var e = Editor("00", 2);
        void Paint(StitchShape shape, int x, int y, int color) { e.Begin(StrokeKind.Paint, x, y, color, null, shape); e.End(); }
        Paint(StitchShape.HalfUp, 0, 0, 1);
        Assert.Equal((".0", "HalfUp1", 2), (Cells(e), Parts(e, 0, 0), e.Total));
        Paint(StitchShape.Quarter, 0, 0, 0);   // oben links: ergibt mit „/“ einen Dreiviertelstich
        Assert.Equal("HalfUp1 QuarterTopLeft0", Parts(e, 0, 0));
        Paint(StitchShape.Quarter, 1, 0, 0);   // oben rechts liegt auf „/“
        Assert.Equal("QuarterTopLeft0 QuarterTopRight0", Parts(e, 0, 0));
        Paint(StitchShape.HalfDown, 0, 0, 1);
        Assert.Equal("HalfDown1 QuarterTopRight0", Parts(e, 0, 0));
        Paint(StitchShape.Full, 0, 0, 1);
        Assert.Equal(("10", "", 2), (Cells(e), Parts(e, 0, 0), e.Total));
        for (int i = 0; i < 5; i++) e.Undo();
        Assert.Equal(("00", 0), (Cells(e), e.Pattern.PartStitches.Count));
    }

    [Fact]
    public void Teilstiche_abhaken_radieren_und_Garn_ersetzen()
    {
        var e = Editor("0.", 2);
        e.Begin(StrokeKind.Paint, 1, 0, 1, null, StitchShape.HalfUp); e.End();
        e.Begin(StrokeKind.Paint, 2, 0, 0, null, StitchShape.Quarter); e.End();
        e.Begin(StrokeKind.Mark, 0, 0, 1); e.Extend(1, 0); e.End();
        Assert.Equal(("HalfUp1* QuarterTopLeft0", 1, 3), (Parts(e, 1, 0), e.Done, e.Total));
        e.Begin(StrokeKind.Mark, 0, 0); e.Extend(1, 0); e.End();
        Assert.Equal((3, 3), (e.Done, e.Total));
        e.AddLine(new BackStitch(0, 0, 2, 2, 1));
        Assert.Equal(0, e.ReplaceThread(1, Dmc.Find("310")!));
        Assert.Equal(("HalfUp0* QuarterTopLeft0*", 3), (Parts(e, 1, 0), e.Done));
        Assert.Equal(0, Assert.Single(e.Pattern.BackStitches).Color);
        e.ClearDone();
        Assert.Equal(0, e.Done);
        e.Begin(StrokeKind.Erase, 1, 0); e.End();
        Assert.Equal(("", 1, 1), (Parts(e, 1, 0), e.Total, e.Pattern.BackStitches.Count));
    }

    [Fact]
    public void Rückstiche_doppeln_sich_nicht_und_lassen_sich_gezielt_radieren()
    {
        var e = Editor("0000", 2);
        Assert.True(e.AddLine(new BackStitch(0, 0, 4, 0, 0)));
        Assert.False(e.AddLine(new BackStitch(4, 0, 0, 0, 0)));   // derselbe Weg andersherum
        Assert.True(e.AddLine(new BackStitch(4, 0, 0, 0, 1)));    // andere Farbe ersetzt
        Assert.Equal(1, Assert.Single(e.Pattern.BackStitches).Color);
        Assert.False(e.AddLine(new BackStitch(1, 1, 1, 1, 0)));
        Assert.False(e.AddLine(new BackStitch(0, 0, 5, 0, 0)));
        Assert.True(e.AddLine(new BackStitch(0, 4, 4, 4, 0)));
        e.Begin(StrokeKind.EraseLines, 0, 0); e.EraseLines(1, 0.1, 0.25); Assert.Equal(1, e.End());
        Assert.Equal(4, Assert.Single(e.Pattern.BackStitches).Y1);
        Assert.Equal((4, 4), (e.Total, e.TotalByColor[0]));
        e.Undo();
        Assert.Equal(2, e.Pattern.BackStitches.Count);
    }

    [Theory]
    [InlineData("blume.stichit", "blume")]
    [InlineData("blume.stichit.stichit", "blume")]
    [InlineData("blume.STICHIT.stichit.stichit", "blume")]
    [InlineData("oma.2026.stichit", "oma.2026")]
    [InlineData("foto.jpg", "foto")]
    [InlineData(".stichit", "Muster")]
    public void Name_ohne_auch_doppelte_Endung(string file, string name) => Assert.Equal(name, PatternFile.BaseName(file));

    [Theory]
    [InlineData("Blume", "Blume 2")]
    [InlineData("Blume 2", "Blume 3")]
    [InlineData("Weihnachten 2026", "Weihnachten 2026 2")]
    [InlineData("7", "7 2")]
    public void Name_für_eine_weitere_Fassung(string name, string next) => Assert.Equal(next, PatternFile.NextName(name));

    [Fact]
    public void Garnverbrauch_ist_plausibel()
    {
        // Faustregel: ein Strang reicht auf Aida 14 mit 2 Fäden für rund 1.700 bis 2.300 Kreuzstiche
        var p = new Pattern(100, 20, new byte[2000], [new(Dmc.Find("310")!, 'X'), new(Dmc.Find("666")!, 'O')]);
        var need = Assert.Single(ThreadUsage.Calculate(p, 14, 2));
        Assert.InRange(need.Skeins, 0.85, 1.15);
        Assert.Equal((2000, 0, 0), (need.Crosses, need.Parts, need.Lines));
        Assert.Equal(2, ThreadUsage.Calculate(p, 14, 4)[0].Skeins / need.Skeins, 3);
        Assert.Equal(0.5, ThreadUsage.Calculate(p, 28, 2)[0].Skeins / need.Skeins, 3);

        p.BackStitches.Add(new BackStitch(0, 0, 20, 0, 1));
        p.PartStitches.Add(new PartStitch(0, 0, PartKind.HalfUp, 1));
        var red = ThreadUsage.Calculate(p, 14, 2)[1];
        Assert.Equal(("666", 0, 1, 1, 1), (red.Color.Thread.Id, red.Crosses, red.Parts, red.Lines, red.SkeinsToBuy));
        Assert.InRange(red.Meters, 0.06, 0.09);   // 10 Kästchen Rückstich und ein halber Kreuzstich
    }

    [Fact]
    public void Zuschnitt_nimmt_genau_den_Ausschnitt()
    {
        var img = Image(100, 50, (x, y) => x < 50 ? Dmc_("666") : y < 25 ? Dmc_("310") : Dmc_("BLANC"));
        var a = new PhotoAdjust(0.5, 0, 0.5, 0.5);
        Assert.Equal((50, 0, 50, 25), a.Crop(100, 50));
        var p = PatternConverter.Convert(img, new ConvertOptions(40, 5, true, a));
        Assert.Equal((40, 20), (p.Width, p.Height));
        Assert.Equal("310", Assert.Single(p.Colors).Thread.Id);
        Assert.Equal((20, 499), (PatternConverter.HeightFor(img, 40, a), PatternConverter.MaxWidth(img, new PhotoAdjust(0, 0, 0.25, 1))));
        // Unsinnige Werte aus einer Datei führen nie aus dem Bild heraus
        foreach (var bad in new PhotoAdjust[] { new(-3, 5, 9, 0), new(1, 1, 1, 1), new(0.999, 0, 0, -2) })
        {
            var (x, y, w, h) = bad.Crop(100, 50);
            Assert.True(x >= 0 && y >= 0 && w >= 1 && h >= 1 && x + w <= 100 && y + h <= 50);
        }
    }

    [Fact]
    public void Tonwerte_sind_neutral_bei_null_und_steigen_sonst_gleichmäßig()
    {
        Assert.Equal(Enumerable.Range(0, 256).Select(i => (byte)i), new PhotoAdjust().ToneTable());
        foreach (int b in new[] { -100, -40, 0, 40, 100 })
            foreach (int c in new[] { -100, -40, 0, 40, 100 })
            {
                var t = new PhotoAdjust(Brightness: b, Contrast: c).ToneTable();
                for (int i = 1; i < 256; i++) Assert.True(t[i] >= t[i - 1]);
            }
        Assert.True(new PhotoAdjust(Brightness: 40).ToneTable()[128] > 150);
        Assert.True(new PhotoAdjust(Brightness: -40).ToneTable()[128] < 100);
        var strong = new PhotoAdjust(Contrast: 50).ToneTable();
        Assert.True(strong[64] < 40 && strong[192] > 215);
    }

    [Fact]
    public void Zuschnitt_steht_in_der_Datei()
    {
        var p = Editor("01", 2).Pattern;
        var o = new ConvertOptions(120, 33, true, new PhotoAdjust(0.1, 0.2, 0.5, 0.6, 15, -20));
        p.Source = new PatternSource([1], o, false);
        using var mem = new MemoryStream();
        PatternFile.Save(p, mem); mem.Position = 0;
        Assert.Equal(o, PatternFile.Load(mem).Source!.Options);
    }
}
