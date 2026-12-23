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

    private static StitchProgress Progress() =>
        new(new Pattern(3, 2, [0, 1, Pattern.Empty, 0, 0, 1], [new(Dmc.Find("310")!, 'X'), new(Dmc.Find("666")!, 'O')]));

    [Fact]
    public void Abhaken_zählt_je_Farbe_und_lässt_sich_zurücknehmen()
    {
        var p = Progress();
        int changes = 0;
        p.Changed += () => changes++;
        p.Begin(0, 0); p.Extend(2, 0); p.Extend(9, 0);   // über den Rand hinaus und über ein leeres Kästchen
        Assert.Equal(2, p.End());
        Assert.Equal((2, 5, 1), (p.Done, p.Total, changes));
        Assert.Equal([1, 1], p.DoneByColor);
        p.Begin(0, 1, onlyColor: 1); p.Extend(2, 1); p.End();
        Assert.Equal([1, 2], p.DoneByColor);
        p.Undo(); p.Undo();
        Assert.Equal(0, p.Done);
        p.Redo();
        Assert.Equal(2, p.Done);
        p.Clear();
        Assert.False(p.CanRedo);
        p.Undo();
        Assert.Equal(2, p.Done);
        p.Begin(0, 1); p.Cancel();
        Assert.Equal(2, p.Done);
        Assert.Equal(p.Done, new StitchProgress(p.Pattern).Done);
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
        p.Begin(2, 1); p.End();
        var (text, file) = Write(p.Pattern);
        Assert.Contains("\"version\":2", text);
        file.Position = file.Length;
        file.Write(new byte[50]);   // Reste einer längeren alten Datei stören nicht
        file.Position = 0;
        Assert.Equal(p.Pattern.Done, PatternFile.Load(file).Done);
    }
}
