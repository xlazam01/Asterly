using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

/// <summary>The Site page's photo landscape: a Stellarium spherical landscape in the data folder or installed in Stellarium.</summary>
public sealed class StellariumLandscapeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "asterly-landscape-" + Guid.NewGuid().ToString("N"));
    private static readonly Site Home = new("home", 50.0755, 14.4378, 250, "Europe/Prague");

    public StellariumLandscapeTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Landscape(string folder, string type = "spherical", double latitude = 50.0755, bool withImage = true, double rotation = -90)
    {
        var path = Path.Combine(_root, folder);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "landscape.ini"), $"""
            [landscape]
            name = Asterly home (photo)
            type = {type}
            maptex = pano.png
            maptex_top = 45
            maptex_bottom = -90
            angle_rotatez = {rotation.ToString(System.Globalization.CultureInfo.InvariantCulture)}

            [location]
            planet = Earth
            latitude = +{latitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}
            longitude = +14.4378
            """);
        if (withImage)
            File.WriteAllBytes(Path.Combine(path, "pano.png"), new byte[] { 1 });
        return path;
    }

    [Fact]
    public void A_spherical_landscape_gives_its_photo_altitudes_and_the_azimuth_of_its_left_edge()
    {
        var landscape = StellariumLandscapes.Read(Landscape("stellarium/asterly_home_photo"));

        Assert.NotNull(landscape);
        Assert.Equal("Asterly home (photo)", landscape!.Name);
        Assert.Equal(45, landscape.TopDeg);
        Assert.Equal(-90, landscape.BottomDeg);
        Assert.Equal(0, landscape.LeftAzimuthDeg);
        Assert.EndsWith("pano.png", landscape.ImagePath);
    }

    [Fact]
    public void An_image_column_maps_to_its_azimuth_the_way_Stellarium_draws_it()
    {
        // asterly_home_pano.png (6144 px wide, angle_rotatez -90): the skyline steps up at column 4008, where the
        // theodolite log steps from 11.8 to 17.5 degrees between azimuth 234 and 236 (#226).
        var home = StellariumLandscapes.Read(Landscape("home"))!;
        Assert.Equal(0, home.AzimuthAt(0, 6144));
        Assert.Equal(90, home.AzimuthAt(1536, 6144));
        Assert.Equal(234.84, home.AzimuthAt(4008, 6144), 2);
        Assert.Equal(4008, home.ColumnAt(home.AzimuthAt(4008, 6144), 6144), 6);
        Assert.Equal(0, home.ColumnAt(360, 6144), 6);

        // Without a rotation the seam is at east; a positive rotation moves it on towards south.
        Assert.Equal(90, StellariumLandscapes.Read(Landscape("east", rotation: 0))!.AzimuthAt(0, 6144));
        Assert.Equal(100, StellariumLandscapes.Read(Landscape("turned", rotation: 10))!.AzimuthAt(0, 6144));
        Assert.Equal(355, StellariumLandscapes.Read(Landscape("west", rotation: -95))!.AzimuthAt(0, 6144));
    }

    [Fact]
    public void The_skyline_is_the_top_edge_of_the_highest_opaque_pixel_round_the_compass()
    {
        // 360 columns, one per degree from north; 90 rows from 45 degrees down to -45, so a row is one degree.
        var landscape = new StellariumLandscape("test", "pano.png", 45, -45, 0, "");
        const int width = 360, height = 90;
        var alpha = new byte[width * height];
        void Opaque(int column, int fromRow)
        {
            for (var y = fromRow; y < height; y++)
                alpha[y * width + column] = 255;
        }

        for (var x = 0; x < width; x++)
            Opaque(x, 40);          // ground at 5 degrees everywhere
        Opaque(100, 20);            // a mast at azimuth 100 up to 25 degrees
        alpha[10 * width + 200] = 100;   // a faint pixel in the sky is not the skyline
        for (var x = 299; x <= 301; x++)
            for (var y = 0; y < height; y++)
                alpha[y * width + x] = 0;   // open sky down to the photo's bottom

        var skyline = landscape.Skyline(alpha, width, height, stepDeg: 1);

        Assert.Equal(360, skyline.Count);
        Assert.Equal(new HorizonPoint(0, 5), skyline[0]);
        Assert.Equal(25, skyline[100].AltitudeDeg);
        Assert.Equal(5, skyline[200].AltitudeDeg);
        Assert.Equal(0, skyline[300].AltitudeDeg);
    }

    [Fact]
    public void The_skyline_follows_the_photo_seam()
    {
        // The left edge at azimuth 270: column 0 shows west, so the mast at column 10 stands at azimuth 280.
        var landscape = new StellariumLandscape("test", "pano.png", 45, -45, 270, "");
        const int width = 360, height = 90;
        var alpha = new byte[width * height];
        for (var y = 30; y < height; y++)
            alpha[y * width + 10] = 255;

        var skyline = landscape.Skyline(alpha, width, height, stepDeg: 1);

        Assert.Equal(15, skyline[280].AltitudeDeg);
        Assert.Equal(0, skyline[279].AltitudeDeg);
    }

    [Fact]
    public void A_polygonal_landscape_or_a_missing_photo_is_not_used()
    {
        Assert.Null(StellariumLandscapes.Read(Landscape("a", type: "polygonal")));
        Assert.Null(StellariumLandscapes.Read(Landscape("b", withImage: false)));
        Assert.Null(StellariumLandscapes.Read(Path.Combine(_root, "none")));
    }

    [Fact]
    public void Stellarium_landscapes_are_matched_to_the_site_by_location()
    {
        Landscape("stellarium/elsewhere", latitude: 48.5);
        Landscape("stellarium/home_photo");

        var found = StellariumLandscapes.Find(Path.Combine(_root, "data"), Home, Path.Combine(_root, "stellarium"));

        Assert.NotNull(found);
        Assert.EndsWith("home_photo", found!.Folder);
        Assert.Null(StellariumLandscapes.Find(null, Home with { LatitudeDeg = 40 }, Path.Combine(_root, "stellarium")));
    }

    [Fact]
    public void The_data_folder_comes_before_stellarium()
    {
        Landscape("stellarium/home_photo");
        Landscape("data/landscapes/home", latitude: 10);

        var found = StellariumLandscapes.Find(Path.Combine(_root, "data"), Home, Path.Combine(_root, "stellarium"));

        Assert.EndsWith(Path.Combine("landscapes", "home"), found!.Folder);
    }
}
