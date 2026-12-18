using AbleKit.Sets;
using static AbleKit.Tests.Sets.SetText;

namespace AbleKit.Tests.Sets;

/// <summary>
/// Clips without a <c>Fades</c> element or, for MIDI, a <c>Loop</c>, as an older Live or another tool
/// may write them: they read with defaults, and an edit that needs the missing element is refused.
/// </summary>
public sealed class BareClipTests
{
    /// <summary>The fixture with the second audio clip's fades and the MIDI clip's loop cut out.</summary>
    private static LiveSetEditor Bare()
    {
        var xml = Without(FixtureXml(), "Fades", "<AudioClip Id=\"1\" Time=\"32\">");

        return Edit(Without(xml, "Loop", "<MidiClip Id=\"0\" Time=\"4\">"));
    }

    [Fact]
    public void An_audio_clip_without_fades_reads_with_no_fades_and_no_crossfade()
    {
        var clip = Bare()
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Location: ClipLocation.Arrangement, Id: 1 });

        Assert.Equal(0, clip.FadeInLength);
        Assert.Equal(0, clip.FadeOutLength);
        Assert.False(clip.CrossfadeIn);
    }

    [Fact]
    public void A_midi_clip_without_a_loop_reads_its_loop_from_the_clip_it_has()
    {
        var clip = Bare()
            .Set.Tracks[3]
            .MidiClips.Single(c => c.Location is ClipLocation.Arrangement);

        Assert.Equal(0, clip.LoopStart);
        Assert.Equal(clip.End - clip.Start, clip.LoopEnd);
        Assert.Equal(0, clip.StartOffset);
        Assert.False(clip.IsLooped);
    }

    [Fact]
    public void The_clips_that_do_have_them_read_as_before()
    {
        var bare = Bare().Set;
        var whole = Fixture().Set;

        // The warp holds a list, which records compare by reference.
        Assert.Equal(
            whole.Tracks[1].AudioClips[0] with
            {
                Warp = bare.Tracks[1].AudioClips[0].Warp,
            },
            bare.Tracks[1].AudioClips[0]
        );
        Assert.Equal(
            whole.Tracks[1].AudioClips[0].Warp.Markers,
            bare.Tracks[1].AudioClips[0].Warp.Markers
        );
        Assert.Equal(whole.Tracks[3].MidiClips[1], bare.Tracks[3].MidiClips[1]);
    }

    [Fact]
    public void Editing_a_fade_of_a_clip_without_fades_is_refused_and_changes_nothing()
    {
        var editor = Bare();
        var before = editor.ToXml();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            editor.EditClip(11, 1, new() { FadeInLength = 1 })
        );

        Assert.Contains("<Fades>", ex.Message);
        Assert.Throws<InvalidOperationException>(() =>
            editor.EditClip(11, 1, new() { CrossfadeIn = true })
        );
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void Other_edits_of_a_clip_without_fades_still_work()
    {
        var editor = Bare();

        editor.EditClip(11, 1, new() { Name = "Renamed", Gain = 0.25 });

        var clip = editor
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Location: ClipLocation.Arrangement, Id: 1 });

        Assert.Equal("Renamed", clip.Name);
        Assert.Equal(0.25, clip.Gain);
    }

    [Fact]
    public void Editing_the_loop_of_a_midi_clip_without_one_is_refused_and_changes_nothing()
    {
        var editor = Bare();
        var before = editor.ToXml();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            editor.EditMidiClip(13, 0, new() { IsLooped = true })
        );

        Assert.Contains("<Loop>", ex.Message);
        Assert.Throws<InvalidOperationException>(() =>
            editor.EditMidiClip(13, 0, new() { LoopEnd = 2 })
        );
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void Other_edits_of_a_midi_clip_without_a_loop_still_work()
    {
        var editor = Bare();

        editor.EditMidiClip(
            13,
            0,
            new()
            {
                Name = "Moved",
                Start = 8,
                End = 12,
            }
        );

        var clip = editor
            .Set.Tracks[3]
            .MidiClips.Single(c => c.Location is ClipLocation.Arrangement);

        Assert.Equal(("Moved", 8d, 12d), (clip.Name, clip.Start, clip.End));
    }
}
