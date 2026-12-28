using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public class OpenNgcCatalogueTests
{
    private const string Header =
        "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";

    private static string Row(string name, string type, string ra, string dec, string messier = "", string common = "") =>
        $"{name};{type};{ra};{dec};And;10;5;;;;;;;;;;;;;;;;;{messier};;;;;{common};;;";

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void Deep_sky_objects_are_read_with_coordinates_and_names()
    {
        var csv = string.Join("\n", Header,
            Row("NGC0224", "G", "00:42:44.31", "+41:16:09.4", messier: "031", common: "Andromeda Galaxy"));

        var target = Assert.Single(OpenNgcCatalogue.Parse(csv));

        Assert.Equal("NGC0224", target.Id);
        Assert.Equal(0.712308, target.RaHours, 5);
        Assert.Equal(41.269278, target.DecDeg, 5);
        Assert.Equal("M31 Andromeda Galaxy", target.Name);
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void Southern_declinations_keep_their_sign()
    {
        var csv = string.Join("\n", Header, Row("NGC5139", "GCl", "13:26:47.28", "-47:28:46.1"));

        var target = Assert.Single(OpenNgcCatalogue.Parse(csv));

        Assert.Equal(-47.479472, target.DecDeg, 5);
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void Stars_duplicates_non_existent_objects_and_rows_without_coordinates_are_skipped()
    {
        var csv = string.Join("\n", Header,
            Row("IC0001", "**", "00:08:27.05", "+27:43:03.6"),
            Row("NGC0001", "*", "00:07:15.84", "+27:42:29.1"),
            Row("NGC0002", "Dup", "00:07:15.84", "+27:42:29.1"),
            Row("NGC0003", "NonEx", "00:07:15.84", "+27:42:29.1"),
            Row("NGC0004", "G", "", ""),
            Row("NGC0006", "OCl", "01:00:00.00", "+10:00:00.0"));

        var targets = OpenNgcCatalogue.Parse(csv);

        Assert.Equal(new[] { "NGC0006" }, targets.Select(t => t.Id));
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void A_row_with_too_few_columns_is_reported_not_skipped()
    {
        var csv = string.Join("\n", Header, "NGC0001;G;00:07:15.84");

        var ex = Assert.Throws<DataFileException>(() => OpenNgcCatalogue.Parse(csv));

        Assert.Contains("NGC0001", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void The_shipped_catalogue_loads_and_contains_the_famous_objects()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "catalogue", "openngc");

        var targets = OpenNgcCatalogue.Load(folder);

        Assert.True(targets.Count > 10000, $"only {targets.Count} objects");
        var m42 = targets.Single(t => t.Id == "NGC1976");
        Assert.Equal(5.588, m42.RaHours, 2);   // Orion Nebula, 05h 35m
        Assert.Equal(-5.39, m42.DecDeg, 1);
        Assert.Contains("M42", m42.Name);
        Assert.Contains(targets, t => t.Id == "NGC7000");
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public void Size_and_position_angle_are_read_when_the_catalogue_has_them()
    {
        // Same columns as the real file: ...;Const;MajAx;MinAx;PosAng;B-Mag;...
        var csv = string.Join("\n", Header,
            "NGC0224;G;00:42:44.31;+41:16:09.4;And;177.83;69.66;35;3.44;;;;;;;;;;;;;;;031;;;;;Andromeda Galaxy;;;",
            "NGC6720;PN;18:53:35.08;+33:01:45.0;Lyr;1.27;;;;;;;;;;;;;;;;;;057;;;;;Ring Nebula;;;",
            "NGC0001;G;00:07:15.84;+27:42:29.1;Peg;;;;;;;;;;;;;;;;;;;;;;;;;;;");

        var targets = OpenNgcCatalogue.Parse(csv).ToDictionary(t => t.Id);

        Assert.Equal(177.83, targets["NGC0224"].MajorAxisArcmin);
        Assert.Equal(69.66, targets["NGC0224"].MinorAxisArcmin);
        Assert.Equal(35.0, targets["NGC0224"].PositionAngleDeg);
        Assert.Equal(1.27, targets["NGC6720"].MajorAxisArcmin);
        Assert.Null(targets["NGC6720"].MinorAxisArcmin);
        Assert.Null(targets["NGC6720"].PositionAngleDeg);
        Assert.Null(targets["NGC0001"].MajorAxisArcmin);
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public void The_shipped_catalogue_has_the_known_sizes_of_famous_objects()
    {
        var targets = OpenNgcCatalogue.Load(Path.Combine(AppContext.BaseDirectory, "catalogue", "openngc"))
            .ToDictionary(t => t.Id);

        Assert.InRange(targets["NGC0224"].MajorAxisArcmin!.Value, 170, 190);   // Andromeda Galaxy, about 3 degrees
        Assert.Equal(35.0, targets["NGC0224"].PositionAngleDeg);
        Assert.InRange(targets["NGC7000"].MajorAxisArcmin!.Value, 100, 140);   // North America Nebula, about 2 degrees
        Assert.InRange(targets["NGC6720"].MajorAxisArcmin!.Value, 0.5, 5);     // Ring Nebula, about 1.3 arcminutes
        Assert.InRange(targets.Values.Count(t => t.MajorAxisArcmin is not null), 11000, 13000);
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void Each_target_gets_the_recommended_mode_of_its_object_type()
    {
        var csv = string.Join("\n", Header,
            Row("NGC0224", "G", "00:42:44.31", "+41:16:09.4"),
            Row("NGC1976", "Cl+N", "05:35:17.30", "-05:23:28.0"),
            Row("NGC6720", "PN", "18:53:35.08", "+33:01:45.0"));

        var modes = OpenNgcCatalogue.Parse(csv).ToDictionary(t => t.Id, t => t.Mode);

        Assert.Equal(ImagingMode.Broadband, modes["NGC0224"]);
        Assert.Equal(ImagingMode.Narrowband, modes["NGC1976"]);
        Assert.Equal(ImagingMode.Narrowband, modes["NGC6720"]);
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void The_mode_overrides_file_next_to_the_catalogue_folder_wins_over_the_type()
    {
        var root = Path.Combine(Path.GetTempPath(), "asterly-cat-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "openngc");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", Header,
                Row("NGC1435", "Neb", "03:46:11.00", "+23:47:00.0"),
                Row("B033", "DrkN", "05:40:59.00", "-02:27:30.0")));
            File.WriteAllText(Path.Combine(root, "mode-overrides.csv"),
                "id,mode,note\nNGC1435,broadband,Merope: reflection\nB033,narrowband,Horsehead in Ha\n");

            var modes = OpenNgcCatalogue.Load(folder).ToDictionary(t => t.Id, t => t.Mode);

            Assert.Equal(ImagingMode.Broadband, modes["NGC1435"]);   // Neb would be narrowband
            Assert.Equal(ImagingMode.Narrowband, modes["B033"]);     // DrkN would be broadband
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void A_trailing_slash_on_the_catalogue_folder_still_finds_the_overrides()
    {
        var root = Path.Combine(Path.GetTempPath(), "asterly-cat-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "openngc");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", Header, Row("NGC1435", "Neb", "03:46:11.00", "+23:47:00.0")));
            File.WriteAllText(Path.Combine(root, "mode-overrides.csv"), "id,mode,note\nNGC1435,broadband,Merope\n");

            var target = Assert.Single(OpenNgcCatalogue.Load(folder + Path.DirectorySeparatorChar));

            Assert.Equal(ImagingMode.Broadband, target.Mode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void An_override_for_an_object_that_is_not_in_the_catalogue_is_reported()
    {
        var root = Path.Combine(Path.GetTempPath(), "asterly-cat-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "openngc");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", Header, Row("NGC0224", "G", "00:42:44.31", "+41:16:09.4")));
            File.WriteAllText(Path.Combine(root, "mode-overrides.csv"), "id,mode,note\nNGC9999,narrowband,typo\n");

            var ex = Assert.Throws<DataFileException>(() => OpenNgcCatalogue.Load(folder));

            Assert.Contains("NGC9999", ex.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void The_shipped_catalogue_applies_the_four_decided_overrides()
    {
        var targets = OpenNgcCatalogue.Load(Path.Combine(AppContext.BaseDirectory, "catalogue", "openngc"))
            .ToDictionary(t => t.Id);

        Assert.Equal(ImagingMode.Broadband, targets["NGC1435"].Mode);    // Merope Nebula
        Assert.Equal(ImagingMode.Broadband, targets["IC4604"].Mode);     // rho Oph Nebula
        Assert.Equal(ImagingMode.Broadband, targets["NGC1977"].Mode);    // Running Man
        Assert.Equal(ImagingMode.Narrowband, targets["B033"].Mode);      // Horsehead
        Assert.Equal(ImagingMode.Narrowband, targets["NGC1976"].Mode);   // Orion Nebula, by type
        Assert.Equal(ImagingMode.Broadband, targets["NGC0224"].Mode);    // Andromeda Galaxy, by type
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void A_missing_catalogue_folder_is_reported_with_its_path()
    {
        var ex = Assert.Throws<DataFileException>(() => OpenNgcCatalogue.Load(Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid())));

        Assert.Contains("NGC.csv", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void The_common_names_file_names_objects_OpenNGC_leaves_unnamed_and_never_replaces_a_name()
    {
        var root = Path.Combine(Path.GetTempPath(), "asterly-cat-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "openngc");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", Header,
                Row("IC1805", "Cl+N", "02:32:41.51", "+61:27:24.8"),
                Row("NGC7000", "HII", "20:59:17.14", "+44:31:43.6", common: "North America Nebula")));
            File.WriteAllText(Path.Combine(root, "common-names.csv"),
                "id,name\nIC1805,Heart Nebula\nNGC7000,Something Else\n");

            var names = OpenNgcCatalogue.Load(folder).ToDictionary(t => t.Id, t => t.Name);

            Assert.Equal("Heart Nebula", names["IC1805"]);              // #91: OpenNGC has no name for it
            Assert.Equal("North America Nebula", names["NGC7000"]);     // OpenNGC's own name stays
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void A_common_name_for_an_object_not_in_the_catalogue_is_reported()
    {
        var root = Path.Combine(Path.GetTempPath(), "asterly-cat-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "openngc");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", Header, Row("IC1805", "Cl+N", "02:32:41.51", "+61:27:24.8")));
            File.WriteAllText(Path.Combine(root, "common-names.csv"), "id,name\nIC9999,Nowhere Nebula\n");

            var error = Assert.Throws<DataFileException>(() => OpenNgcCatalogue.Load(folder));
            Assert.Contains("IC9999", error.Message);
            Assert.Contains("common-names.csv", error.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Writes a one-row-per-object NGC.csv plus the given correction files beside it, loads it and cleans up.</summary>
    private static IReadOnlyList<Target> LoadWith(string[] rows, params (string File, string Text)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "asterly-cat-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "openngc");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", rows.Prepend(Header)));
            foreach (var (file, text) in files)
                File.WriteAllText(Path.Combine(root, file), text);
            return OpenNgcCatalogue.Load(folder);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void A_name_correction_replaces_a_wrong_OpenNGC_name_and_names_an_unnamed_object()
    {
        var names = LoadWith(
                new[]
                {
                    Row("IC0434", "HII", "05:41:00.88", "-02:27:13.6", common: "Flame Nebula,Orion B"),
                    Row("NGC2024", "Neb", "05:41:42.57", "-01:51:22.6"),
                    Row("NGC7000", "HII", "20:59:17.14", "+44:31:43.6", common: "North America Nebula"),
                },
                ("name-corrections.csv", "id,name,source\nIC0434,Horsehead Nebula region,B33 note\nNGC2024,Flame Nebula,NASA, Webb\n"))
            .ToDictionary(t => t.Id, t => t.Name);

        Assert.Equal("Horsehead Nebula region", names["IC0434"]);    // #241: OpenNGC's wrong name is replaced
        Assert.Equal("Flame Nebula", names["NGC2024"]);
        Assert.Equal("North America Nebula", names["NGC7000"]);      // unlisted objects keep OpenNGC's name
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void A_name_correction_needs_a_source_and_a_known_identifier()
    {
        var row = Row("NGC2024", "Neb", "05:41:42.57", "-01:51:22.6");

        var noSource = Assert.Throws<DataFileException>(() =>
            LoadWith(new[] { row }, ("name-corrections.csv", "id,name,source\nNGC2024,Flame Nebula,\n")));
        Assert.Contains("source", noSource.Message);

        var unknown = Assert.Throws<DataFileException>(() =>
            LoadWith(new[] { row }, ("name-corrections.csv", "id,name,source\nNGC9999,Nowhere,typo\n")));
        Assert.Contains("NGC9999", unknown.Message);
        Assert.Contains("name-corrections.csv", unknown.Message);
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void A_size_override_replaces_OpenNGC_size_and_position_angle()
    {
        var targets = LoadWith(
                new[]
                {
                    Row("IC1396", "Cl+N", "21:38:57.62", "+57:29:20.6"),
                    Row("NGC7000", "HII", "20:59:17.14", "+44:31:43.6"),
                    Row("NGC6618", "Neb", "18:20:47.11", "-16:10:17.5"),
                },
                ("size-overrides.csv",
                    "id,majorArcmin,minorArcmin,positionAngle,source\nIC1396,170,170,,Sh2-131\nNGC6618,40,30,15,LBN 60, Sh2-45\n"))
            .ToDictionary(t => t.Id);

        Assert.Equal((170.0, 170.0, (double?)null),
            (targets["IC1396"].MajorAxisArcmin, targets["IC1396"].MinorAxisArcmin, targets["IC1396"].PositionAngleDeg));
        Assert.Equal((40.0, 30.0, (double?)15.0),
            (targets["NGC6618"].MajorAxisArcmin, targets["NGC6618"].MinorAxisArcmin, targets["NGC6618"].PositionAngleDeg));
        Assert.Equal((10.0, 5.0), (targets["NGC7000"].MajorAxisArcmin, targets["NGC7000"].MinorAxisArcmin));  // OpenNGC's size stays
    }

    [Theory]
    [Trait("Requirement", "PICK-001")]
    [InlineData("NGC9999,170,170,,typo", "NGC9999")]
    [InlineData("IC1396,big,170,,Sh2-131", "majorArcmin")]
    [InlineData("IC1396,100,170,,Sh2-131", "larger than majorArcmin")]
    [InlineData("IC1396,170,170,,", "source")]
    public void A_bad_size_override_is_reported_with_the_file(string line, string expected)
    {
        var error = Assert.Throws<DataFileException>(() => LoadWith(
            new[] { Row("IC1396", "Cl+N", "21:38:57.62", "+57:29:20.6") },
            ("size-overrides.csv", "id,majorArcmin,minorArcmin,positionAngle,source\n" + line + "\n")));

        Assert.Contains(expected, error.Message);
        Assert.Contains("size-overrides.csv", error.Message);
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void The_shipped_catalogue_applies_the_name_and_size_corrections()
    {
        var targets = OpenNgcCatalogue.Load(Path.Combine(AppContext.BaseDirectory, "catalogue", "openngc"))
            .ToDictionary(t => t.Id);

        Assert.Equal("Horsehead Nebula region", targets["IC0434"].Name);   // #241
        Assert.Equal("Flame Nebula", targets["NGC2024"].Name);
        Assert.Equal("Heart Nebula", targets["IC1805"].Name);              // common-names.csv still fills
        Assert.Equal(170, targets["IC1396"].MajorAxisArcmin);              // #240: Sh2-131, not the 14' cluster
        Assert.Equal(170, targets["IC1396"].MinorAxisArcmin);
        Assert.Equal(150, targets["IC1805"].MajorAxisArcmin);
    }
}