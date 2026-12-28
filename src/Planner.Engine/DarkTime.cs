namespace Planner.Engine;

/// <summary>Where a moment stands against a Night's dark (the nautical dark, #243): none that night, before dusk, in the dark, or after dawn.</summary>
public enum DarkPhase { None, Before, During, Over }

/// <summary>
/// The dark left of a Night at a moment (#142, nautical since #243): before dusk all of it is still to come and <see cref="StartsUtc"/> says
/// when it does; in the dark it counts down to <see cref="EndsUtc"/>. <see cref="Left"/> is in whole minutes, rounded down, and
/// <see cref="FractionLeft"/> is the part of the whole dark still to come (1 before dusk, 0 after dawn and without a dark).
/// </summary>
public sealed record DarkTimeLeft(DarkPhase Phase, DateTime? StartsUtc, DateTime? EndsUtc, TimeSpan Left, double FractionLeft, Source Source);

public static class DarkTime
{
    public static DarkTimeLeft At(NightSummary night, DateTime nowUtc)
    {
        if (night is not { DuskUtc: { } dusk, DawnUtc: { } dawn })
            return new DarkTimeLeft(DarkPhase.None, null, null, TimeSpan.Zero, 0.0, Source.Computed);

        var whole = dawn - dusk;
        var (phase, left) = nowUtc < dusk ? (DarkPhase.Before, whole)
            : nowUtc < dawn ? (DarkPhase.During, dawn - nowUtc)
            : (DarkPhase.Over, TimeSpan.Zero);

        var minutes = TimeSpan.FromMinutes(Math.Floor(left.TotalMinutes));
        return new DarkTimeLeft(phase, dusk, dawn, minutes, left / whole, Source.Computed);
    }
}
