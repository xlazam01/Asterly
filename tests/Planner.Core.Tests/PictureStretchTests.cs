using Planner.Core;
using SkiaSharp;

namespace Planner.Core.Tests;

public sealed class PictureStretchTests
{
    private static byte[] Jpeg(Func<int, int, byte> level)
    {
        using var bitmap = new SKBitmap(100, 100, SKColorType.Rgba8888, SKAlphaType.Opaque);
        for (var y = 0; y < 100; y++)
            for (var x = 0; x < 100; x++)
            {
                var v = level(x, y);
                bitmap.SetPixel(x, y, new SKColor(v, v, v));
            }

        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void A_light_grey_sky_becomes_near_black_and_a_star_stays_bright()
    {
        // A light sky (170) with a little noise and one bright star (250), as SkyView's DSS2 red over a wide field.
        var input = Jpeg((x, y) => x is >= 48 and <= 52 && y is >= 48 and <= 52 ? (byte)250 : (byte)(168 + (x * 7 + y * 3) % 5));

        using var output = SKBitmap.Decode(PictureStretch.Darken(input));

        Assert.True(output.GetPixel(10, 10).Red < 40, $"sky {output.GetPixel(10, 10).Red}");
        Assert.True(output.GetPixel(50, 50).Red > 200, $"star {output.GetPixel(50, 50).Red}");
    }

    [Fact]
    public void A_flat_picture_is_left_as_it_is()
    {
        var input = Jpeg((_, _) => 120);

        Assert.Same(input, PictureStretch.Darken(input));
    }
}
