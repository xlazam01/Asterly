using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>#449: the all-sky picture is cut to its sky circle; the square around it stays inside the picture.</summary>
public sealed class SkyCircleTests
{
    [Fact]
    public void Auto_is_the_centred_square_of_the_pictures_height()
    {
        // indi-allsky's 1920 x 1080 frame: the sky is the middle 1080 x 1080, the black sides and their text are cut.
        Assert.Equal((420.0, 0.0, 1080.0), SkyCircle.Auto.SquareIn(1920, 1080));
        Assert.Equal(SkyCircle.Auto, new SiteDevice(SiteDeviceRole.AllSky, "a", "indi-allsky", "h", null, Source.Manual).SkyCircleOrAuto);
    }

    [Fact]
    public void A_set_circle_gives_its_own_square_in_picture_pixels()
    {
        // Centre at 40 % of the width and 55 % of the height, radius 40 % of the height.
        var (left, top, size) = new SkyCircle(0.4, 0.55, 0.4).SquareIn(2000, 1000);

        Assert.Equal(400, left, 9);
        Assert.Equal(150, top, 9);
        Assert.Equal(800, size, 9);
    }

    [Fact]
    public void A_circle_over_an_edge_is_moved_inside_and_one_larger_than_the_picture_shrinks_to_its_shorter_side()
    {
        Assert.Equal((0.0, 0.0, 600.0), new SkyCircle(0.05, 0.5, 0.5).SquareIn(1600, 600));       // moved right to the left edge
        Assert.Equal((1000.0, 0.0, 600.0), new SkyCircle(0.99, 0.5, 0.5).SquareIn(1600, 600));     // moved left to the right edge
        Assert.Equal((500.0, 0.0, 600.0), new SkyCircle(0.5, 0.5, 1.0).SquareIn(1600, 600));       // as tall as the picture at most
        Assert.Equal((0.0, 200.0, 600.0), SkyCircle.Auto.SquareIn(600, 1000));                    // a portrait picture: its width
        Assert.Equal((0.0, 0.0, 0.0), SkyCircle.Auto.SquareIn(0, 1080));
    }
}
