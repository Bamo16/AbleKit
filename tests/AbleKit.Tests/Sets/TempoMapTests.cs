using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

public sealed class TempoMapTests
{
    [Fact]
    public void A_flat_tempo_makes_a_beat_half_a_second_at_120()
    {
        var map = new TempoMap(120, []);

        Assert.Equal(2, map.Seconds(0, 4), 12);
        Assert.Equal(4, map.BeatAfter(0, 2), 12);
        Assert.Equal(120, map.TempoAt(1000));
    }

    [Fact]
    public void The_opening_tempo_holds_until_the_first_change_and_a_step_has_no_ramp()
    {
        var map = new TempoMap(120, [new(8, 60), new(8, 240)]);

        Assert.Equal(120, map.TempoAt(7.9));
        Assert.Equal(240, map.TempoAt(8));
        Assert.Equal(4 + 8 * 60 / 240.0, map.Seconds(0, 16), 12);
    }

    [Fact]
    public void A_ramp_takes_the_average_tempo_in_beats_per_second()
    {
        // 60 to 120 BPM over 4 beats: 4 / mean tempo in seconds, with the mean taken over time, 4 * ln 2.
        var map = new TempoMap(60, [new(0, 60), new(4, 120)]);

        Assert.Equal(60 * 4 * Math.Log(2) / 60, map.Seconds(0, 4), 9);
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(5, 40)]
    [InlineData(30, 4)]
    [InlineData(31.5, 12)]
    [InlineData(70, 9)]
    public void Seconds_and_BeatAfter_are_inverses_across_ramps_and_steps(double from, double beats)
    {
        var map = new TempoMap(
            120,
            [new(32, 140.5), new(40, 90), new(48, 90), new(48, 150), new(60, 70)]
        );

        var seconds = map.Seconds(from, from + beats);

        Assert.True(seconds > 0);
        Assert.Equal(from + beats, map.BeatAfter(from, seconds), 7);
    }
}
