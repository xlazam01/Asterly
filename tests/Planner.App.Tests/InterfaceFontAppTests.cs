using Avalonia.Headless.XUnit;
using Avalonia.Media;

namespace Planner.App.Tests;

/// <summary>
/// The interface fonts (docs/adr/0008) load as real faces at every weight the app uses. A variable font gave only its default
/// instance, so Medium and SemiBold were drawn as a smeared fake bold of Regular; each weight is now a file of its own.
/// </summary>
public sealed class InterfaceFontAppTests
{
    private const string Sans = "avares://Planner.App/Assets/Fonts#Source Sans 3";
    private const string Serif = "avares://Planner.App/Assets/Fonts#Source Serif 4";

    public static TheoryData<string, FontWeight> Faces => new()
    {
        { Sans, FontWeight.Normal },
        { Sans, FontWeight.Medium },
        { Sans, FontWeight.SemiBold },
        { Sans, FontWeight.Bold },
        { Serif, FontWeight.Normal },
        { Serif, FontWeight.SemiBold },
    };

    [AvaloniaTheory]
    [MemberData(nameof(Faces))]
    public void Each_weight_is_a_real_face_not_a_simulated_one(string family, FontWeight weight)
    {
        Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(family, FontStyle.Normal, weight), out var face),
            $"{family} {weight} did not load");

        Assert.StartsWith(family.Split('#')[1], face!.FamilyName);
        Assert.Equal(weight, face.Weight);
        Assert.Equal(FontSimulations.None, face.FontSimulations);
    }
}
