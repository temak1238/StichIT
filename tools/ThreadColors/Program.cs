using System.Globalization;
using SkiaSharp;

// Aufruf: ThreadColors <foto1> <foto2> <foto3> <foto4> <ausgabe.tsv> [<kontrollbild-ordner>]
// Jedes Foto zeigt fünf Garnspalten. Die Eckpunkte sind in einem Bild mit 1200 x 1600 Punkten angegeben.
if (args.Length < 5) { Console.Error.WriteLine("ThreadColors <foto1..4> <ausgabe.tsv> [<kontrollbild-ordner>]"); return 1; }

// Foto, oben (links, rechts, y), unten (links, rechts, y), Garnnummern; "a/b" = b ist die alte Nummer derselben Farbe
var columns = new Column[]
{
    new(0, 150, 274, 190, 153, 277, 1395, "3713 761 760 3712 3328 347 353 352 351 350 349 817 304 3833 3832 3831 777 3801 666 321 498 816 815 814"),
    new(0, 352, 479, 188, 356, 483, 1498, "894 893 892 891 818 957 956 3708 3706 3705 963 3716 962 961 309 819 3326/776 899 335 326 151 3354 3733 3731 3350 150"),
    new(0, 557, 683, 188, 558, 687, 1402, "23 3689 3688 3687 3803 3685 605 604 603 602 601 600 3806 3805 3804 3609 3608 3607 718 917 915 33 34 35"),
    new(0, 765, 889, 185, 772, 900, 1455, "778 3727 316 3726 315 3802 902 3836 3835 3834 154 24 25 26 211 210 209 208 3837 327 153 554 553 552 550"),
    new(0, 971, 1096, 187, 978, 1109, 1397, "3743 3042 3041 3740 27 28 29 3747 341 156 340 155 3746 333 30 31 32 157 794 793 3807 792 158 791"),
    new(1, 152, 277, 167, 131, 262, 1297, "3840 3839 3838 800 809 799 798 797 796 820 162 827 813 826 825 824 996 3843 995 3846 3845 3844"),
    new(1, 353, 480, 160, 346, 481, 1242, "159 160 161 3756 775 3841 3325 3755 334 322 312 803 336 823 939 3753 3752 932 931 930 3750"),
    new(1, 560, 686, 150, 571, 709, 1532, "828 3761 519 518 3760/806 517 3842 311 747 3766 807 3765 3811 598 597 3810 3809 3808 928 927 926 3768 924 3849 3848 3847"),
    new(1, 770, 895, 150, 795, 934, 1530, "964 959 958 3812 3851 943 3850 993 992 3814 991 966 564 563 562 505 3817 3816 163 3815 561 3813/504 503 502 501 500"),
    new(1, 976, 1102, 150, 1020, 1156, 1520, "955 13 954 913 912 911 910 909 3818 369 368 320 367 319 890 164 989 988 987 986 772 3348 3347 3346 3345 895"),
    new(2, 147, 276, 152, 114, 247, 1433, "14 15 16 704 703 702 701 700 699 907 906 905 904 472 471 470 469 937 936 935 934 3364 3363 3362"),
    new(2, 357, 486, 150, 341, 478, 1502, "10 11 12 165 3819 166 581 580 523 3053 3052 3051 524 522 520 734 733 732/731 730 3013 3012 3011 372 371 370"),
    new(2, 572, 703, 145, 566, 706, 1330, "17 18 834 833 832 831 830 829 746 677 422 3828 420 869 613 612 611 610 3047 3046 3045 167"),
    new(2, 789, 920, 148, 790, 932, 1330, "676 729 680 3829 3822 3821 3820 3852 728 783 782/781 780 3823 3855 19 3854 3853 3827 977 976 3826 975"),
    new(2, 1000, 1131, 152, 1024, 1166, 1505, "445 307 973 444 3078 727 726 725 972 745 744 743 742 741 740/971 970 947 946 900 967 3824 3341 3340 608 606"),
    new(3, 107, 239, 140, 84, 217, 1498, "951 3856 722 721 720 3825 922 921 920 919 918 3770 945 402 3776 301 400 300 225 224 152 223 3722 3721 221"),
    new(3, 321, 454, 135, 307, 447, 1332, "948 754 3771 758 3778 356 3830 355 3777 3779 3859 3858 3857 20 21 22 3774 950 3064 407/3773 3772 632"),
    new(3, 541, 676, 128, 533, 676, 1452, "453 452 451 3861 3860 779 09 712 739 738 437 436 435 434 433 801 898 938 3371 543 3864 3863 3862 3031"),
    new(3, 765, 900, 130, 768, 913, 1458, "3865 ECRU 822 644 642 640 3787 3021 844 3033 3782 3032 3790 3781 05 06 07 08 3866 842 841 840 839 838"),
    new(3, 983, 1112, 133, 1002, 1149, 1512, "3072 647 3023 3022 3024 648 646 645 B5200 BLANC 762 415 318 414 01 02 03 04 535 168 169 317 413 3799 310"),
};

var lines = new List<string>();
var raw = new List<(string Id, string Alias, double[] Rgb)>();
for (int photo = 0; photo < 4; photo++)
{
    using var codec = SKBitmap.Decode(args[photo]) ?? throw new InvalidOperationException("Foto nicht lesbar");
    using var bmp = codec.Copy(SKColorType.Rgba8888);
    float s = bmp.Width / 1200f;
    using var canvas = new SKCanvas(bmp);
    var marks = new List<(SKPoint A, SKPoint B)>();
    foreach (var c in columns.Where(c => c.Photo == photo))
    {
        var ids = c.Ids.Split(' ');
        int n = ids.Length;
        double X(double y, double f)
        {
            double t = (y / s - c.TopY) / (c.BottomY - c.TopY);
            double l = c.TopL + (c.BottomL - c.TopL) * t, r = c.TopR + (c.BottomR - c.TopR) * t;
            return (l + (r - l) * f) * s;
        }
        // Zeilenprofil der Spaltenmitte
        int y0 = (int)((c.TopY - 25) * s), y1 = (int)((c.BottomY + 25) * s);
        var prof = new double[y1 - y0, 3];
        for (int y = y0; y < y1; y++)
            for (int i = 0; i < 40; i++)
            {
                var p = bmp.GetPixel((int)X(y, 0.3 + 0.4 * i / 39), y);
                prof[y - y0, 0] += p.Red / 40.0; prof[y - y0, 1] += p.Green / 40.0; prof[y - y0, 2] += p.Blue / 40.0;
            }
        // Raster (Anfang, Ende, perspektivische Dehnung) so legen, dass die Felder innen möglichst einfarbig sind
        double best = double.MaxValue, bt = 0, bb = 0, bk = 0;
        for (double k = -0.24; k <= 0.241; k += 0.02)
            for (int dt = -12; dt <= 12; dt++)
                for (int db = -12; db <= 12; db++)
                {
                    double t = (c.TopY + dt) * s - y0, b = (c.BottomY + db) * s - y0, err = 0;
                    for (int i = 0; i < n && err < best; i++)
                    {
                        double a0 = Edge(t, b, k, (i + 0.12) / n), a1 = Edge(t, b, k, (i + 0.88) / n);
                        for (int ch = 0; ch < 3; ch++)
                        {
                            double m = 0, q = 0; int cnt = 0;
                            for (int y = (int)a0; y <= (int)a1; y += 3) { double v = prof[y, ch]; m += v; q += v * v; cnt++; }
                            err += q / cnt - m / cnt * (m / cnt);
                        }
                    }
                    if (err < best) { best = err; bt = t; bb = b; bk = k; }
                }
        Console.WriteLine($"{ids[0],5}: Fehler/Feld {best / n:0.0}, oben {bt / s + y0 / s - c.TopY:+0;-0;0}, unten {bb / s + y0 / s - c.BottomY:+0;-0;0}, k {bk:0.00}");
        for (int i = 0; i < n; i++)
        {
            double a0 = y0 + Edge(bt, bb, bk, (i + 0.28) / n), a1 = y0 + Edge(bt, bb, bk, (i + 0.78) / n);
            var px = new List<SKColor>(); var paper = new List<SKColor>();
            for (int y = (int)a0; y <= a1; y += 2)
            {
                for (double f = 0.2; f <= 0.8; f += 0.01) px.Add(bmp.GetPixel((int)X(y, f), y));
                double xl = X(y, 0);
                for (double d = 10; d <= 60; d += 1) paper.Add(bmp.GetPixel((int)(xl - d * s), y));
            }
            var thread = Mean(px, 0.30, 0.85); var white = Mean(paper, 0.70, 0.95);
            var parts = ids[i].Split('/');
            raw.Add((parts[0], parts.Length > 1 ? parts[1] : "", new[] { thread[0] / white[0], thread[1] / white[1], thread[2] / white[2] }));
            marks.Add((new((float)X(a0, 0.2), (float)a0), new((float)X(a1, 0.8), (float)a1)));
        }
    }
    if (args.Length > 5)
    {
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, Color = SKColors.Lime, StrokeWidth = 4 };
        foreach (var (a, b) in marks) canvas.DrawRect(new SKRect(a.X, a.Y, b.X, b.Y), pen);
        using var small = bmp.Resize(new SKSizeI(1050, 1400), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var data = small.Encode(SKEncodedImageFormat.Jpeg, 85);
        File.WriteAllBytes(Path.Combine(args[5], $"kontrolle{photo + 1}.jpg"), data.ToArray());
    }
}

// Bezug ist das Kartenpapier direkt neben dem Garn. Die letzte Spalte (mit BLANC) liegt im Schatten und wird
// auf BLANC = neutrales Weiß abgeglichen, die übrigen mit einem festen Faktor.
var blanc = raw.First(r => r.Id == "BLANC").Rgb; var black = raw.First(r => r.Id == "310").Rgb;
int lastColumn = raw.Count - columns[^1].Ids.Split(' ').Length;
for (int i = 0; i < raw.Count; i++)
{
    var v = new double[3];
    for (int ch = 0; ch < 3; ch++)
        v[ch] = Math.Max(0, (raw[i].Rgb[ch] - black[ch] * 0.7) / (i >= lastColumn ? blanc[ch] : 1.06));
    // Lichter weich begrenzen, Farbton bleibt
    double max = v.Max(), limit = max <= 0.85 ? max : 1 - 0.15 * Math.Exp(-(max - 0.85) / 0.15);
    string hex = string.Concat(v.Select(x => ((int)Math.Round(ToSrgb(x * limit / Math.Max(max, 1e-9)))).ToString("X2", CultureInfo.InvariantCulture)));
    lines.Add($"{raw[i].Id}\t{hex}\t{raw[i].Alias}".TrimEnd());
}
if (raw.Select(r => r.Id).Distinct().Count() != raw.Count) throw new InvalidOperationException("Doppelte Garnnummer");
File.WriteAllText(args[4], "# DMC Mouliné (Art. 117), Farbwerte aus Fotos einer Farbkarte gemessen: Nummer, sRGB, frühere Nummer\n" + string.Join('\n', lines) + "\n");
Console.WriteLine($"{lines.Count} Farben");
return 0;

static double Edge(double t, double b, double k, double u) => t + (b - t) * u * (1 + k * (u - 1));
static double ToLinear(double v) { v /= 255; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
static double ToSrgb(double v) => 255 * (v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055);
static double[] Mean(List<SKColor> px, double lo, double hi)
{
    var s = px.OrderBy(p => p.Red * 0.3 + p.Green * 0.59 + p.Blue * 0.11).Skip((int)(px.Count * lo)).Take((int)(px.Count * (hi - lo))).ToList();
    return new[] { s.Average(p => ToLinear(p.Red)), s.Average(p => ToLinear(p.Green)), s.Average(p => ToLinear(p.Blue)) };
}

record Column(int Photo, double TopL, double TopR, double TopY, double BottomL, double BottomR, double BottomY, string Ids);
