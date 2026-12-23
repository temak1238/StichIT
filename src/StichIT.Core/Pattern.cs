namespace StichIT.Core;

/// <summary>Eine Farbe im Muster: Garn und das Symbol im Zählmuster.</summary>
/// <param name="Hidden">Platz ohne Stiche, dessen Garn durch ein anderes ersetzt wurde; steht nicht in der Datei.</param>
public sealed record PatternColor(Thread Thread, char Symbol, bool Hidden = false);

public enum PartKind { HalfUp, HalfDown, QuarterTopLeft, QuarterTopRight, QuarterBottomLeft, QuarterBottomRight }

/// <summary>Teilstich in einem Kästchen (Halb- oder Viertelstich). HalfUp läuft wie „/“, HalfDown wie „\“.</summary>
public sealed record PartStitch(int X, int Y, PartKind Kind, int Color, bool Done = false)
{
    /// <summary>Liegen beide auf demselben Fadenweg? Ein Viertel und der halbe Stich quer dazu ergeben einen Dreiviertelstich.</summary>
    public static bool Overlap(PartKind a, PartKind b) => a == b || Covers(a, b) || Covers(b, a);

    private static bool Covers(PartKind half, PartKind quarter) => half switch
    {
        PartKind.HalfUp => quarter is PartKind.QuarterBottomLeft or PartKind.QuarterTopRight,
        PartKind.HalfDown => quarter is PartKind.QuarterTopLeft or PartKind.QuarterBottomRight,
        _ => false,
    };
}

/// <summary>Rückstich zwischen zwei Punkten in halben Kästchen (2 = eine Kästchenbreite).</summary>
public sealed record BackStitch(int X1, int Y1, int X2, int Y2, int Color);

/// <summary>Woraus ein Muster entstanden ist, um es später mit anderer Größe oder Farbzahl neu umzuwandeln.</summary>
/// <param name="Photo">Bilddatei (JPEG oder WebP), schon verkleinert und gedreht.</param>
/// <param name="Edited">Das Muster wurde danach von Hand bearbeitet; neu umwandeln würde das verwerfen.</param>
public sealed record PatternSource(byte[] Photo, ConvertOptions Options, bool Edited);

/// <summary>Stickmuster: Raster aus Kreuzstichen, dazu Teil- und Rückstiche.</summary>
public sealed class Pattern
{
    public const byte Empty = 255;
    public const int MaxColors = 60;
    public const int MaxSize = 999;

    public int Width { get; }
    public int Height { get; }
    /// <summary>Je Kästchen der Index in <see cref="Colors"/> oder <see cref="Empty"/>, zeilenweise.</summary>
    public byte[] Cells { get; }
    public IReadOnlyList<PatternColor> Colors => ColorList;
    internal List<PatternColor> ColorList { get; }
    /// <summary>Gestickte Kästchen. Geändert wird ein Muster nur über <see cref="PatternEditor"/>.</summary>
    public bool[] Done { get; }
    public PatternSource? Source { get; set; }
    public HashSet<PartStitch> PartStitches { get; } = new();
    public List<BackStitch> BackStitches { get; } = new();

    public Pattern(int width, int height, byte[] cells, IReadOnlyList<PatternColor> colors)
    {
        if (width is < 1 or > MaxSize || height is < 1 or > MaxSize) throw new ArgumentException($"Ein Muster hat 1 bis {MaxSize} Stiche je Seite.");
        if (cells.Length != width * height) throw new ArgumentException("Die Zahl der Kästchen passt nicht zur Größe.");
        if (colors.Count > MaxColors) throw new ArgumentException($"Ein Muster hat höchstens {MaxColors} Farben.");
        if (cells.Any(c => c != Empty && c >= colors.Count)) throw new ArgumentException("Ein Kästchen verweist auf eine unbekannte Farbe.");
        Width = width; Height = height; Cells = cells; ColorList = [.. colors];
        Done = new bool[cells.Length];
    }

    public byte this[int x, int y] => Cells[y * Width + x];

    /// <summary>Zahl der Kreuzstiche je Farbe.</summary>
    public int[] CountStitches()
    {
        var n = new int[Colors.Count];
        foreach (var c in Cells) if (c != Empty) n[c]++;
        return n;
    }

    /// <summary>Unabhängige Kopie, z. B. zum Drucken im Hintergrund.</summary>
    public Pattern Clone()
    {
        var p = new Pattern(Width, Height, (byte[])Cells.Clone(), Colors) { Source = Source };
        Done.CopyTo(p.Done, 0);
        p.PartStitches.UnionWith(PartStitches); p.BackStitches.AddRange(BackStitches);
        return p;
    }

    /// <summary>Kantenlänge in cm auf Aida mit der angegebenen Zahl Stiche je Zoll (14 = 5,5 Stiche/cm).</summary>
    public static double SizeCm(int stitches, double count) => stitches / count * 2.54;
}

/// <summary>Zeichen fürs Zählmuster; leicht verwechselbare (0/O, 1/l/I, 5/S …) fehlen.</summary>
public static class Symbols
{
    public const string All = "XOTAVZHKNUEFLMRWY234679abdefghkmnrtyBCDGJPQ+=#%&@?!<>*$/~^";
    public static char Get(int i) => i < All.Length ? All[i] : (char)('\u00C0' + i - All.Length);
}
