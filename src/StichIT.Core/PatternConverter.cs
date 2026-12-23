namespace StichIT.Core;

/// <summary>Bild als RGBA-Bytes (nicht vormultipliziert), zeilenweise ohne Füllbytes.</summary>
public sealed record RgbaImage(int Width, int Height, byte[] Pixels);

/// <param name="Width">Breite in Stichen; die Höhe folgt dem Seitenverhältnis.</param>
/// <param name="Colors">Höchstzahl der Garnfarben.</param>
/// <param name="Smooth">Einzelne abweichende Stiche an die Umgebung angleichen.</param>
/// <param name="Adjust">Zuschnitt und Tonwerte; null = Foto wie es ist.</param>
public sealed record ConvertOptions(int Width, int Colors, bool Smooth = true, PhotoAdjust? Adjust = null);

/// <summary>Bild → Stickmuster: verkleinern, passende DMC-Farben wählen, zuordnen, einzelne Stiche glätten.</summary>
public static class PatternConverter
{
    public static int HeightFor(RgbaImage img, int width, PhotoAdjust? adjust = null)
    {
        var (_, _, w, h) = (adjust ?? new()).Crop(img.Width, img.Height);
        return Math.Max(1, (int)Math.Round((double)width * h / w));
    }

    /// <summary>Größte erlaubte Breite, damit auch die Höhe ins Muster passt.</summary>
    public static int MaxWidth(RgbaImage img, PhotoAdjust? adjust = null)
    {
        var (_, _, w, h) = (adjust ?? new()).Crop(img.Width, img.Height);
        return Math.Clamp((int)((double)Pattern.MaxSize * w / h), 1, Pattern.MaxSize);
    }

    public static Pattern Convert(RgbaImage img, ConvertOptions o, CancellationToken ct = default)
    {
        if (o.Adjust != null) img = o.Adjust.Apply(img);
        int w = Math.Clamp(o.Width, 1, MaxWidth(img)), h = Math.Min(Pattern.MaxSize, HeightFor(img, w));
        int k = Math.Clamp(o.Colors, 1, Pattern.MaxColors);
        var (lab, filled) = Shrink(img, w, h, ct);
        var points = new List<Oklab>(lab.Length);
        for (int i = 0; i < lab.Length; i++) if (filled[i]) points.Add(lab[i]);

        var cells = new byte[w * h];
        Array.Fill(cells, Pattern.Empty);
        if (points.Count == 0) return new Pattern(w, h, cells, []);

        var threads = ChooseThreads(points, k, ct);
        var pal = threads.Select(t => t.Lab).ToArray();
        for (int i = 0; i < lab.Length; i++) if (filled[i]) cells[i] = (byte)Nearest(pal, lab[i]);
        if (o.Smooth) cells = RemoveSingles(cells, w, h, lab, pal);
        return Build(w, h, cells, threads);
    }

    /// <summary>Flächenmittel je Stich in linearem Licht; überwiegend durchsichtige Stellen bleiben leer.</summary>
    private static (Oklab[] Lab, bool[] Filled) Shrink(RgbaImage img, int w, int h, CancellationToken ct)
    {
        var lab = new Oklab[w * h]; var filled = new bool[w * h];
        double sx = (double)img.Width / w, sy = (double)img.Height / h;
        for (int y = 0; y < h; y++)
        {
            ct.ThrowIfCancellationRequested();
            double y0 = y * sy, y1 = Math.Min(img.Height, y0 + sy);
            for (int x = 0; x < w; x++)
            {
                double x0 = x * sx, x1 = Math.Min(img.Width, x0 + sx), r = 0, g = 0, b = 0, a = 0, area = 0;
                for (int py = (int)y0; py < y1; py++)
                {
                    double wy = Math.Min(y1, py + 1) - Math.Max(y0, py);
                    for (int px = (int)x0; px < x1; px++)
                    {
                        double weight = wy * (Math.Min(x1, px + 1) - Math.Max(x0, px));
                        int i = (py * img.Width + px) * 4;
                        double alpha = img.Pixels[i + 3] / 255.0 * weight;
                        r += Oklab.ToLinear(img.Pixels[i]) * alpha; g += Oklab.ToLinear(img.Pixels[i + 1]) * alpha; b += Oklab.ToLinear(img.Pixels[i + 2]) * alpha;
                        a += alpha; area += weight;
                    }
                }
                if (a < area * 0.5 || a <= 0) continue;
                filled[y * w + x] = true;
                lab[y * w + x] = Oklab.FromLinear((float)(r / a), (float)(g / a), (float)(b / a));
            }
        }
        return (lab, filled);
    }

    /// <summary>k-Means im OKLab-Raum, bei dem jede Mitte auf ein eigenes DMC-Garn einrastet.</summary>
    private static Thread[] ChooseThreads(List<Oklab> all, int k, CancellationToken ct)
    {
        // Für die Farbwahl reicht eine gleichmäßige Stichprobe
        const int maxSample = 40000;
        double step = Math.Max(1, all.Count / (double)maxSample);
        var pts = Enumerable.Range(0, (int)(all.Count / step)).Select(i => all[(int)(i * step)]).ToArray();

        // Start: häufigste Farbe, dann immer der Punkt mit dem größten Fehler (gedämpft, damit Ausreißer nicht gewinnen)
        var rnd = new Random(1);
        var centers = new List<Oklab> { pts[pts.Length / 2] };
        var dist = pts.Select(p => p.DistanceSquared(centers[0])).ToArray();
        while (centers.Count < k)
        {
            double sum = dist.Sum(d => (double)d);
            if (sum < 1e-7) break;
            double pick = rnd.NextDouble() * sum; int at = 0;
            while (at < pts.Length - 1 && (pick -= dist[at]) > 0) at++;
            centers.Add(pts[at]);
            for (int i = 0; i < pts.Length; i++) dist[i] = Math.Min(dist[i], pts[i].DistanceSquared(centers[^1]));
        }

        var c = centers.ToArray();
        var owner = new int[pts.Length];
        for (int round = 0; round < 12; round++)
        {
            ct.ThrowIfCancellationRequested();
            Parallel.For(0, pts.Length, i => owner[i] = Nearest(c, pts[i]));
            var sum = new (double L, double A, double B, int N)[c.Length];
            for (int i = 0; i < pts.Length; i++)
            {
                ref var s = ref sum[owner[i]];
                s.L += pts[i].L; s.A += pts[i].A; s.B += pts[i].B; s.N++;
            }
            for (int j = 0; j < c.Length; j++)
                if (sum[j].N > 0) c[j] = new((float)(sum[j].L / sum[j].N), (float)(sum[j].A / sum[j].N), (float)(sum[j].B / sum[j].N));
        }

        // Große Farbflächen zuerst einrasten, jedes Garn nur einmal
        var count = new int[c.Length];
        foreach (int j in owner) count[j]++;
        var used = new HashSet<Thread>();
        foreach (int j in Enumerable.Range(0, c.Length).Where(j => count[j] > 0).OrderByDescending(j => count[j]))
            used.Add(Dmc.Threads.MinBy(t => t.Lab.DistanceSquared(c[j]))!);

        // Zusammengefallene Farben: freie Plätze mit dem Garn füllen, das den Restfehler am stärksten senkt
        while (used.Count < centers.Count)
        {
            ct.ThrowIfCancellationRequested();
            var pal = used.Select(t => t.Lab).ToArray();
            var err = new float[pts.Length];
            Parallel.For(0, pts.Length, i => err[i] = pts[i].DistanceSquared(pal[Nearest(pal, pts[i])]));
            var gain = new double[Dmc.Threads.Count];
            Parallel.For(0, gain.Length, t =>
            {
                double g = 0; var l = Dmc.Threads[t].Lab;
                for (int i = 0; i < pts.Length; i += 4) g += Math.Max(0, err[i] - pts[i].DistanceSquared(l));
                gain[t] = g;
            });
            int best = Array.IndexOf(gain, gain.Max());
            if (gain[best] <= 0 || !used.Add(Dmc.Threads[best])) break;
        }
        return used.ToArray();
    }

    private static int Nearest(Oklab[] palette, Oklab p)
    {
        int best = 0; float d = float.MaxValue;
        for (int i = 0; i < palette.Length; i++)
        {
            float e = palette[i].DistanceSquared(p);
            if (e < d) { d = e; best = i; }
        }
        return best;
    }

    /// <summary>Stiche ohne gleichfarbigen Nachbarn bekommen die ähnlichste Nachbarfarbe. Deutliche Kontraste
    /// (z. B. ein Lichtpunkt im Auge) bleiben stehen.</summary>
    private static byte[] RemoveSingles(byte[] cells, int w, int h, Oklab[] lab, Oklab[] pal)
    {
        const float maxExtraError = 0.10f;
        var result = (byte[])cells.Clone();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte own = cells[y * w + x];
                if (own == Pattern.Empty) continue;
                bool alone = true; int best = -1; float bestD = float.MaxValue;
                for (int dy = -1; dy <= 1 && alone; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((dx | dy) == 0 || nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        byte n = cells[ny * w + nx];
                        if (n == own) { alone = false; break; }
                        if (n == Pattern.Empty) continue;
                        float d = pal[n].DistanceSquared(lab[y * w + x]);
                        if (d < bestD) { bestD = d; best = n; }
                    }
                if (alone && best >= 0 && MathF.Sqrt(bestD) - MathF.Sqrt(pal[own].DistanceSquared(lab[y * w + x])) < maxExtraError)
                    result[y * w + x] = (byte)best;
            }
        return result;
    }

    /// <summary>Unbenutzte Farben entfernen, häufigste zuerst, Symbole vergeben.</summary>
    private static Pattern Build(int w, int h, byte[] cells, Thread[] threads)
    {
        var count = new int[threads.Length];
        foreach (byte c in cells) if (c != Pattern.Empty) count[c]++;
        var order = Enumerable.Range(0, threads.Length).Where(i => count[i] > 0).OrderByDescending(i => count[i]).ToArray();
        var map = new byte[256];
        Array.Fill(map, Pattern.Empty);
        for (int i = 0; i < order.Length; i++) map[order[i]] = (byte)i;
        return new Pattern(w, h, Array.ConvertAll(cells, c => map[c]),
            order.Select((t, i) => new PatternColor(threads[t], Symbols.Get(i))).ToArray());
    }
}
