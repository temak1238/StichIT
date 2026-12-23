namespace StichIT.Core;

/// <summary>Geschätzter Bedarf eines Garns.</summary>
/// <param name="Meters">Fadenlänge in der Nadel, mit Zuschlag für Anfang, Ende und Verschnitt.</param>
/// <param name="Skeins">Benötigter Anteil an Strängen (8 m, 6-fädig teilbar).</param>
public sealed record ThreadNeed(PatternColor Color, int Crosses, int Parts, int Lines, double Meters, double Skeins)
{
    /// <summary>Ganze Stränge zum Einkaufen.</summary>
    public int SkeinsToBuy => Math.Max(1, (int)Math.Ceiling(Skeins));
}

/// <summary>Garnverbrauch aus Stichzahl, Stoff und Fadenzahl. Rückstiche rechnen mit einem Faden.</summary>
public static class ThreadUsage
{
    private const double SkeinMeters = 8, SkeinStrands = 6, Extra = 1.2;
    // Fadenweg eines Kreuzstichs in Kästchenbreiten: vorn zwei Diagonalen, hinten zwei gerade Stücke
    private static readonly double CrossLength = 2 * Math.Sqrt(2) + 2;

    /// <param name="count">Stiche je Zoll.</param>
    /// <param name="strands">Fäden in der Nadel beim Kreuzstich.</param>
    /// <returns>Alle benutzten Garne, meistgebrauchte zuerst.</returns>
    public static IReadOnlyList<ThreadNeed> Calculate(Pattern p, double count, int strands)
    {
        double cell = 0.0254 / count;
        int n = p.Colors.Count;
        var crosses = new int[n]; var parts = new int[n]; var lines = new int[n];
        var stitched = new double[n]; var outlined = new double[n];   // in Kästchenbreiten
        foreach (byte c in p.Cells) if (c != Pattern.Empty) { crosses[c]++; stitched[c] += CrossLength; }
        foreach (var s in p.PartStitches)
        {
            parts[s.Color]++;
            stitched[s.Color] += CrossLength * (s.Kind is PartKind.HalfUp or PartKind.HalfDown ? 0.5 : 0.3);
        }
        foreach (var l in p.BackStitches)
        {
            lines[l.Color]++;
            // vorn einfach, hinten doppelt
            outlined[l.Color] += 3 * Math.Sqrt(Math.Pow(l.X2 - l.X1, 2) + Math.Pow(l.Y2 - l.Y1, 2)) / 2;
        }
        return Enumerable.Range(0, n).Where(i => crosses[i] + parts[i] + lines[i] > 0).Select(i =>
        {
            double a = stitched[i] * cell * Extra, b = outlined[i] * cell * Extra;
            return new ThreadNeed(p.Colors[i], crosses[i], parts[i], lines[i], a + b, (a * strands + b) / (SkeinMeters * SkeinStrands));
        }).OrderByDescending(t => t.Skeins).ToArray();
    }
}
