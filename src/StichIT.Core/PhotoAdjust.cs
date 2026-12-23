namespace StichIT.Core;

/// <summary>Ausschnitt und Tonwerte, die vor der Umwandlung aufs Foto wirken. Das Foto selbst bleibt unverändert.</summary>
/// <param name="X">Linker Rand als Anteil der Fotobreite (0 bis 1), die übrigen Maße entsprechend.</param>
/// <param name="Brightness">-100 bis 100.</param>
/// <param name="Contrast">-100 bis 100.</param>
public sealed record PhotoAdjust(double X = 0, double Y = 0, double Width = 1, double Height = 1, int Brightness = 0, int Contrast = 0)
{
    public bool IsNeutral => this is { X: <= 0, Y: <= 0, Width: >= 1, Height: >= 1, Brightness: 0, Contrast: 0 };

    /// <summary>Ausschnitt in Bildpunkten, immer innerhalb des Fotos und mindestens ein Punkt groß.</summary>
    public (int X, int Y, int Width, int Height) Crop(int imageWidth, int imageHeight)
    {
        static (int, int) Part(double from, double size, int max)
        {
            int a = Math.Clamp((int)Math.Round(from * max), 0, max - 1);
            int b = Math.Clamp((int)Math.Round((from + size) * max), a + 1, max);
            return (a, b - a);
        }
        var (x, w) = Part(X, Width, imageWidth);
        var (y, h) = Part(Y, Height, imageHeight);
        return (x, y, w, h);
    }

    /// <summary>Neuer Wert je Helligkeitsstufe, gleich für Rot, Grün und Blau. Vorschau und Umwandlung nutzen dieselbe Tabelle.</summary>
    public byte[] ToneTable()
    {
        double c = Math.Clamp(Contrast, -100, 100) / 100.0, b = Math.Clamp(Brightness, -100, 100) / 100.0;
        double factor = c < 0 ? 1 + c * 0.9 : 1 + c * 2;
        // Helligkeit als Gammakurve: Schwarz und Weiß bleiben, Lichter laufen nicht zu
        double gamma = Math.Pow(2, -b * 1.5);
        return Enumerable.Range(0, 256).Select(i =>
            (byte)Math.Round(Math.Clamp((Math.Pow(i / 255.0, gamma) - 0.5) * factor + 0.5, 0, 1) * 255)).ToArray();
    }

    public RgbaImage Apply(RgbaImage img)
    {
        if (IsNeutral) return img;
        var (x, y, w, h) = Crop(img.Width, img.Height);
        var tone = ToneTable();
        var px = new byte[w * h * 4];
        Parallel.For(0, h, row =>
        {
            var from = img.Pixels.AsSpan(((y + row) * img.Width + x) * 4, w * 4);
            var to = px.AsSpan(row * w * 4, w * 4);
            for (int i = 0; i < from.Length; i += 4)
            {
                to[i] = tone[from[i]]; to[i + 1] = tone[from[i + 1]]; to[i + 2] = tone[from[i + 2]]; to[i + 3] = from[i + 3];
            }
        });
        return new RgbaImage(w, h, px);
    }
}
