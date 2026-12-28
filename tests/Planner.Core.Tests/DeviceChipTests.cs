using Planner.Core;

namespace Planner.Core.Tests;

public class DeviceChipTests
{
    private static readonly DateTime Now = new(2026, 11, 16, 22, 30, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public void A_device_that_answered_within_its_interval_is_answering_with_its_age()
    {
        var chip = DeviceChip.Of(Now.AddSeconds(-12), failed: false, Every, Now);

        Assert.Equal(DeviceLink.Answering, chip.Link);
        Assert.Equal("● 12 s", chip.Text);
        Assert.Equal("answering, 12 s ago", chip.Spoken);
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public void The_chip_turns_stale_after_the_interval_and_no_answer_after_three_without_a_new_answer()
    {
        Assert.Equal(DeviceLink.Answering, DeviceChip.Of(Now - Every, false, Every, Now).Link);
        Assert.Equal(DeviceLink.Stale, DeviceChip.Of(Now - Every - TimeSpan.FromSeconds(1), false, Every, Now).Link);
        Assert.Equal(DeviceLink.Stale, DeviceChip.Of(Now - Every * 3, false, Every, Now).Link);
        Assert.Equal(DeviceLink.NoAnswer, DeviceChip.Of(Now - Every * 3 - TimeSpan.FromSeconds(1), false, Every, Now).Link);
        Assert.Equal("▲ 4 min", DeviceChip.Of(Now.AddMinutes(-4), false, TimeSpan.FromMinutes(2), Now).Text);
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public void A_refusal_or_a_timeout_is_no_answer_at_once_and_a_device_not_asked_has_no_age()
    {
        var failed = DeviceChip.Of(Now.AddSeconds(-2), failed: true, Every, Now);
        Assert.Equal(DeviceLink.NoAnswer, failed.Link);
        Assert.Equal("✕ 2 s", failed.Text);
        Assert.True(failed.IsProblem);

        var never = DeviceChip.Of(null, failed: false, Every, Now);
        Assert.Equal(DeviceLink.NotChecked, never.Link);
        Assert.Equal("○", never.Text);
        Assert.Equal("not checked", never.Spoken);
        Assert.False(never.IsProblem);
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public void The_shape_alone_tells_the_three_states_apart_and_a_live_stream_says_live()
    {
        var glyphs = new[]
        {
            DeviceChip.Of(Now, false, Every, Now).Glyph,
            DeviceChip.Of(Now.AddMinutes(-1), false, Every, Now).Glyph,
            DeviceChip.Of(Now, true, Every, Now).Glyph,
        };
        Assert.Equal(3, glyphs.Distinct().Count());
        Assert.Equal("● live", DeviceChip.Live().Text);
    }

    [Theory]
    [InlineData(5, "5 s")]
    [InlineData(59, "59 s")]
    [InlineData(60, "1 min")]
    [InlineData(250, "4 min")]
    [InlineData(7300, "2 h")]
    public void Ages_read_in_seconds_minutes_and_hours(int seconds, string expected) =>
        Assert.Equal(expected, DeviceChip.Format(TimeSpan.FromSeconds(seconds)));
}
