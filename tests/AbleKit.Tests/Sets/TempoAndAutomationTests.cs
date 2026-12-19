using AbleKit.Analysis;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>
/// Replacing the tempo and time signature changes and a track's volume, pan and sends, on the fixture
/// (whose files use CRLF) with the mixer parts it lacks added by <see cref="MixerSet"/>.
/// </summary>
public sealed class TempoAndAutomationTests
{
    private const string StartTime = "Time=\"-63072000\"";

    [Fact]
    public void Writing_back_what_each_list_reads_changes_nothing()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());
        var before = editor.ToXml();
        var set = editor.Set;

        editor.ReplaceTempoChanges(set.TempoChanges);
        editor.ReplaceTimeSignatureChanges(set.TimeSignatureChanges);

        foreach (var track in set.Tracks)
        {
            editor.ReplaceVolumeAutomation(track.Id, track.Volume);
            if (track.Id is 11)
                editor.ReplacePanAutomation(track.Id, track.Pan);

            for (var i = 0; i < track.Sends.Count; i++)
                editor.ReplaceSendAutomation(track.Id, i, track.Sends[i]);
        }

        Assert.Equal(before, editor.ToXml());
        Assert.False(editor.IsChanged);
    }

    [Fact]
    public void The_mixer_is_read_with_its_values_and_automation()
    {
        var set = MixerSet.Editor(MixerSet.WithMixer()).Set;

        Assert.Equal(new MixerControl(1), set.Tracks[0].Volume);
        Assert.Equal(new MixerControl(0), set.Tracks[1].Pan);
        Assert.Equal([0.0003162277571, 0.0003162277571], set.Tracks[1].Sends.Select(s => s.Value));
        Assert.Empty(set.Tracks[2].Sends);
        Assert.Equal(1, set.Tracks[0].Volume.Value);
    }

    [Fact]
    public void Tempo_changes_are_replaced_with_jumps_and_straight_ramps()
    {
        TempoChange[] changes = [new(16, 120), new(24, 150), new(24, 90), new(40, 90)];
        var editor = MixerSet.Editor(MixerSet.WithMixer());

        editor.ReplaceTempoChanges(changes);

        Assert.Equal(changes, editor.Set.TempoChanges);
        Assert.Equal(120, editor.Set.Tempo);
        Assert.False(editor.Set.HasCurvedTempo);

        var xml = editor.ToXml();

        Assert.Contains($"<FloatEvent Id=\"3\" {StartTime} Value=\"120\" />", xml);
        Assert.Contains("Time=\"24\" Value=\"150\"", xml);
        Assert.Equal(1, Count(xml, "<EnumEvent Id=\"0\" Time=\"-63072000\" Value=\"200\" />"));

        editor.ReplaceTempoChanges([]);

        Assert.Empty(editor.Set.TempoChanges);
        Assert.Equal(120, editor.Set.Tempo);
    }

    [Fact]
    public void The_opening_tempo_and_its_first_event_agree_after_an_edit()
    {
        // The fixture's tempo reads 100 where it was left, and 120 in the automation's opening event.
        var editor = MixerSet.Editor(MixerSet.WithMixer());

        Assert.Contains("<Manual Value=\"100\" />", editor.ToXml());

        editor.ReplaceTempoChanges([new(8, 130)]);

        var xml = editor.ToXml();

        Assert.DoesNotContain("<Manual Value=\"100\" />", xml);
        Assert.Contains("<Manual Value=\"120\" />", xml);
        Assert.Equal(120, editor.Set.Tempo);
    }

    [Fact]
    public void A_tempo_without_automation_gets_its_opening_event_from_the_value_it_holds()
    {
        var xml = SetText.FixtureXml();
        var events = xml.Split("\r\n")
            .Where(l => l.Contains("<FloatEvent Id=\"3\"", StringComparison.Ordinal));
        var bare = xml.Replace(events.Single() + "\r\n", "", StringComparison.Ordinal);
        var editor = MixerSet.Editor(bare);

        Assert.Equal(100, editor.Set.Tempo);

        editor.ReplaceTempoChanges([new(16, 100), new(32, 140)]);

        Assert.Equal(100, editor.Set.Tempo);
        Assert.Equal([new TempoChange(16, 100), new TempoChange(32, 140)], editor.Set.TempoChanges);
        Assert.Contains($"{StartTime} Value=\"100\"", editor.ToXml());
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-4.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void A_tempo_change_must_be_on_a_beat_after_the_start(double beat)
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());
        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() => editor.ReplaceTempoChanges([new(beat, 120)]));
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void A_tempo_list_must_be_in_order_and_inside_Lives_range()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());
        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() =>
            editor.ReplaceTempoChanges([new(16, 120), new(8, 120)])
        );
        Assert.Throws<ArgumentException>(() => editor.ReplaceTempoChanges([new(16, 19.9)]));
        Assert.Throws<ArgumentException>(() => editor.ReplaceTempoChanges([new(16, 999.1)]));
        Assert.Throws<ArgumentNullException>(() => editor.ReplaceTempoChanges(null!));
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void A_set_with_curved_tempo_ramps_is_reported_and_its_changes_are_not_flattened()
    {
        var xml = SetText
            .FixtureXml()
            .Replace(
                "<FloatEvent Id=\"5\" Time=\"32\" Value=\"140.5\" />",
                "<FloatEvent Id=\"5\" Time=\"32\" Value=\"140.5\" CurveControl1X=\"0.25\" CurveControl1Y=\"0\" CurveControl2X=\"0.75\" CurveControl2Y=\"1\" />",
                StringComparison.Ordinal
            );
        var editor = MixerSet.Editor(xml);
        var before = editor.ToXml();

        Assert.True(editor.Set.HasCurvedTempo);

        var error = Assert.Throws<InvalidOperationException>(() =>
            editor.ReplaceTempoChanges(editor.Set.TempoChanges)
        );

        Assert.Contains("curved", error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => editor.ReplaceTempoChanges([]));
        Assert.Equal(before, editor.ToXml());
        Assert.False(editor.IsChanged);
    }

    [Fact]
    public void Time_signature_changes_are_replaced()
    {
        TimeSignature[] changes = [new(3, 4, 8), new(7, 8, 24), new(4, 4, 40)];
        var editor = MixerSet.Editor(MixerSet.WithMixer());
        var opening = editor.Set.TimeSignature;

        editor.ReplaceTimeSignatureChanges(changes);

        Assert.Equal(changes, editor.Set.TimeSignatureChanges);
        Assert.Equal(opening, editor.Set.TimeSignature);
        Assert.Contains(
            "<EnumEvent Id=\"1\" Time=\"8\" Value=\"200\" />",
            editor.ToXml(),
            StringComparison.Ordinal
        );

        editor.ReplaceTimeSignatureChanges([]);

        Assert.Empty(editor.Set.TimeSignatureChanges);
    }

    [Fact]
    public void A_time_signature_list_is_checked_before_anything_is_written()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());
        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() => editor.ReplaceTimeSignatureChanges([new(0, 4, 8)]));
        Assert.Throws<ArgumentException>(() =>
            editor.ReplaceTimeSignatureChanges([new(100, 4, 8)])
        );
        Assert.Throws<ArgumentException>(() => editor.ReplaceTimeSignatureChanges([new(4, 3, 8)]));
        Assert.Throws<ArgumentException>(() => editor.ReplaceTimeSignatureChanges([new(4, 4, 0)]));
        Assert.Throws<ArgumentException>(() =>
            editor.ReplaceTimeSignatureChanges([new(4, 4, 8), new(3, 4, 8)])
        );
        Assert.Throws<ArgumentException>(() =>
            editor.ReplaceTimeSignatureChanges([new(4, 4, 8), new(3, 4, 4)])
        );
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void A_time_signature_can_change_while_a_clip_leads_the_tempo()
    {
        var editor = MixerSet.Editor(MixerSet.WithLeader());

        editor.ReplaceTimeSignatureChanges([new(3, 4, 8)]);

        Assert.Equal([new TimeSignature(3, 4, 8)], editor.Set.TimeSignatureChanges);
    }

    [Fact]
    public void Volume_automation_is_replaced_with_ramps_steps_and_curves()
    {
        var curve = new AutomationCurve(0.25, 0, 0.75, 1);
        var volume = new MixerControl(
            0.5,
            [new(8, 0.5), new(16, 1), new(16, 0.25, curve), new(32, 1.5)]
        );
        var editor = MixerSet.Editor(MixerSet.WithMixer());

        editor.ReplaceVolumeAutomation(11, volume);

        var track = editor.Set.Tracks[1];

        Assert.Equal(volume.Value, track.Volume.Value);
        Assert.Equal(volume.Points, track.Volume.Points);

        var xml = editor.ToXml();

        Assert.Contains("<Manual Value=\"0.5\" />", xml);
        Assert.Contains(
            "CurveControl1X=\"0.25\" CurveControl1Y=\"0\" CurveControl2X=\"0.75\" CurveControl2Y=\"1\"",
            xml
        );
        Assert.Equal(1, Count(xml, "<PointeeId Value=\"311\" />"));
    }

    private static int Count(string text, string part)
    {
        var n = 0;
        var at = 0;

        while ((at = text.IndexOf(part, at, StringComparison.Ordinal)) >= 0)
        {
            n++;
            at += part.Length;
        }

        return n;
    }
}
