using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

/// <summary>Which catalogue objects are Pick candidates (#246, settling #247 and #242).</summary>
public class CandidateFilterTests
{
    private const string Header =
        "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";

    private static string Row(string name, string type, string ra = "03:00:00.00", string dec = "+20:00:00.0", string size = "",
        string bMag = "", string vMag = "", string messier = "", string identifiers = "", string common = "") =>
        $"{name};{type};{ra};{dec};Tau;{size};;;{bMag};{vMag};;;;;;;;;;;;;;{messier};;;;{identifiers};{common};;;";

    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    /// <summary>Writes NGC.csv plus the given files beside its folder and returns the candidate identifiers.</summary>
    private static IReadOnlyList<string> CandidatesOf(string[] rows, IReadOnlySet<string>? keep = null, params (string File, string Text)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "asterly-cand-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "openngc");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", rows.Prepend(Header)));
            foreach (var (file, text) in files)
                File.WriteAllText(Path.Combine(root, file), text);
            return OpenNgcCatalogue.LoadCandidates(folder, keep ?? None).Select(t => t.Id).ToList();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public void Named_and_listed_objects_are_candidates_and_an_unnamed_unlisted_one_without_magnitude_is_not()
    {
        var ids = CandidatesOf(new[]
        {
            Row("NGC1499", "Neb", common: "California Nebula"),
            Row("NGC0221", "G", messier: "032"),
            Row("NGC0891", "G", bMag: "12.5", identifiers: "PGC 009031,C 023"),
            Row("C009", "HII", identifiers: "LBN 529,SH 2-155"),
            Row("NGC2264", "Cl+N", identifiers: "SH 2-273"),
            Row("NGC2183", "HII", identifiers: "LBN 996"),
            Row("IC0360", "Neb", size: "180", identifiers: "LBN 786"),
            Row("IC1805", "Cl+N"),
            Row("NGC2024", "Neb"),
            Row("IC0341", "Neb", size: "134.9"),
            Row("NGC5385", "OCl"),
        }, files: new[]
        {
            ("common-names.csv", "id,name\nIC1805,Heart Nebula\n"),
            ("name-corrections.csv", "id,name,source\nNGC2024,Flame Nebula,NASA\n"),
            ("lbn-brightness.csv", "id,lbn,brightness\nNGC2183,LBN 996,3\nIC0360,LBN 786,4\n"),   // class 4 is too faint to count
        });

        Assert.Equal(new[] { "NGC1499", "NGC0221", "NGC0891", "C009", "NGC2264", "NGC2183", "IC1805", "NGC2024" }, ids);
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public void An_object_brighter_than_the_limit_is_a_candidate_by_V_magnitude_or_else_B()
    {
        var limit = CandidateFilter.MagnitudeLimit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var ids = CandidatesOf(new[]
        {
            Row("NGC0001", "G", vMag: limit),
            Row("NGC0002", "G", bMag: "10.5"),
            Row("NGC0003", "G", bMag: "10.5", vMag: "11.49"),   // V wins over B
            Row("IC2067", "Neb", bMag: "12.36", vMag: "11.49"),
        });

        Assert.Equal(new[] { "NGC0001", "NGC0002" }, ids);
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public void Favourites_and_project_targets_always_stay_candidates()
    {
        var ids = CandidatesOf(new[] { Row("IC0341", "Neb"), Row("NGC5385", "OCl"), Row("IC0353", "Neb") },
            keep: new HashSet<string> { "IC0341", "NGC5385" });

        Assert.Equal(new[] { "IC0341", "NGC5385" }, ids);
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public void A_region_inside_a_galaxy_is_not_a_candidate_of_its_own_unless_named_listed_or_kept()
    {
        // NGC2403 is 20' across; NGC2404 sits 3' from its centre, NGC9002 40' away.
        var rows = new[]
        {
            Row("NGC2403", "G", "07:36:51.40", "+65:36:09.2", size: "19.95", vMag: "8.4"),
            Row("NGC2404", "HII", "07:37:06.73", "+65:36:38.9", vMag: "10.5"),
            Row("NGC9001", "HII", "07:37:06.73", "+65:38:00.0", vMag: "10.5", common: "Named Knot"),
            Row("NGC9002", "HII", "07:36:51.40", "+66:16:09.2", vMag: "10.5"),
            Row("NGC9003", "G", "07:37:00.00", "+65:37:00.0", vMag: "10.5"),    // a galaxy in front of another stays
        };

        Assert.Equal(new[] { "NGC2403", "NGC9001", "NGC9002", "NGC9003" }, CandidatesOf(rows));
        Assert.Contains("NGC2404", CandidatesOf(rows, keep: new HashSet<string> { "NGC2404" }));
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public void A_listed_part_of_another_object_is_not_a_candidate_of_its_own_unless_kept()
    {
        var rows = new[]
        {
            Row("NGC2174", "Neb", common: "Monkey Head Nebula"),
            Row("NGC2175", "Cl+N", vMag: "6.8", identifiers: "LBN 854"),
        };
        var partOf = ("part-of.csv", "id,partOf,source\nNGC2175,NGC2174,cluster inside the nebula\n");

        Assert.Equal(new[] { "NGC2174" }, CandidatesOf(rows, files: partOf));
        Assert.Equal(new[] { "NGC2174", "NGC2175" }, CandidatesOf(rows, keep: new HashSet<string> { "NGC2175" }, files: partOf));
    }

    [Theory]
    [Trait("Requirement", "DATA-012")]
    [InlineData("NGC9999,NGC2174,typo", "NGC9999")]
    [InlineData("NGC2175,NGC9999,typo", "NGC9999")]
    [InlineData("NGC2175,NGC2175,itself", "part of itself")]
    [InlineData("NGC2175,NGC2174,", "source")]
    public void A_bad_part_of_row_is_reported_with_the_file(string line, string expected)
    {
        var error = Assert.Throws<DataFileException>(() => CandidatesOf(
            new[] { Row("NGC2174", "Neb", common: "Monkey Head Nebula"), Row("NGC2175", "Cl+N", vMag: "6.8") },
            files: ("part-of.csv", "id,partOf,source\n" + line + "\n")));

        Assert.Contains(expected, error.Message);
        Assert.Contains("part-of.csv", error.Message);
    }

    [Theory]
    [Trait("Requirement", "DATA-012")]
    [InlineData("IC9999,LBN 786,4", "IC9999")]
    [InlineData("IC0360,LBN 786,7", "class from 1 to 6")]
    [InlineData("IC0360,LBN 786,", "brightness")]
    public void A_bad_LBN_brightness_row_is_reported_with_the_file(string line, string expected)
    {
        var error = Assert.Throws<DataFileException>(() => CandidatesOf(
            new[] { Row("IC0360", "Neb") }, files: ("lbn-brightness.csv", "id,lbn,brightness\n" + line + "\n")));

        Assert.Contains(expected, error.Message);
        Assert.Contains("lbn-brightness.csv", error.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public void A_part_of_another_part_is_reported()
    {
        var error = Assert.Throws<DataFileException>(() => CandidatesOf(
            new[] { Row("NGC1973", "Neb"), Row("NGC1977", "Cl+N"), Row("NGC1976", "Cl+N", messier: "042") },
            files: ("part-of.csv", "id,partOf,source\nNGC1973,NGC1977,a\nNGC1977,NGC1976,b\n")));

        Assert.Contains("NGC1977", error.Message);
        Assert.Contains("part-of.csv", error.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public void The_shipped_catalogue_keeps_the_showpieces_and_drops_the_faint_unnamed_and_duplicate_objects()
    {
        var targets = OpenNgcCatalogue.LoadCandidates(Path.Combine(AppContext.BaseDirectory, "catalogue", "openngc"), None);
        var ids = targets.Select(t => t.Id).ToHashSet();

        Assert.InRange(targets.Count, 700, 1500);
        foreach (var famous in new[] { "NGC0224", "NGC1976", "NGC7000", "NGC2024", "IC1805", "IC0434", "NGC2238", "NGC2174", "NGC6960", "C014", "Mel022", "NGC0891" })
            Assert.Contains(famous, ids);
        // #246 faint patches, #247 unknown-size obscure objects, #242 an HII region in NGC 2403, and parts listed twice.
        foreach (var dropped in new[] { "IC0341", "IC0353", "IC0354", "IC0360", "IC2067", "IC5132", "IC5133", "NGC5385", "NGC2404",
                     "NGC0604", "NGC5461", "NGC2175", "NGC2237", "NGC2239", "NGC2246", "NGC1982", "B033", "NGC0869", "NGC5195" })
            Assert.DoesNotContain(dropped, ids);
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public void No_two_shipped_candidates_north_of_minus_35_share_a_display_name()
    {
        var targets = OpenNgcCatalogue.LoadCandidates(Path.Combine(AppContext.BaseDirectory, "catalogue", "openngc"), None);

        var shared = targets.Where(t => t.Name is not null && t.DecDeg > -35)
            .GroupBy(t => t.Name).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(t => t.Id))}");

        Assert.Empty(shared);
    }
}
