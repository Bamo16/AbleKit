using System.Text.RegularExpressions;
using AbleKit.Analysis;
using AbleKit.Sets;
using static AbleKit.Tests.Sets.SetText;

namespace AbleKit.Tests.Sets;

/// <summary>
/// Adding, duplicating, moving and removing clips in <c>set-small.als</c>: its audio track 11 has a
/// warped, looped clip at 8 to 24 and an unwarped, disabled one at 32 to 40 (tempo 120, 140.5 from beat
/// 32), audio track 12 has none, and MIDI track 13 has one at 4 to 8.
/// </summary>
public sealed partial class ClipPlacementTests : IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        "AbleKit.Tests",
        Guid.NewGuid().ToString("n")
    );

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);

        GC.SuppressFinalize(this);
    }

    // --- Adding

    [Fact]
    public void An_audio_clip_goes_onto_a_track_with_no_clips_made_from_the_file()
    {
        var editor = Fixture();
        var before = editor.ToXml();
        var file = Sample("Kick.wav");

        // 10 seconds at 120 BPM is 20 beats.
        var result = editor.AddAudioClip(12, file, 4, 44100, 441000);

        var clip = Assert.Single(editor.Set.Tracks[2].AudioClips);

        Assert.Equal([0], result.ClipIds);
        Assert.Empty(result.Overwritten);
        Assert.Equal(("Kick", 4d, 24d), (clip.Name, clip.Start, clip.End));
        Assert.Equal(file.Replace('\\', '/'), clip.SamplePath);

        // Unwarped, as long as the file, at unity gain, with Live's own pair of markers.
        Assert.False(clip.Warp.IsWarped);
        Assert.False(clip.IsLooped);
        Assert.Equal(
            (0d, 10d, 0d, 10d),
            (clip.LoopStart, clip.LoopEnd, clip.StartOffset, clip.OutMarker)
        );
        Assert.Equal(1, clip.Gain);
        Assert.Equal((0, 0d), (clip.PitchCoarse, clip.PitchFine));
        Assert.Equal(
            [new WarpMarker(0, 0, 0), new WarpMarker(0.015625, 0.03125, 1)],
            clip.Warp.Markers
        );
        Assert.Equal((0d, 0d, false), (clip.FadeInLength, clip.FadeOutLength, clip.CrossfadeIn));

        var xml = editor.ToXml();

        Assert.Contains($"<OriginalFileSize Value=\"{new FileInfo(file).Length}\" />", xml);
        Assert.Contains($"<OriginalCrc Value=\"{LiveSetEditor.Crc16(file)}\" />", xml);
        Assert.Contains("<DefaultDuration Value=\"441000\" />", xml);
        Assert.Contains("<DefaultSampleRate Value=\"44100\" />", xml);

        // Only the empty track's <Events /> changed.
        var (removed, added) = LineDiff.Of(before, xml);

        Assert.Equal(["<Events />"], removed.Select(l => l.Trim()));
        Assert.Equal("<Events>", added[0].Trim());
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void An_audio_clip_uses_the_warp_and_clip_settings_of_the_saved_default_clip()
    {
        var file = Sample("Break.wav");
        var markers = new List<WarpMarker>
        {
            new(0, 0, 0),
            new(2, 4, 1),
            new(2.015625, 4.03125, 2),
        };

        SavedAnalysis(
                saved: true,
                new()
                {
                    LoopStart = 1,
                    LoopEnd = 5,
                    SampleOffset = 0,
                    OutMarker = 5,
                    HiddenLoopStart = 1,
                    HiddenLoopEnd = 5,
                    LoopOn = false,
                    SampleVolume = 0.5f,
                    PitchCoarse = 2,
                    Color = ClipColor.At(2, 3),
                },
                new()
                {
                    IsWarped = true,
                    Markers = markers,
                    Mode = WarpMode.Beats,
                }
            )
            .Write(file + ".asd");

        var editor = Fixture();

        editor.AddAudioClip(12, file, 16, 44100, 441000);

        var clip = Assert.Single(editor.Set.Tracks[2].AudioClips);

        Assert.True(clip.Warp.IsWarped);
        Assert.Equal(WarpMode.Beats, clip.Warp.Mode);
        Assert.Equal(markers, clip.Warp.Markers);
        Assert.Equal((16d, 20d), (clip.Start, clip.End));
        Assert.Equal((1d, 5d, false), (clip.LoopStart, clip.LoopEnd, clip.IsLooped));
        Assert.Equal(0.5, clip.Gain);
        Assert.Equal(2, clip.PitchCoarse);
        Assert.Equal(ClipColor.At(2, 3).Index, clip.Color);
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void An_analysis_file_without_a_saved_default_clip_is_ignored_as_live_ignores_it()
    {
        var file = Sample("Break.wav");

        SavedAnalysis(
                saved: false,
                new() { LoopStart = 1, LoopEnd = 5 },
                new() { IsWarped = true, Markers = [new(0, 0, 0), new(2, 4, 1)] }
            )
            .Write(file + ".asd");

        var editor = Fixture();

        editor.AddAudioClip(12, file, 0, 44100, 88200);

        var clip = Assert.Single(editor.Set.Tracks[2].AudioClips);

        Assert.False(clip.Warp.IsWarped);
        Assert.Equal((0d, 2d), (clip.LoopStart, clip.LoopEnd));
        Assert.Equal((0d, 4d), (clip.Start, clip.End));
    }

    [Fact]
    public void A_clip_from_a_set_on_disk_gets_a_path_relative_to_the_set()
    {
        Directory.CreateDirectory(_folder);

        var set = Path.Combine(_folder, "Song.als");

        File.Copy(FixturePath, set);

        var inside = Sample(Path.Combine("Samples", "Kick.wav"));
        var outside = Path.Combine(
            Path.GetDirectoryName(_folder)!,
            "Elsewhere-" + Guid.NewGuid().ToString("n") + ".wav"
        );

        File.WriteAllBytes(outside, new byte[64]);

        try
        {
            var editor = LiveSetEditor.Open(set);

            editor.AddAudioClip(12, inside, 0, 44100, 44100);
            editor.AddAudioClip(12, outside, 8, 44100, 44100);

            var xml = editor.ToXml();

            // The folder holds no "Ableton Project Info", so it is not a project: Live finds a type 1 path.
            Assert.Matches(
                "<RelativePathType Value=\"1\" />\\s*<RelativePath Value=\"Samples/Kick.wav\" />",
                xml
            );
            Assert.Matches(
                $"<RelativePathType Value=\"1\" />\\s*<RelativePath Value=\"../{Regex.Escape(Path.GetFileName(outside))}\" />",
                xml
            );

            // In a project folder a sample inside it gets type 3, as Live writes.
            Directory.CreateDirectory(Path.Combine(_folder, "Ableton Project Info"));

            var project = LiveSetEditor.Open(set);

            project.AddAudioClip(12, inside, 0, 44100, 44100);

            Assert.Matches(
                "<RelativePathType Value=\"3\" />\\s*<RelativePath Value=\"Samples/Kick.wav\" />",
                project.ToXml()
            );

            // Opened from bytes there is no folder to be relative to.
            var loose = Edit(FixtureXml());

            loose.AddAudioClip(12, inside, 0, 44100, 44100);

            Assert.Matches(
                "<RelativePathType Value=\"0\" />\\s*<RelativePath Value=\"\" />",
                loose.ToXml()
            );
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public void A_midi_clip_is_added_empty_and_looping_with_its_name_and_the_tracks_color()
    {
        var editor = Fixture();
        var before = editor
            .Set.Tracks[3]
            .MidiClips.Single(c => c.Location is ClipLocation.Arrangement);

        var result = editor.AddMidiClip(13, 16, 24, "Pad & Strings");

        var clips = editor
            .Set.Tracks[3]
            .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
            .ToList();

        Assert.Equal([1], result.ClipIds);
        Assert.Empty(result.Overwritten);
        Assert.Equal(2, clips.Count);
        Assert.Equal(before, clips[0]);

        var added = clips[1];

        Assert.Equal(
            ("Pad & Strings", 7, 16d, 24d),
            (added.Name, added.Color, added.Start, added.End)
        );
        Assert.Equal(
            (0d, 8d, 0d, true, false),
            (added.LoopStart, added.LoopEnd, added.StartOffset, added.IsLooped, added.IsDisabled)
        );
        Assert.Contains("<KeyTracks />", editor.ToXml());
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void Adding_refuses_what_cannot_be_added_and_changes_nothing()
    {
        var editor = Fixture();
        var before = editor.ToXml();
        var file = Sample("Kick.wav");

        Assert.Throws<ArgumentException>(() => editor.AddMidiClip(11, 0, 4, "x"));
        Assert.Throws<ArgumentException>(() => editor.AddAudioClip(13, file, 0, 44100, 100));
        Assert.Throws<ArgumentException>(() => editor.AddMidiClip(13, 4, 4, "x"));
        Assert.Throws<ArgumentException>(() => editor.AddMidiClip(13, 0, double.NaN, "x"));
        Assert.Throws<ArgumentException>(() => editor.AddMidiClip(13, 0, 4, "line\nbreak"));
        Assert.Throws<KeyNotFoundException>(() => editor.AddMidiClip(99, 0, 4, "x"));
        Assert.Throws<InvalidOperationException>(() => editor.AddMidiClip(10, 0, 4, "x"));
        Assert.Throws<InvalidOperationException>(() => editor.AddMidiClip(14, 0, 4, "x"));
        Assert.Throws<FileNotFoundException>(() =>
            editor.AddAudioClip(12, file + ".missing", 0, 44100, 100)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.AddAudioClip(12, file, 0, 0, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            editor.AddAudioClip(12, file, 0, 44100, 0)
        );
        Assert.Equal(before, editor.ToXml());
        Assert.False(editor.IsChanged);
    }

    // --- Overwriting a MIDI clip at 4 to 8 (loop 0 to 4, on)

    [Theory]
    [InlineData(2, 6)] // its start
    [InlineData(6, 10)] // its end
    [InlineData(5, 6)] // the middle: a split
    [InlineData(4, 6)] // the same start
    [InlineData(6, 8)] // the same end
    public void A_midi_clip_landing_on_another_leaves_what_is_left_playing_what_it_played(
        double start,
        double end
    )
    {
        var editor = Fixture();
        var before = ClipInvariants.Midi(editor.Set);

        editor.AddMidiClip(13, start, end, "New");

        ClipInvariants.Preserved(before, ClipInvariants.Midi(editor.Set), (13, start, end));
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void A_midi_clip_trimmed_at_its_start_starts_further_into_its_loop()
    {
        var editor = Fixture();
        var result = editor.AddMidiClip(13, 2, 6, "New");

        var kept = editor
            .Set.Tracks[3]
            .MidiClips.Single(c => c is { Id: 0, Location: ClipLocation.Arrangement });
        var cut = Assert.Single(result.Overwritten);

        Assert.Equal(
            (6d, 8d, 0d, 4d, 2d),
            (kept.Start, kept.End, kept.LoopStart, kept.LoopEnd, kept.StartOffset)
        );
        Assert.Equal(
            (OverwriteKind.Trimmed, 0, 4d, 8d),
            (cut.Kind, cut.ClipId, cut.OldStart, cut.OldEnd)
        );
        Assert.Empty(cut.NewClipIds);
    }

    [Fact]
    public void A_midi_clip_trimmed_at_its_end_ends_sooner_and_plays_on_as_before()
    {
        var editor = Fixture();
        var result = editor.AddMidiClip(13, 6, 10, "New");

        var kept = editor
            .Set.Tracks[3]
            .MidiClips.Single(c => c is { Id: 0, Location: ClipLocation.Arrangement });

        Assert.Equal(
            (4d, 6d, 0d, 4d, 0d),
            (kept.Start, kept.End, kept.LoopStart, kept.LoopEnd, kept.StartOffset)
        );
        Assert.Equal(OverwriteKind.Trimmed, result.Overwritten.Single().Kind);
    }

    [Fact]
    public void A_midi_clip_landing_inside_another_splits_it_in_two_and_the_notes_go_with_both()
    {
        var editor = Fixture();
        var result = editor.AddMidiClip(13, 5, 6, "New");

        var all = editor
            .Set.Tracks[3]
            .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
            .OrderBy(c => c.Start)
            .ToList();
        var cut = Assert.Single(result.Overwritten);

        Assert.Equal(
            [(0, 4d, 5d, 0d), (1, 5d, 6d, 0d), (2, 6d, 8d, 2d)],
            all.Select(c => (c.Id, c.Start, c.End, c.StartOffset))
        );
        Assert.Equal((OverwriteKind.Split, 0), (cut.Kind, cut.ClipId));
        Assert.Equal([2], cut.NewClipIds);
        Assert.Equal("Chords", all[2].Name);

        // The clip's one note is in each piece, and the session clip's is where it was.
        Assert.Equal(3, Regex.Count(editor.ToXml(), "<MidiNoteEvent "));
    }

    [Fact]
    public void A_midi_clip_covering_another_whole_removes_it_and_clips_that_only_touch_are_left_alone()
    {
        var covering = Fixture();
        var result = covering.AddMidiClip(13, 3, 9, "Cover");

        var gone = Assert.Single(result.Overwritten);

        Assert.Equal((OverwriteKind.Removed, 0), (gone.Kind, gone.ClipId));
        Assert.Empty(gone.NewClipIds);
        Assert.Equal(
            ["Cover"],
            covering
                .Set.Tracks[3]
                .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
                .Select(c => c.Name)
        );

        var touching = Fixture();

        Assert.Empty(touching.AddMidiClip(13, 0, 4, "Before").Overwritten);
        Assert.Empty(touching.AddMidiClip(13, 8, 12, "After").Overwritten);
        Assert.Equal(
            [(0d, 4d), (4d, 8d), (8d, 12d)],
            touching
                .Set.Tracks[3]
                .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
                .Select(c => (c.Start, c.End))
        );
        ClipInvariants.Hold(touching);
        ClipInvariants.Hold(covering);
    }

    // --- Overwriting audio clips: they play the same sample positions at the same beats

    [Fact]
    public void A_looped_warped_clip_cut_at_its_start_or_split_plays_what_it_played()
    {
        var file = Sample("Kick.wav");

        // 5 seconds at 120 BPM is 10 beats, from 4 to 14: the clip at 8 to 24 now starts 6 beats later.
        var trimmed = Fixture();
        var before = ClipInvariants.Audio(trimmed.Set);

        var result = trimmed.AddAudioClip(11, file, 4, 44100, 220500);
        var kept = trimmed
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Id: 0, Location: ClipLocation.Arrangement });

        Assert.Equal((14d, 24d), (kept.Start, kept.End));
        Assert.Equal(
            (2d, 6d, 3d, true),
            (kept.LoopStart, kept.LoopEnd, kept.StartOffset, kept.IsLooped)
        );
        Assert.Equal(
            (OverwriteKind.Trimmed, 0),
            (result.Overwritten.Single().Kind, result.Overwritten.Single().ClipId)
        );
        ClipInvariants.Preserved(before, ClipInvariants.Audio(trimmed.Set), (11, 4, 14));
        ClipInvariants.Hold(trimmed);

        // 2 seconds from beat 12: the clip is split, and its second piece starts 8 beats further in.
        var split = Fixture();
        var result2 = split.AddAudioClip(11, file, 12, 44100, 88200);
        var pieces = split
            .Set.Tracks[1]
            .AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
            .OrderBy(c => c.Start)
            .ToList();

        Assert.Equal(
            [(0, 8d, 12d), (2, 12d, 16d), (3, 16d, 24d), (1, 32d, 40d)],
            pieces.Select(c => (c.Id, c.Start, c.End))
        );
        Assert.Equal(1, pieces[2].StartOffset);
        Assert.Equal(OverwriteKind.Split, result2.Overwritten.Single().Kind);
        Assert.Equal([3], result2.Overwritten.Single().NewClipIds);
        ClipInvariants.Preserved(before, ClipInvariants.Audio(split.Set), (11, 12, 16));
        ClipInvariants.Hold(split);
    }

    [Fact]
    public void A_warped_clip_with_loop_off_starts_later_in_its_sample_when_cut_at_its_start()
    {
        var editor = Fixture();

        editor.EditClip(
            11,
            0,
            new()
            {
                IsLooped = false,
                LoopStart = 2,
                LoopEnd = 22,
                StartOffset = 0,
            }
        );

        var before = ClipInvariants.Audio(editor.Set);

        editor.AddAudioClip(11, Sample("Kick.wav"), 4, 44100, 220500);

        var kept = editor
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Id: 0, Location: ClipLocation.Arrangement });

        Assert.Equal((14d, 24d, 8d, 22d), (kept.Start, kept.End, kept.LoopStart, kept.LoopEnd));
        ClipInvariants.Preserved(before, ClipInvariants.Audio(editor.Set), (11, 4, 14));
    }

    [Fact]
    public void An_unwarped_clip_cut_at_its_start_moves_on_in_seconds_at_the_sets_tempo()
    {
        var editor = Fixture();
        var before = ClipInvariants.Audio(editor.Set);

        // 2 seconds from beat 30: 1 second to beat 32 at 120, then 1 second at 140.5 BPM.
        var result = editor.AddAudioClip(11, Sample("Kick.wav"), 30, 44100, 88200);
        var added = editor.Set.Tracks[1].AudioClips.Single(c => c.Id == result.ClipIds[0]);
        var kept = editor
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Id: 1, Location: ClipLocation.Arrangement });

        Assert.Equal(32 + 140.5 / 60, added.End, 9);
        Assert.Equal(added.End, kept.Start, 9);
        Assert.Equal(40, kept.End);
        Assert.Equal(17, kept.LoopStart, 9);
        Assert.Equal(24, kept.LoopEnd);
        ClipInvariants.Preserved(before, ClipInvariants.Audio(editor.Set), (11, 30, added.End));
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void The_new_edge_of_a_cut_clip_has_no_fade_and_the_other_edge_keeps_its_fade()
    {
        var file = Sample("Kick.wav");

        // The clip at 8 to 24 fades in over 0.25 beats and out over 1.
        var tail = Fixture();

        tail.AddAudioClip(11, file, 20, 44100, 44100);

        var head = tail
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Id: 0, Location: ClipLocation.Arrangement });

        Assert.Equal(
            (8d, 20d, 0.25, 0d),
            (head.Start, head.End, head.FadeInLength, head.FadeOutLength)
        );

        var front = Fixture();

        front.AddAudioClip(11, file, 4, 44100, 220500);

        var rest = front
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Id: 0, Location: ClipLocation.Arrangement });

        Assert.Equal(
            (14d, 24d, 0d, 1d),
            (rest.Start, rest.End, rest.FadeInLength, rest.FadeOutLength)
        );

        var split = Fixture();

        split.AddAudioClip(11, file, 12, 44100, 88200);

        var pieces = split
            .Set.Tracks[1]
            .AudioClips.Where(c => c is { Id: 0 or 3, Location: ClipLocation.Arrangement })
            .OrderBy(c => c.Id)
            .ToList();

        Assert.Equal((0.25, 0d), (pieces[0].FadeInLength, pieces[0].FadeOutLength));
        Assert.Equal((0d, 1d), (pieces[1].FadeInLength, pieces[1].FadeOutLength));
    }

    [Fact]
    public void A_crossfade_survives_only_between_the_same_clips_while_they_touch()
    {
        static bool Crossfades(LiveSetEditor editor) =>
            editor
                .Set.Tracks[1]
                .AudioClips.Single(c => c is { Id: 1, Location: ClipLocation.Arrangement })
                .CrossfadeIn;

        var file = Sample("Kick.wav");

        Assert.True(Crossfades(Touching()));

        // A clip landing in the middle of the one before splits it, and the crossfade stays with its tail.
        var split = Touching();

        split.AddAudioClip(11, file, 12, 44100, 44100);

        Assert.True(Crossfades(split));

        // A clip landing on the end of the one before is another clip: the crossfade goes.
        var other = Touching();

        other.AddAudioClip(11, file, 20, 44100, 88200);

        Assert.False(Crossfades(other));

        // Removing the clip before it, or moving that one away, switches it off too.
        var removed = Touching();

        removed.RemoveClip(11, 0);

        Assert.False(Crossfades(removed));

        var moved = Touching();

        moved.MoveClip(11, 0, 100);

        Assert.False(Crossfades(moved));

        // Moving the clip itself off the one it crossfades into does too, unless the call sets it.
        var away = Touching();

        away.EditClip(11, 1, new() { Start = 30, End = 38 });

        Assert.False(Crossfades(away));

        var kept = Touching();

        kept.EditClip(
            11,
            1,
            new()
            {
                Start = 30,
                End = 38,
                CrossfadeIn = true,
            }
        );

        Assert.True(Crossfades(kept));

        // The two move together and still touch.
        var together = Touching();

        together.MoveClips([new(11, 0, 50), new(11, 1, 66)]);

        Assert.True(Crossfades(together));

        // A flag the clip had with no clip before it is left alone by edits elsewhere on the track.
        var apart = Fixture();

        apart.AddAudioClip(11, file, 60, 44100, 44100);

        Assert.True(Crossfades(apart));
    }

    // --- Duplicating

    [Fact]
    public void A_duplicate_has_its_own_id_and_targets_keeps_its_fades_and_drops_its_crossfade()
    {
        var editor = Touching();

        var result = editor.DuplicateClip(11, 1, 60);

        var copy = editor.Set.Tracks[1].AudioClips.Single(c => c.Id == result.ClipIds[0]);

        Assert.Equal([2], result.ClipIds);
        Assert.Empty(result.Overwritten);
        Assert.Equal(("Tail", 60d), (copy.Name, copy.Start));
        // Unwarped: its 4 seconds, 8 beats at 120, are longer at the 140.5 BPM it lands in.
        Assert.Equal(60 + (4 * 140.5 / 60), copy.End, 9);
        Assert.Equal((16d, 20d, false), (copy.LoopStart, copy.LoopEnd, copy.IsLooped));
        Assert.False(copy.CrossfadeIn);
        Assert.Equal("C:/Samples/Pad & Strings.wav", copy.SamplePath);

        // Its modulation target is a new one, from NextPointeeId.
        var xml = editor.ToXml();

        Assert.Contains("<NextPointeeId Value=\"501\" />", xml);
        Assert.Contains("<VolumeModulationTarget Id=\"500\">", xml);
        Assert.Contains("<VolumeModulationTarget Id=\"401\">", xml);
        ClipInvariants.Hold(editor);

        var fades = Fixture();

        fades.DuplicateClip(11, 0, 40);

        var withFades = fades
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Name: "Loop & Chop", Start: 40 });

        Assert.Equal((0.25, 1d), (withFades.FadeInLength, withFades.FadeOutLength));
    }

    [Fact]
    public void A_duplicate_on_another_track_drops_its_envelopes_and_one_on_its_own_keeps_them()
    {
        var editor = Edit(WithEnvelope(FixtureXml()));

        editor.DuplicateClip(11, 0, 50);
        editor.DuplicateClip(11, 0, 0, toTrackId: 12);

        // The original and the copy on its own track keep the envelope; the copy on track 12 has none.
        Assert.Equal(2, Regex.Count(editor.ToXml(), "<ClipEnvelope Id=\"0\">"));

        var copy = Assert.Single(editor.Set.Tracks[2].AudioClips);

        Assert.Equal(("Loop & Chop", 0d, 16d), (copy.Name, copy.Start, copy.End));
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void A_duplicate_landing_on_clips_overwrites_them_and_cannot_go_to_another_kind_of_track()
    {
        var editor = Fixture();

        // 30 to 46 covers the clip at 32 to 40.
        var result = editor.DuplicateClip(11, 0, 30);

        Assert.Equal(
            (OverwriteKind.Removed, 1),
            (result.Overwritten.Single().Kind, result.Overwritten.Single().ClipId)
        );

        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() => editor.DuplicateClip(11, 0, 0, toTrackId: 13));
        Assert.Throws<ArgumentException>(() => editor.DuplicateClip(13, 0, 0, toTrackId: 11));
        Assert.Throws<KeyNotFoundException>(() => editor.DuplicateClip(11, 9, 0));
        Assert.Throws<ArgumentException>(() =>
            editor.DuplicateClip(11, 0, double.PositiveInfinity)
        );
        Assert.Throws<InvalidOperationException>(() =>
            editor.DuplicateClip(11, 0, 0, toTrackId: 14)
        );
        Assert.Equal(before, editor.ToXml());

        // On its own track a copy lands on the original too.
        var midi = Fixture();

        midi.DuplicateClip(13, 0, 6);

        Assert.Equal(
            [(4d, 6d, 0), (6d, 10d, 1)],
            midi.Set.Tracks[3]
                .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
                .OrderBy(c => c.Start)
                .Select(c => (c.Start, c.End, c.Id))
        );
        ClipInvariants.Hold(midi);
    }

    // --- Moving

    [Fact]
    public void A_clip_moves_to_another_beat_and_another_track_keeping_its_length_and_what_it_plays()
    {
        var editor = Edit(WithEnvelope(FixtureXml()));
        var original = editor
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Id: 0, Location: ClipLocation.Arrangement });

        var result = editor.MoveClip(11, 0, 100, toTrackId: 12);

        var moved = Assert.Single(editor.Set.Tracks[2].AudioClips);

        Assert.Equal([0], result.ClipIds);
        Assert.Equal((100d, 116d), (moved.Start, moved.End));
        Assert.Equal(original with { Start = 100, End = 116, Warp = moved.Warp }, moved);
        Assert.Equal(original.Warp.Markers, moved.Warp.Markers);
        Assert.DoesNotContain(
            editor.Set.Tracks[1].AudioClips,
            c => c is { Id: 0, Location: ClipLocation.Arrangement, Start: 8 }
        );
        Assert.Contains("<AudioClip Id=\"0\" Time=\"100\">", editor.ToXml());

        // Its envelope was the first track's, and is gone; the clip's own targets move with it.
        Assert.DoesNotContain("<ClipEnvelope", editor.ToXml());
        Assert.Contains("<VolumeModulationTarget Id=\"400\">", editor.ToXml());
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void A_clip_moved_to_a_track_that_has_its_id_gets_the_next_free_one()
    {
        var editor = Fixture();

        editor.DuplicateClip(11, 0, 0, toTrackId: 12);

        var result = editor.MoveClip(11, 0, 100, toTrackId: 12);

        Assert.Equal([1], result.ClipIds);
        Assert.Equal(
            [(0, 0d), (1, 100d)],
            editor.Set.Tracks[2].AudioClips.Select(c => (c.Id, c.Start))
        );
        Assert.Contains("<AudioClip Id=\"1\" Time=\"100\">", editor.ToXml());
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void A_moved_clip_overwrites_what_it_lands_on_and_is_gone_from_the_place_it_left()
    {
        var editor = Fixture();
        var before = ClipInvariants.Audio(editor.Set);

        // The clip at 32 to 40 lands on the end of the one at 8 to 24. It is unwarped, so the seconds
        // of its 8 beats at 140.5 BPM are fewer beats at 120.
        var end = 20 + (8 * 60 / 140.5 * 2);
        var result = editor.MoveClip(11, 1, 20);

        var cut = Assert.Single(result.Overwritten);

        Assert.Equal(
            (OverwriteKind.Trimmed, 0, 8d, 24d),
            (cut.Kind, cut.ClipId, cut.OldStart, cut.OldEnd)
        );
        var placed = editor
            .Set.Tracks[1]
            .AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
            .OrderBy(c => c.Start)
            .ToList();
        Assert.Equal(
            [(0, 8d, 20d), (1, 20d, Math.Round(end, 9))],
            placed.Select(c => (c.Id, c.Start, Math.Round(c.End, 9)))
        );

        var after = ClipInvariants.Audio(editor.Set);

        Assert.All(
            before.Where(b => b.Key.Beat < 20 && b.Key.Track == 11),
            b => Assert.Equal(b.Value, after[b.Key])
        );
        ClipInvariants.Hold(editor);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    [InlineData(-1.5)]
    [InlineData(0.25)]
    public void A_run_of_touching_clips_moves_along_in_one_call_without_changing_a_length(double by)
    {
        var editor = Run();
        var clips = Arrangement(editor);
        var lengths = clips.Select(c => c.End - c.Start).ToList();

        var result = editor.MoveClips([.. clips.Select(c => new ClipMove(13, c.Id, c.Start + by))]);

        var after = Arrangement(editor);

        Assert.Empty(result.Overwritten);
        Assert.Equal(clips.Select(c => c.Id), result.ClipIds);
        Assert.Equal(lengths, after.Select(c => c.End - c.Start));
        Assert.Equal(clips.Select(c => c.Start + by), after.Select(c => c.Start));
        ClipInvariants.Hold(editor);

        // One at a time, a clip moved along eats the start of the next, which is why there is one call.
        if (by > 0)
            Assert.NotEmpty(Run().MoveClip(13, 0, 4 + by).Overwritten);
    }

    [Fact]
    public void Moved_clips_that_would_overlap_each_other_or_are_asked_for_twice_are_refused()
    {
        var editor = Run();
        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() => editor.MoveClips([new(13, 0, 40), new(13, 1, 42)]));
        Assert.Throws<ArgumentException>(() => editor.MoveClips([new(13, 0, 40), new(13, 0, 60)]));
        Assert.Throws<KeyNotFoundException>(() =>
            editor.MoveClips([new(13, 0, 40), new(13, 77, 60)])
        );
        Assert.Throws<ArgumentException>(() => editor.MoveClips([new(13, 0, 40, 11)]));
        Assert.Throws<ArgumentException>(() => editor.MoveClips([new(13, 0, double.NaN)]));
        Assert.Equal(before, editor.ToXml());
        Assert.Empty(editor.MoveClips([]).ClipIds);
    }

    [Fact]
    public void Clips_moved_together_may_swap_places_and_land_where_another_one_was()
    {
        var swapped = Run();
        var swap = swapped.MoveClips([new(13, 0, 8), new(13, 1, 4)]);

        Assert.Empty(swap.Overwritten);
        Assert.Equal(
            [(1, 4d, 8d), (0, 8d, 12d), (2, 12d, 16d), (3, 16d, 20d)],
            Arrangement(swapped).OrderBy(c => c.Start).Select(c => (c.Id, c.Start, c.End))
        );

        var onward = Run();

        onward.MoveClips([new(13, 0, 8), new(13, 1, 20)]);

        Assert.Equal(
            [(0, 8d, 12d), (2, 12d, 16d), (3, 16d, 20d), (1, 20d, 24d)],
            Arrangement(onward).OrderBy(c => c.Start).Select(c => (c.Id, c.Start, c.End))
        );
        ClipInvariants.Hold(swapped);
        ClipInvariants.Hold(onward);
    }

    // --- Editing placement through EditClip and EditMidiClip

    [Fact]
    public void Lengthening_or_moving_a_clip_with_EditClip_overwrites_what_it_lands_on()
    {
        var editor = Fixture();
        var before = ClipInvariants.Audio(editor.Set);

        // 8 to 36 runs over the first 4 beats of the unwarped clip at 32 to 40.
        var result = editor.EditClip(11, 0, new() { End = 36 });

        var cut = Assert.Single(result.Overwritten);
        var kept = editor
            .Set.Tracks[1]
            .AudioClips.Single(c => c is { Id: 1, Location: ClipLocation.Arrangement });

        Assert.Equal([0], result.ClipIds);
        Assert.Equal(
            (OverwriteKind.Trimmed, 1, 32d, 40d),
            (cut.Kind, cut.ClipId, cut.OldStart, cut.OldEnd)
        );
        Assert.Equal((36d, 40d), (kept.Start, kept.End));
        Assert.Equal(16 + 4 * 60 / 140.5, kept.LoopStart, 9);
        ClipInvariants.Preserved(before, ClipInvariants.Audio(editor.Set), (11, 24, 36));
        ClipInvariants.Hold(editor);

        var covering = Fixture();
        var removed = covering.EditClip(11, 0, new() { Start = 26, End = 42 });

        Assert.Equal(
            (OverwriteKind.Removed, 1),
            (removed.Overwritten.Single().Kind, removed.Overwritten.Single().ClipId)
        );
        Assert.Contains("<AudioClip Id=\"0\" Time=\"26\">", covering.ToXml());
        ClipInvariants.Hold(covering);
    }

    [Fact]
    public void Lengthening_a_midi_clip_removes_the_clips_it_covers_and_trims_the_one_it_ends_in()
    {
        var editor = Run();

        var result = editor.EditMidiClip(13, 0, new() { End = 14 });

        Assert.Equal(
            [(1, OverwriteKind.Removed), (2, OverwriteKind.Trimmed)],
            result.Overwritten.Select(o => (o.ClipId, o.Kind))
        );
        Assert.Equal(
            [(0, 4d, 14d, 0d), (2, 14d, 16d, 2d), (3, 16d, 20d, 0d)],
            Arrangement(editor).Select(c => (c.Id, c.Start, c.End, c.StartOffset))
        );
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void An_edit_that_leaves_a_clips_place_alone_overwrites_nothing_and_touches_no_other_clip()
    {
        var editor = Fixture();
        var before = editor.ToXml();

        Assert.Empty(
            editor
                .EditClip(
                    11,
                    0,
                    new()
                    {
                        Name = "Renamed",
                        Start = 8,
                        End = 24,
                    }
                )
                .Overwritten
        );

        var clip1 = before.Substring(
            before.IndexOf("<AudioClip Id=\"1\" Time=\"32\">", StringComparison.Ordinal),
            200
        );

        Assert.Contains(clip1, editor.ToXml());
        Assert.Equal("Renamed", editor.Set.Tracks[1].AudioClips[0].Name);
        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Start = 30, End = 20 })
        );
        Assert.Throws<ArgumentException>(() => editor.EditMidiClip(13, 0, new() { End = 2 }));
    }

    [Fact]
    public void A_clip_with_no_loop_cannot_have_its_start_cut_and_nothing_changes()
    {
        var editor = Edit(Without(FixtureXml(), "Loop", "<MidiClip Id=\"0\" Time=\"4\">"));
        var before = editor.ToXml();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            editor.AddMidiClip(13, 2, 6, "New")
        );

        Assert.Contains("<Loop>", ex.Message);
        Assert.Equal(before, editor.ToXml());

        // Its end can be cut: that changes nothing it plays.
        editor.AddMidiClip(13, 6, 10, "New");

        Assert.Equal(
            (4d, 6d),
            (editor.Set.Tracks[3].MidiClips[0].Start, editor.Set.Tracks[3].MidiClips[0].End)
        );
    }

    // --- Removing

    [Fact]
    public void A_removed_clip_is_gone_and_a_track_left_with_none_has_empty_events()
    {
        var editor = Fixture();

        editor.RemoveClip(13, 0);

        Assert.DoesNotContain(
            editor.Set.Tracks[3].MidiClips,
            c => c.Location is ClipLocation.Arrangement
        );
        Assert.Contains(editor.Set.Tracks[3].MidiClips, c => c.Location is ClipLocation.Session);

        var (_, added) = LineDiff.Of(FixtureXml(), editor.ToXml());

        Assert.Contains(added, l => l.Trim() == "<Events />");
        Assert.Throws<KeyNotFoundException>(() => editor.RemoveClip(13, 0));
        Assert.Throws<KeyNotFoundException>(() => editor.RemoveClip(99, 0));
        Assert.Throws<InvalidOperationException>(() => editor.RemoveClip(10, 0));
        ClipInvariants.Hold(editor);
    }

    // --- Properties of any edit

    [Fact]
    public void Clips_nobody_touched_are_written_back_as_the_very_lines_they_were()
    {
        var before = FixtureXml();
        var editor = Fixture();

        editor.AddAudioClip(11, Sample("Kick.wav"), 26, 44100, 44100);

        var first = before.IndexOf("<AudioClip Id=\"0\" Time=\"8\">", StringComparison.Ordinal);
        var end =
            before.IndexOf("</AudioClip>", first, StringComparison.Ordinal) + "</AudioClip>".Length;

        Assert.Contains(before[first..end], editor.ToXml());
    }

    [Fact]
    public void A_set_with_lf_line_endings_gets_lf_in_the_clips_added_to_it()
    {
        var editor = Edit(FixtureXml().Replace("\r\n", "\n"));

        editor.AddMidiClip(13, 16, 20, "Pad");
        editor.AddAudioClip(12, Sample("Kick.wav"), 0, 44100, 44100);
        editor.DuplicateClip(11, 0, 50);
        editor.AddMidiClip(13, 5, 6, "Split");

        ClipInvariants.Hold(editor);
        Assert.DoesNotContain("\r", editor.ToXml());
    }

    [Fact]
    public void A_set_with_crlf_line_endings_gets_crlf_in_the_clips_added_to_it()
    {
        var editor = Fixture();

        editor.AddMidiClip(13, 16, 20, "Pad");
        editor.AddAudioClip(12, Sample("Kick.wav"), 0, 44100, 44100);
        editor.DuplicateClip(11, 0, 50);
        editor.AddMidiClip(13, 5, 6, "Split");

        ClipInvariants.Hold(editor);
        Assert.Contains("\r\n", editor.ToXml());
    }

    [Fact]
    public void Any_run_of_edits_leaves_a_set_that_reads_with_no_overlap_and_unique_ids()
    {
        var random = new Random(61);
        var editor = Fixture();
        var file = Sample("Kick.wav");
        var applied = 0;
        int[] audioTracks = [11, 12];

        List<SetAudioClip> Audio(int track) =>
            [
                .. editor
                    .Set.Tracks.Single(t => t.Id == track)
                    .AudioClips.Where(c => c.Location is ClipLocation.Arrangement),
            ];

        List<SetMidiClip> Midi() =>
            [
                .. editor
                    .Set.Tracks.Single(t => t.Id == 13)
                    .MidiClips.Where(c => c.Location is ClipLocation.Arrangement),
            ];

        for (var i = 0; i < 400; i++)
        {
            var before = editor.ToXml();
            var beat = random.Next(0, 80) / 2.0;
            var track = audioTracks[random.Next(2)];
            var audio = Audio(track);
            var midi = Midi();

            try
            {
                switch (random.Next(10))
                {
                    case 0:
                        editor.AddMidiClip(13, beat, beat + random.Next(1, 12) / 2.0, "m");

                        break;
                    case 1:
                        editor.AddAudioClip(track, file, beat, 44100, 44100 * random.Next(1, 8));

                        break;
                    case 2 when audio.Count > 0:
                        editor.DuplicateClip(
                            track,
                            audio[random.Next(audio.Count)].Id,
                            beat,
                            audioTracks[random.Next(2)]
                        );

                        break;
                    case 3 when midi.Count > 0:
                        editor.DuplicateClip(13, midi[random.Next(midi.Count)].Id, beat);

                        break;
                    case 4 when midi.Count > 0:
                        editor.MoveClips([
                            .. midi.Take(random.Next(1, midi.Count + 1))
                                .Select(c => new ClipMove(
                                    13,
                                    c.Id,
                                    c.Start + random.Next(-6, 7) / 2.0
                                )),
                        ]);

                        break;
                    case 5 when audio.Count > 0:
                        editor.MoveClips([
                            .. audio
                                .Take(random.Next(1, audio.Count + 1))
                                .Select(c => new ClipMove(
                                    track,
                                    c.Id,
                                    c.Start + random.Next(-6, 7) / 2.0,
                                    audioTracks[random.Next(2)]
                                )),
                        ]);

                        break;
                    case 6 when midi.Count > 0:
                        editor.RemoveClip(13, midi[random.Next(midi.Count)].Id);

                        break;
                    case 7 when audio.Count > 0:
                        editor.RemoveClip(track, audio[random.Next(audio.Count)].Id);

                        break;
                    case 8 when midi.Count > 0:
                        var m = midi[random.Next(midi.Count)];

                        editor.EditMidiClip(
                            13,
                            m.Id,
                            new() { End = m.End + random.Next(0, 10) / 2.0 }
                        );

                        break;
                    case 9 when audio.Count > 0:
                        var a = audio[random.Next(audio.Count)];

                        editor.EditClip(
                            track,
                            a.Id,
                            new()
                            {
                                Start = a.Start + random.Next(-4, 5) / 2.0,
                                End = a.End + random.Next(0, 10) / 2.0,
                            }
                        );

                        break;
                    default:
                        continue;
                }

                applied++;
            }
            catch (Exception ex)
                when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                // A refused edit changes nothing.
                Assert.Equal(before, editor.ToXml());
            }

            ClipInvariants.Hold(editor);
        }

        Assert.True(applied > 150, $"only {applied} of 400 edits were possible");
    }

    // --- Helpers

    /// <summary>The fixture with the unwarped clip moved to 24 to 32, crossfading into the warped one that ends at 24.</summary>
    private static LiveSetEditor Touching()
    {
        var editor = Fixture();

        editor.EditClip(
            11,
            1,
            new()
            {
                Start = 24,
                End = 32,
                CrossfadeIn = true,
            }
        );

        return editor;
    }

    /// <summary>The fixture's MIDI track with three more clips after its own, each 4 beats long and touching the one before: 4, 8, 12 and 16 to 20, with ids 0 to 3.</summary>
    private static LiveSetEditor Run()
    {
        var editor = Fixture();

        editor.AddMidiClip(13, 8, 12, "B");
        editor.AddMidiClip(13, 12, 16, "C");
        editor.AddMidiClip(13, 16, 20, "D");

        return editor;
    }

    private static List<SetMidiClip> Arrangement(LiveSetEditor editor) =>
        [
            .. editor
                .Set.Tracks[3]
                .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
                .OrderBy(c => c.Id),
        ];

    /// <summary>The XML with an envelope in the first clip that has Disabled off, which is the warped clip of track 11.</summary>
    private static string WithEnvelope(string xml) =>
        xml.Insert(
            xml.IndexOf("<Disabled Value=\"false\" />", StringComparison.Ordinal),
            "<Envelopes>\r\n<Envelopes>\r\n<ClipEnvelope Id=\"0\">\r\n<EnvelopeTarget>\r\n<PointeeId Value=\"311\" />\r\n</EnvelopeTarget>\r\n</ClipEnvelope>\r\n</Envelopes>\r\n</Envelopes>\r\n"
        );

    /// <summary>A file in the test's folder, with contents that differ by name.</summary>
    private string Sample(string name)
    {
        var path = Path.Combine(_folder, name);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(
            path,
            [.. Enumerable.Range(0, 20000).Select(i => (byte)(i * 7 + name.Length))]
        );

        return path;
    }

    private static AnalysisFile SavedAnalysis(bool saved, Clip clip, Warp warp) =>
        AnalysisFile.Read(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "sidecar-clicks.asd")
        ) with
        {
            IsDefaultClipSaved = saved,
            Clip = clip,
            Warp = warp,
        };
}
