namespace StichIT.Core;

/// <summary>Farbe im OKLab-Raum: Abstände entsprechen ungefähr dem Farbempfinden.</summary>
public readonly record struct Oklab(float L, float A, float B)
{
    private static readonly float[] Linear = Enumerable.Range(0, 256)
        .Select(i => i / 255.0).Select(v => (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))).ToArray();

    public static float ToLinear(byte v) => Linear[v];

    public static Oklab FromRgb(uint rgb) =>
        FromLinear(Linear[rgb >> 16 & 255], Linear[rgb >> 8 & 255], Linear[rgb & 255]);

    public static Oklab FromLinear(float r, float g, float b)
    {
        float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
        float m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
        float s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
        return new(0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                   1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                   0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    public float DistanceSquared(Oklab o)
    {
        float l = L - o.L, a = A - o.A, b = B - o.B;
        return l * l + a * a + b * b;
    }
}
