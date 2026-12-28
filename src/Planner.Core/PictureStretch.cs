using SkiaSharp;

namespace Planner.Core;

/// <summary>
/// Darkens a greyscale survey picture whose sky came out light (NASA SkyView's DSS2 red over a wide field): the sky level (a low
/// percentile of the brightness) goes to near black and the brightest stars to white, linearly between. A sky picture is mostly
/// sky, so the percentile finds it whatever the server's scaling did.
/// </summary>
public static class PictureStretch
{
    /// <summary>The share of pixels at or below the black point.</summary>
    public const double BlackShare = 0.25;

    /// <summary>The share of pixels at or below the white point; the rest are the brightest stars.</summary>
    public const double WhiteShare = 0.999;

    /// <summary>The stretched JPEG, or the bytes unchanged when they cannot be decoded or hold no range to stretch.</summary>
    public static byte[] Darken(byte[] jpeg, int quality = 90)
    {
        using var data0 = SKData.CreateCopy(jpeg);
        using var codec = SKCodec.Create(data0);
        if (codec is null)
            return jpeg;
        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null)
            return jpeg;

        var pixels = bitmap.Pixels;
        var histogram = new int[256];
        var grey = new byte[pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            grey[i] = (byte)Math.Round(0.2126 * p.Red + 0.7152 * p.Green + 0.0722 * p.Blue);
            histogram[grey[i]]++;
        }

        int Level(double share)
        {
            var target = share * pixels.Length;
            long count = 0;
            for (var v = 0; v < 256; v++)
            {
                count += histogram[v];
                if (count >= target)
                    return v;
            }

            return 255;
        }

        var black = Level(BlackShare);
        var white = Level(WhiteShare);
        if (white - black < 8)
            return jpeg;

        var map = new byte[256];
        for (var v = 0; v < 256; v++)
            map[v] = (byte)Math.Clamp(Math.Round((v - black) * 255.0 / (white - black)), 0, 255);

        var output = new SKColor[pixels.Length];
        for (var i = 0; i < pixels.Length; i++)
        {
            var g = map[grey[i]];
            output[i] = new SKColor(g, g, g);
        }

        using var result = new SKBitmap(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Opaque) { Pixels = output };
        using var image = SKImage.FromBitmap(result);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return data?.ToArray() ?? jpeg;
    }
}
