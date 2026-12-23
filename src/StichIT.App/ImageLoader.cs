using SkiaSharp;
using StichIT.Core;

namespace StichIT.App;

/// <summary>Foto laden: gedreht nach EXIF, lange Seite höchstens 3000 Punkte.</summary>
public static class ImageLoader
{
    private const int MaxSide = 3000;

    public static (RgbaImage Pixels, SKImage Image) Load(Stream stream)
    {
        using var data = SKData.Create(stream);
        using var codec = SKCodec.Create(data) ?? throw new InvalidDataException("Das Bild lässt sich nicht lesen.");
        var size = codec.Info.Size;
        float scale = Math.Min(1f, MaxSide / (float)Math.Max(size.Width, size.Height));
        var srgb = SKColorSpace.CreateSrgb();
        // Beim Entpacken verkleinern, soweit das Format es kann (JPEG); spart auf dem Tablet Speicher
        var dim = codec.GetScaledDimensions(scale);
        using var raw = new SKBitmap(new SKImageInfo(dim.Width, dim.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb));
        var result = codec.GetPixels(raw.Info, raw.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) throw new InvalidDataException("Das Bild lässt sich nicht lesen.");

        scale = Math.Min(1f, MaxSide / (float)Math.Max(dim.Width, dim.Height));
        int w = Math.Max(1, (int)(dim.Width * scale)), h = Math.Max(1, (int)(dim.Height * scale));
        var o = codec.EncodedOrigin;
        bool swap = o is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        using var upright = new SKBitmap(new SKImageInfo(swap ? h : w, swap ? w : h, SKColorType.Rgba8888, SKAlphaType.Premul, srgb));
        using (var canvas = new SKCanvas(upright))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.SetMatrix(Orientation(o, w, h));
            using var img = SKImage.FromBitmap(raw);
            canvas.DrawImage(img, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        var image = SKImage.FromBitmap(upright);
        var info = new SKImageInfo(upright.Width, upright.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul, srgb);
        var bytes = new byte[info.BytesSize];
        unsafe
        {
            fixed (byte* p = bytes)
                if (!image.ReadPixels(info, (nint)p, info.RowBytes, 0, 0)) throw new InvalidDataException("Das Bild lässt sich nicht lesen.");
        }
        return (new RgbaImage(info.Width, info.Height, bytes), image);
    }

    /// <summary>Tonwerte als Farbfilter; die Deckkraft bleibt.</summary>
    public static SKColorFilter ToneFilter(PhotoAdjust adjust)
    {
        var tone = adjust.ToneTable();
        return SKColorFilter.CreateTable(Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(), tone, tone, tone);
    }

    /// <summary>Foto zugeschnitten und mit Tonwerten, wie es in die Umwandlung geht; für den Vergleich in der Ansicht „Foto“.</summary>
    public static SKImage Adjusted(SKImage photo, PhotoAdjust? adjust)
    {
        if (adjust is null or { IsNeutral: true }) return photo;
        var (x, y, w, h) = adjust.Crop(photo.Width, photo.Height);
        using var filter = ToneFilter(adjust);
        using var paint = new SKPaint { ColorFilter = filter };
        return Redraw(photo, new SKRect(x, y, x + w, y + h), w, h, paint);
    }

    /// <summary>Kleinere Fassung für flüssiges Ziehen beim Zuschneiden.</summary>
    public static SKImage Preview(SKImage photo, int maxSide)
    {
        float s = maxSide / (float)Math.Max(photo.Width, photo.Height);
        if (s >= 1) return photo;
        using var paint = new SKPaint();
        return Redraw(photo, new SKRect(0, 0, photo.Width, photo.Height), Math.Max(1, (int)(photo.Width * s)), Math.Max(1, (int)(photo.Height * s)), paint);
    }

    private static SKImage Redraw(SKImage photo, SKRect part, int w, int h, SKPaint paint)
    {
        using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Transparent);
            c.DrawImage(photo, part, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }
        return SKImage.FromBitmap(bmp);
    }

    /// <summary>Verkleinertes, gedrehtes Bild ohne Aufnahmedaten (Ort, Kamera) als Datei.</summary>
    public static byte[] Pack(RgbaImage pixels, SKImage image)
    {
        bool opaque = true;
        for (int i = 3; i < pixels.Pixels.Length && opaque; i += 4) opaque = pixels.Pixels[i] == 255;
        using var data = image.Encode(opaque ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Webp, 90);
        return data.ToArray();
    }

    // w, h = Größe vor dem Drehen
    private static SKMatrix Orientation(SKEncodedOrigin o, int w, int h) => o switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity,
    };
}
