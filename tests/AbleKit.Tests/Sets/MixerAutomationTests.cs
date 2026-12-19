using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>Replacing a track's volume, pan and send automation on the fixture plus <see cref="MixerSet"/>'s mixer (CRLF).</summary>
public sealed class MixerAutomationTests
{
    [Fact]
    public void Volume_is_replaced_with_ramps_steps_and_a_curve_and_reads_back()
    {
        var curve = new AutomationCurve(0.25, 0, 0.75, 1);
        var volume = new MixerControl(
            0.5,
            [new(8, 0.5), new(16, 1), new(16, 0.25, curve), new(32, 1.5)]
        );
        var editor = MixerSet.Editor(MixerSet.WithMixer());

        editor.ReplaceVolumeAutomation(11, volume);

        var track = editor.Set.Tracks[1];
        var xml = editor.ToXml();

        Assert.Equal(volume.Value, track.Volume.Value);
        Assert.Equal(volume.Points, track.Volume.Points);
        Assert.Contains("<Manual Value=\"0.5\" />", xml, StringComparison.Ordinal);
        Assert.Contains(
            "Value=\"0.25\" CurveControl1X=\"0.25\" CurveControl1Y=\"0\" CurveControl2X=\"0.75\" CurveControl2Y=\"1\" />",
            xml,
            StringComparison.Ordinal
        );
        Assert.False(xml.Replace("\r\n", "", StringComparison.Ordinal).Contains('\n'));

        // Only track 11's own lane changed, and nothing else in the set did.
        var (removed, _) = LineDiff.Of(MixerSet.WithMixer(), xml);

        Assert.DoesNotContain(removed, l => l.Contains("MainTrack", StringComparison.Ordinal));
        Assert.Equal(1, editor.Set.Tracks[0].Volume.Value);
    }

    [Fact]
    public void Events_take_ids_from_the_pointee_counter_when_theirs_are_shared()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());

        editor.ReplaceVolumeAutomation(11, new(1, [new(8, 1), new(16, 0.5)]));

        var xml = editor.ToXml();

        var ids = System
            .Text.RegularExpressions.Regex.Matches(
                xml,
                "<(?:Float|Enum|Bool)Event Id=\"(\\d+)\" Time=\"[^\"]*\" Value=\"[^\"]*\""
            )
            .Select(m => m.Groups[1].Value)
            .ToList();

        // The fixture's tracks each number their events from 0, so an id Live would not repeat is shared;
        // the lane takes fresh ids from the counter that numbers the targets, for all three events.
        Assert.Contains(
            "<FloatEvent Id=\"520\" Time=\"-63072000\" Value=\"1\" />",
            xml,
            StringComparison.Ordinal
        );
        Assert.Contains("<FloatEvent Id=\"521\" Time=\"8\"", xml, StringComparison.Ordinal);
        Assert.Contains("<FloatEvent Id=\"522\" Time=\"16\"", xml, StringComparison.Ordinal);
        Assert.Contains("<NextPointeeId Value=\"523\" />", xml, StringComparison.Ordinal);
        Assert.NotEmpty(ids);
    }

    [Fact]
    public void Pan_and_a_send_get_an_envelope_when_they_had_none_and_lose_it_with_their_points()
    {
        var original = MixerSet.WithMixer();
        var editor = MixerSet.Editor(original);

        editor.ReplacePanAutomation(11, new(-0.5, [new(8, 0), new(16, 1)]));
        editor.ReplaceSendAutomation(11, 1, new(0.5, [new(4, 1), new(12, 0.25)]));

        var track = editor.Set.Tracks[1];

        Assert.Equal(new MixerControl(-0.5, [new(8, 0), new(16, 1)]), track.Pan, MixerComparer);
        Assert.Equal(0.0003162277571, track.Sends[0].Value);
        Assert.Equal(
            new MixerControl(0.5, [new(4, 1), new(12, 0.25)]),
            track.Sends[1],
            MixerComparer
        );
        Assert.Contains("<AutomationEnvelope Id=\"1\">", editor.ToXml(), StringComparison.Ordinal);
        Assert.Contains("<AutomationEnvelope Id=\"2\">", editor.ToXml(), StringComparison.Ordinal);
        Assert.Contains("<PointeeId Value=\"501\" />", editor.ToXml(), StringComparison.Ordinal);
        Assert.Contains("<PointeeId Value=\"505\" />", editor.ToXml(), StringComparison.Ordinal);

        editor.ReplacePanAutomation(11, new(0));
        editor.ReplaceSendAutomation(11, 1, new(0.0003162277571));

        // The counter only moves forward, as Live's does.
        Assert.Equal(
            original,
            editor
                .ToXml()
                .Replace(
                    "<NextPointeeId Value=\"526\" />",
                    "<NextPointeeId Value=\"520\" />",
                    StringComparison.Ordinal
                )
        );
    }

    [Fact]
    public void Clearing_the_only_envelope_of_a_track_leaves_an_empty_list_that_a_later_edit_fills()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());

        // Track 13 is a MIDI track whose list holds only its volume envelope.
        editor.ReplaceVolumeAutomation(13, new(1, [new(8, 1)]));
        editor.ReplaceVolumeAutomation(13, new(1));

        Assert.Equal(1, editor.Set.Tracks[3].Volume.Value);
        Assert.Empty(editor.Set.Tracks[3].Volume.Points);
        Assert.Contains("<Envelopes />", editor.ToXml(), StringComparison.Ordinal);

        editor.ReplaceVolumeAutomation(13, new(0.5, [new(4, 1)]));

        Assert.Equal(new MixerControl(0.5, [new(4, 1)]), editor.Set.Tracks[3].Volume);
    }

    [Fact]
    public void A_value_is_checked_against_the_range_the_control_states()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());
        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() => editor.ReplacePanAutomation(11, new(1.01)));
        Assert.Throws<ArgumentException>(() =>
            editor.ReplacePanAutomation(11, new(0, [new(8, -1.01)]))
        );
        Assert.Throws<ArgumentException>(() => editor.ReplaceSendAutomation(11, 0, new(1.01)));
        Assert.Throws<ArgumentException>(() => editor.ReplaceSendAutomation(11, 0, new(0)));
        Assert.Throws<ArgumentException>(() => editor.ReplaceVolumeAutomation(10, new(2.1)));
        Assert.Throws<ArgumentException>(() => editor.ReplaceVolumeAutomation(10, new(double.NaN)));
        Assert.Equal(before, editor.ToXml());

        editor.ReplaceVolumeAutomation(10, new(1.99526238));
        editor.ReplacePanAutomation(11, new(-1, [new(8, 1)]));
        editor.ReplaceSendAutomation(11, 0, new(1));

        Assert.Equal(1.99526238, editor.Set.Tracks[0].Volume.Value);
    }

    [Fact]
    public void Points_are_checked_before_anything_is_written()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());
        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() =>
            editor.ReplacePanAutomation(11, new(0, [new(0, 0)]))
        );
        Assert.Throws<ArgumentException>(() =>
            editor.ReplacePanAutomation(11, new(0, [new(8, 0), new(4, 0)]))
        );
        Assert.Throws<ArgumentException>(() =>
            editor.ReplacePanAutomation(11, new(0, [new(double.NaN, 0)]))
        );
        Assert.Throws<ArgumentException>(() =>
            editor.ReplacePanAutomation(11, new(0, [new(8, 0, new(1.5, 0, 0.5, 1))]))
        );
        Assert.Throws<ArgumentNullException>(() => editor.ReplacePanAutomation(11, null!));
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void An_unknown_track_send_or_a_track_without_the_control_is_refused()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());
        var before = editor.ToXml();

        Assert.Throws<KeyNotFoundException>(() => editor.ReplaceVolumeAutomation(99, new(1)));
        Assert.Throws<KeyNotFoundException>(() => editor.ReplaceSendAutomation(11, 2, new(1)));
        Assert.Throws<KeyNotFoundException>(() => editor.ReplaceSendAutomation(11, -1, new(1)));
        Assert.Throws<KeyNotFoundException>(() => editor.ReplaceSendAutomation(12, 0, new(1)));
        Assert.Throws<InvalidDataException>(() => editor.ReplacePanAutomation(12, new(0)));
        Assert.Equal(before, editor.ToXml());
    }

    private static readonly IEqualityComparer<MixerControl> MixerComparer = new Same();

    private sealed class Same : IEqualityComparer<MixerControl>
    {
        public bool Equals(MixerControl? x, MixerControl? y) =>
            x is not null
            && y is not null
            && x.Value == y.Value
            && x.Points.SequenceEqual(y.Points);

        public int GetHashCode(MixerControl obj) => obj.Points.Count;
    }
}
