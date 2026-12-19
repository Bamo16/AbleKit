using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>Placing clips in the sets of a real library (see <see cref="RealLibrary"/>), in memory: nothing is saved.</summary>
public sealed class ClipPlacementRealLibraryTests
{
    [Fact]
    public void Every_edit_works_in_every_set_and_leaves_clips_that_do_not_overlap()
    {
        var projects = RealLibrary.ProjectsFolder();
        var sets = LiveSetRealLibraryTests.SetsIn(projects);
        Assert.SkipWhen(sets.Count is 0, "The projects folder holds no set.");

        var sample = Path.Combine(Path.GetTempPath(), $"AbleKit-{Guid.NewGuid():n}.wav");

        File.WriteAllBytes(sample, new byte[2048]);

        List<string> wrong = [];
        var done = new Dictionary<string, int>();

        try
        {
            foreach (var path in sets)
            {
                try
                {
                    foreach (var kind in Check(path, sample))
                        done[kind] = done.GetValueOrDefault(kind) + 1;
                }
                catch (Exception ex)
                {
                    wrong.Add(
                        $"{Path.GetRelativePath(projects, path)}: {ex.GetType().Name}: {ex.Message}"
                    );
                }
            }
        }
        finally
        {
            File.Delete(sample);
        }

        Assert.True(wrong.Count is 0, string.Join(Environment.NewLine, wrong));

        foreach (
            var kind in new[]
            {
                "add audio",
                "add midi",
                "duplicate",
                "move run",
                "remove",
                "empty track",
            }
        )
            Assert.True(done.GetValueOrDefault(kind) > 0, $"No set exercised: {kind}");
    }

    private static IEnumerable<string> Check(string path, string sample)
    {
        var original = LiveSetEditor.Open(path);

        // Audio tracks: one with several clips, one with none.
        var busy = original
            .Set.Tracks.Where(t =>
                t.Kind is TrackKind.Audio && !t.AudioClips.Any(c => c.IsTempoLeader)
            )
            .Select(t =>
                (
                    Track: t,
                    Clips: t.AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
                        .OrderBy(c => c.Start)
                        .ToList()
                )
            )
            .FirstOrDefault(t => t.Clips.Count >= 2);

        if (busy.Track is not null)
        {
            var track = busy.Track.Id;
            var first = busy.Clips[0];
            var second = busy.Clips[1];
            var others = original.Set.Tracks.Where(t => t.Id != track).ToList();

            // Added over the middle of the first clip: a split or a trim, and never an overlap.
            var editor = LiveSetEditor.Open(path);
            var middle = (first.Start + first.End) / 2;

            editor.AddAudioClip(track, sample, middle, 44100, 44100);
            ClipInvariants.Hold(editor);
            AssertOthersUnchanged(others, editor.Set, track);

            yield return "add audio";

            // Duplicated onto the second clip, and onto another audio track when there is one.
            editor = LiveSetEditor.Open(path);

            editor.DuplicateClip(track, first.Id, second.Start);
            ClipInvariants.Hold(editor);

            var other = original.Set.Tracks.FirstOrDefault(t =>
                t.Kind is TrackKind.Audio
                && t.Id != track
                && !t.AudioClips.Any(c => c.IsTempoLeader)
            );

            if (other is not null)
            {
                editor.DuplicateClip(track, first.Id, second.Start, other.Id);
                ClipInvariants.Hold(editor);
            }

            yield return "duplicate";

            // The whole run moved along by less than its shortest clip, in one call: no length changes.
            editor = LiveSetEditor.Open(path);

            var by = busy.Clips.Min(c => c.End - c.Start) / 3;
            var result = editor.MoveClips([
                .. busy.Clips.Select(c => new ClipMove(track, c.Id, c.Start + by)),
            ]);
            var after = editor
                .Set.Tracks.Single(t => t.Id == track)
                .AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
                .ToDictionary(c => c.Id);

            Assert.Empty(result.Overwritten);
            Assert.All(
                busy.Clips,
                c => Assert.Equal(c.End - c.Start, after[c.Id].End - after[c.Id].Start, 9)
            );
            ClipInvariants.Hold(editor);

            yield return "move run";

            // Lengthened over the next clip, then the second removed.
            editor = LiveSetEditor.Open(path);

            editor.EditClip(track, first.Id, new() { End = second.End });
            ClipInvariants.Hold(editor);
            editor.RemoveClip(track, first.Id);
            ClipInvariants.Hold(editor);

            yield return "remove";
        }

        // A track with no clips takes a clip and gives it up again.
        var empty = original.Set.Tracks.FirstOrDefault(t =>
            t.Kind is TrackKind.Audio
            && !t.AudioClips.Any(c => c.Location is ClipLocation.Arrangement)
        );

        if (empty is not null)
        {
            var editor = LiveSetEditor.Open(path);
            var added = editor.AddAudioClip(empty.Id, sample, 4, 44100, 44100);

            ClipInvariants.Hold(editor);
            editor.RemoveClip(empty.Id, added.ClipIds[0]);
            ClipInvariants.Hold(editor);

            yield return "empty track";
        }

        var midi = original.Set.Tracks.FirstOrDefault(t => t.Kind is TrackKind.Midi);

        if (midi is not null)
        {
            var editor = LiveSetEditor.Open(path);
            var one = editor.AddMidiClip(midi.Id, 100, 108, "A");

            editor.AddMidiClip(midi.Id, 104, 112, "B");
            editor.DuplicateClip(midi.Id, one.ClipIds[0], 96);
            ClipInvariants.Hold(editor);

            yield return "add midi";
        }
    }

    private static void AssertOthersUnchanged(
        IReadOnlyList<SetTrack> before,
        LiveSet after,
        int edited
    )
    {
        foreach (var track in before)
        {
            var now = after.Tracks.Single(t => t.Id == track.Id);

            Assert.Equal(
                track.AudioClips.Select(c => (c.Id, c.Start, c.End)),
                now.AudioClips.Select(c => (c.Id, c.Start, c.End))
            );
            Assert.Equal(
                track.MidiClips.Select(c => (c.Id, c.Start, c.End)),
                now.MidiClips.Select(c => (c.Id, c.Start, c.End))
            );
        }
    }
}
