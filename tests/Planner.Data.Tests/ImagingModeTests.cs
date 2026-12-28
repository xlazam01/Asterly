using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public class ImagingModeTests
{
    // docs/imaging-modes.md
    [Theory]
    [InlineData("G", ImagingMode.Broadband)]
    [InlineData("GPair", ImagingMode.Broadband)]
    [InlineData("GTrpl", ImagingMode.Broadband)]
    [InlineData("GGroup", ImagingMode.Broadband)]
    [InlineData("OCl", ImagingMode.Broadband)]
    [InlineData("GCl", ImagingMode.Broadband)]
    [InlineData("*Ass", ImagingMode.Broadband)]
    [InlineData("RfN", ImagingMode.Broadband)]
    [InlineData("DrkN", ImagingMode.Broadband)]
    [InlineData("HII", ImagingMode.Narrowband)]
    [InlineData("EmN", ImagingMode.Narrowband)]
    [InlineData("SNR", ImagingMode.Narrowband)]
    [InlineData("PN", ImagingMode.Narrowband)]
    [InlineData("Neb", ImagingMode.Narrowband)]
    [InlineData("Cl+N", ImagingMode.Narrowband)]
    [Trait("Requirement", "PICK-004")]
    public void Each_deep_sky_type_has_the_documented_recommended_mode(string type, ImagingMode expected)
    {
        Assert.Equal(expected, ImagingModeTable.For(type));
    }

    [Theory]
    [InlineData("SNR", FilterRole.SiiOiii)]        // supernova remnants: strong [SII] and [OIII]
    [InlineData("HII", FilterRole.DualBand)]
    [InlineData("EmN", FilterRole.DualBand)]
    [InlineData("PN", FilterRole.DualBand)]
    [InlineData("Neb", FilterRole.DualBand)]
    [InlineData("Cl+N", FilterRole.DualBand)]
    [InlineData("G", FilterRole.DualBand)]         // the default; only used if a Project asks for narrowband
    [Trait("Requirement", "PICK-005")]
    public void The_narrowband_filter_follows_the_object_type(string type, FilterRole expected)
    {
        Assert.Equal(expected, ImagingModeTable.NarrowbandFilterFor(type));
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void The_shipped_catalogue_gives_supernova_remnants_the_sii_oiii_filter()
    {
        var targets = OpenNgcCatalogue.Load(Path.Combine(AppContext.BaseDirectory, "catalogue", "openngc"))
            .ToDictionary(t => t.Id);

        Assert.Equal(FilterRole.SiiOiii, targets["NGC1952"].NarrowbandFilter);   // Crab Nebula
        Assert.Equal(FilterRole.SiiOiii, targets["NGC6960"].NarrowbandFilter);   // Veil Nebula
        Assert.Equal(FilterRole.DualBand, targets["NGC1976"].NarrowbandFilter);  // Orion Nebula
    }

    [Theory]
    [InlineData("*")]
    [InlineData("**")]
    [InlineData("Dup")]
    [InlineData("Other")]
    [InlineData("NonEx")]
    [InlineData("Nova")]
    [InlineData("")]
    [InlineData("Quasar")]
    [Trait("Requirement", "PICK-004")]
    public void Types_that_are_not_candidates_have_no_mode(string type)
    {
        Assert.Null(ImagingModeTable.For(type));
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void Overrides_are_read_from_csv_lines()
    {
        var lines = new[] { "id,mode,note", "NGC1435,broadband,Merope: reflection", "", "B033,Narrowband,Horsehead" };

        var overrides = ModeOverrides.Parse(lines);

        Assert.Equal(ImagingMode.Broadband, overrides["NGC1435"]);
        Assert.Equal(ImagingMode.Narrowband, overrides["B033"]);
        Assert.Equal(2, overrides.Count);
    }

    [Theory]
    [InlineData("NGC1435,purple", "purple")]
    [InlineData("NGC1435,1", "'1'")]
    [InlineData("NGC1435", "NGC1435")]
    [InlineData(",broadband", "id")]
    [Trait("Requirement", "PICK-004")]
    public void A_bad_overrides_row_is_rejected_naming_it(string row, string mentioned)
    {
        var ex = Assert.Throws<DataFileException>(() => ModeOverrides.Parse(new[] { "id,mode,note", row }));

        Assert.Contains(mentioned, ex.Message);
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void An_object_listed_twice_in_the_overrides_is_rejected()
    {
        var ex = Assert.Throws<DataFileException>(
            () => ModeOverrides.Parse(new[] { "id,mode,note", "B033,narrowband,", "B033,broadband," }));

        Assert.Contains("B033", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void An_overrides_file_without_its_header_is_rejected()
    {
        var ex = Assert.Throws<DataFileException>(() => ModeOverrides.Parse(new[] { "B033,narrowband," }));

        Assert.Contains("header", ex.Message);
    }
}
