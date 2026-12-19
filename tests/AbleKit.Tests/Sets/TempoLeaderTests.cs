using AbleKit.Analysis;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>
/// While a clip leads the set's tempo, the edits that would stop its tempo curve fitting are refused and
/// change nothing. The fixture has clip 0 of track 11 lead (<see cref="MixerSet.WithLeader"/>); clip 1 of
/// the same track starts at beat 32.
/// </summary>
public sealed class TempoLeaderTests
{
    private static readonly string NoFile = Path.Combine(
        Path.GetTempPath(),
        "AbleKit-no-such-file.wav"
    );

    [Fact]
    public void The_set_reports_which_clip_leads_the_tempo()
    {
        var set = MixerSet.Editor(MixerSet.WithLeader()).Set;

        Assert.Equal(new ClipReference(11, 0), set.TempoLeader);
        Assert.True(set.Tracks[1].AudioClips[0].IsTempoLeader);
        Assert.False(set.Tracks[1].AudioClips[1].IsTempoLeader);
    }

    [Fact]
    public void A_set_whose_clips_lead_nothing_reports_none()
    {
        var set = MixerSet.Editor(MixerSet.WithMixer()).Set;

        Assert.Null(set.TempoLeader);
        Assert.DoesNotContain(set.Tracks.SelectMany(t => t.AudioClips), c => c.IsTempoLeader);
    }

    [Fact]
    public void Tempo_edits_are_refused_while_a_clip_leads()
    {
        Refused(e => e.SetTempo(130));
        Refused(e => e.ReplaceTempoChanges([new(16, 130)]));
        Refused(e => e.ReplaceTempoChanges(e.Set.TempoChanges));
    }

    [Fact]
    public void Tempo_edits_are_allowed_when_no_clip_leads()
    {
        var editor = MixerSet.Editor(MixerSet.WithMixer());

        editor.SetTempo(130);
        editor.ReplaceTempoChanges([new(16, 130)]);

        Assert.Equal(130, editor.Set.Tempo);
    }

    [Fact]
    public void Moving_resizing_looping_or_rewarping_the_Leader_is_refused()
    {
        Refused(e => e.EditClip(11, 0, new() { Start = 9 }));
        Refused(e => e.EditClip(11, 0, new() { End = 12 }));
        Refused(e => e.EditClip(11, 0, new() { LoopStart = 1 }));
        Refused(e => e.EditClip(11, 0, new() { LoopEnd = 3 }));
        Refused(e => e.EditClip(11, 0, new() { StartOffset = 1 }));
        Refused(e => e.EditClip(11, 0, new() { IsLooped = true }));
        Refused(e => e.EditClip(11, 0, new() { IsDisabled = true }));
        Refused(e => e.EditClip(11, 0, new() { OutMarker = 3 }));
        Refused(e => e.EditClip(11, 0, new() { HiddenLoopStart = 1 }));
        Refused(e => e.EditClip(11, 0, new() { HiddenLoopEnd = 3 }));
        Refused(e => e.EditClip(11, 0, new() { IsWarped = false }));
        Refused(e => e.EditClip(11, 0, new() { WarpMode = WarpMode.Complex }));
        Refused(e => e.EditClip(11, 0, new() { Markers = [new(0, 0), new(1, 2)] }));
        Refused(e => e.MoveClip(11, 0, 100));
        Refused(e => e.MoveClip(11, 0, 100, 12));
        Refused(e => e.MoveClips([new(11, 1, 100), new(11, 0, 200)]));
        Refused(e => e.RemoveClip(11, 0));
        Refused(e => e.RemoveTrack(11));
        Refused(e => e.ReplaceClipSample(11, 0, NoFile, 44100, 44100));
    }

    [Fact]
    public void Putting_a_clip_over_the_Leader_is_refused()
    {
        // Clip 1 of track 11 starts at beat 32; the Leader starts at 8.
        Refused(e => e.MoveClip(11, 1, 8));
        Refused(e => e.MoveClips([new(11, 1, 8)]));
        Refused(e => e.DuplicateClip(11, 1, 8));
        Refused(e => e.EditClip(11, 1, new() { Start = 8 }));
        Refused(e => e.EditClip(11, 1, new() { Start = 20, End = 100 }));
        Refused(e => e.DuplicateClip(11, 0, 8));
    }

    [Fact]
    public void Edits_that_leave_the_Leader_as_it_is_go_through()
    {
        var editor = MixerSet.Editor(MixerSet.WithLeader());

        editor.EditClip(
            11,
            0,
            new()
            {
                Name = "Led",
                Color = 9,
                Gain = 0.5,
                PitchCoarse = 2,
            }
        );
        editor.MoveClip(11, 1, 200);
        editor.EditTrack(11, new() { Name = "Led track" });
        editor.ReplaceTimeSignatureChanges([new(3, 4, 8)]);
        editor.ReplaceVolumeAutomation(11, new(1, [new(8, 0.5)]));
        editor.AddLocator(4, "Here");

        var clip = editor
            .Set.Tracks[1]
            .AudioClips.Single(c => c.Id is 0 && c.Location is ClipLocation.Arrangement);

        Assert.Equal(("Led", 9, 0.5, 2), (clip.Name, clip.Color, clip.Gain, clip.PitchCoarse));
        Assert.Equal(new ClipReference(11, 0), editor.Set.TempoLeader);
    }

    [Fact]
    public void A_copy_of_the_Leader_is_not_a_Leader()
    {
        var editor = MixerSet.Editor(MixerSet.WithLeader());

        var copy = editor.DuplicateClip(11, 0, 100).ClipIds.Single();
        var clips = editor.Set.Tracks[1].AudioClips;

        Assert.Equal(new ClipReference(11, 0), editor.Set.TempoLeader);
        Assert.Single(clips, c => c.IsTempoLeader);
        Assert.False(clips.Single(c => c.Id == copy).IsTempoLeader);
    }

    [Fact]
    public void A_copy_of_a_track_with_the_Leader_has_no_Leader()
    {
        var editor = MixerSet.Editor(MixerSet.WithLeader());

        var copy = editor.DuplicateTrack(11, withClips: true);
        var set = editor.Set;

        Assert.Equal(new ClipReference(11, 0), set.TempoLeader);
        Assert.Single(set.Tracks.SelectMany(t => t.AudioClips), c => c.IsTempoLeader);
        Assert.Equal(
            set.Tracks[1].AudioClips.Count,
            set.Tracks.Single(t => t.Id == copy).AudioClips.Count
        );
        Assert.DoesNotContain(
            set.Tracks.Single(t => t.Id == copy).AudioClips,
            c => c.IsTempoLeader
        );
    }

    private static void Refused(Action<LiveSetEditor> edit)
    {
        var editor = MixerSet.Editor(MixerSet.WithLeader());
        var before = editor.ToXml();

        var error = Assert.Throws<InvalidOperationException>(() => edit(editor));

        Assert.Contains("leads the set's tempo", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, editor.ToXml());
        Assert.False(editor.IsChanged);
    }
}
