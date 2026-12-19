using System.Text.RegularExpressions;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>
/// Editing the sets of a real library (see <see cref="RealLibrary"/>) in memory: the set files are only
/// opened to read, and nothing is saved.
/// </summary>
public sealed partial class LiveSetEditorRealLibraryTests
{
    [GeneratedRegex("<(?:[\\w.]*Target[s.\\d]*|Pointee) Id=\"(\\d+)\"")]
    private static partial Regex PointeeId { get; }

    [GeneratedRegex("<NextPointeeId Value=\"(\\d+)\" />")]
    private static partial Regex NextPointeeId { get; }

    [Fact]
    public void Editing_nothing_gives_back_the_same_xml_and_bytes_in_every_set()
    {
        var projects = RealLibrary.ProjectsFolder();
        var sets = LiveSetRealLibraryTests.SetsIn(projects);
        Assert.SkipWhen(sets.Count is 0, "The projects folder holds no set.");

        var wrong = sets.Where(path =>
            {
                var editor = LiveSetEditor.Open(path);

                return editor.ToXml() != LiveSetRealLibraryTests.RawXml(path)
                    || !editor.ToBytes().AsSpan().SequenceEqual(File.ReadAllBytes(path))
                    || editor.IsChanged;
            })
            .ToList();

        Assert.True(wrong.Count is 0, $"Not identical: {string.Join(", ", wrong)}");
    }

    [Fact]
    public void Edits_change_only_the_expected_lines_read_back_and_keep_pointee_ids_unique()
    {
        var projects = RealLibrary.ProjectsFolder();
        var sets = LiveSetRealLibraryTests.SetsIn(projects);
        Assert.SkipWhen(sets.Count is 0, "The projects folder holds no set.");

        List<string> wrong = [];
        var done = new Dictionary<string, int>();

        foreach (var path in sets)
        {
            var name = Path.GetRelativePath(projects, path);

            try
            {
                foreach (var kind in Check(path))
                    done[kind] = done.GetValueOrDefault(kind) + 1;
            }
            catch (Exception ex)
            {
                wrong.Add($"{name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Assert.True(
            wrong.Count is 0,
            $"{wrong.Count} problems in {sets.Count} sets:\n{string.Join('\n', wrong)}"
        );
        Assert.True(done.GetValueOrDefault("clip") > 0, "No set had a clip to edit.");
        Assert.True(done.GetValueOrDefault("track-add") > 0, "No set took an added track.");
        Assert.True(
            done.GetValueOrDefault("group-move") > 0,
            "No set had a group with two tracks."
        );
    }

    /// <summary>No other arrangement clip on the track starts between the clip's start and <paramref name="end"/>.</summary>
    private static bool HasRoom(SetTrack track, ClipLocation location, double start, double end) =>
        location is not ClipLocation.Arrangement
        || track
            .AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
            .Select(c => c.Start)
            .Concat(
                track
                    .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
                    .Select(c => c.Start)
            )
            .All(c => c <= start || c >= end);

    /// <summary>Makes each kind of edit on a fresh editor of the set and checks it; the kinds that were possible.</summary>
    private static IEnumerable<string> Check(string path)
    {
        var set = LiveSet.Read(path);
        var raw = LiveSetRealLibraryTests.RawXml(path);
        var baseline = PointeesOf(raw);

        Assert.Equal(baseline.Count, baseline.Distinct().Count());

        if (set.Tracks.FirstOrDefault(t => t.AudioClips.Count > 0) is { } owner)
        {
            var clip = owner.AudioClips[0];

            // Name, color, disabled and gain: one line each, and only when the value differs.
            var editor = LiveSetEditor.Open(path);

            editor.EditClip(
                owner.Id,
                clip.Id,
                new()
                {
                    Name = "Edited & <clip>",
                    Color = (clip.Color + 1) % 70,
                    IsDisabled = !clip.IsDisabled,
                    Gain = clip.Gain * 0.75,
                }
            );
            OnlyLines(
                raw,
                editor.ToXml(),
                ["<Name Value=", "<Color Value=", "<Disabled Value=", "<SampleVolume Value="]
            );

            var edited = editor
                .Set.Tracks.Single(t => t.Id == owner.Id)
                .AudioClips.Single(c => c.Id == clip.Id);

            Assert.Equal("Edited & <clip>", edited.Name);
            Assert.Equal((clip.Color + 1) % 70, edited.Color);
            Assert.Equal(!clip.IsDisabled, edited.IsDisabled);
            Assert.Equal(clip.Gain * 0.75, edited.Gain, 12);
            Assert.Equal(clip.Warp.Markers, edited.Warp.Markers);
            Assert.Equal(clip.Warp with { Markers = [] }, edited.Warp with { Markers = [] });

            // Position and loop, when the clip has room to grow: otherwise it overwrites the next one.
            if (HasRoom(owner, clip.Location, clip.Start, clip.End + 4))
            {
                editor = LiveSetEditor.Open(path);
                editor.EditClip(
                    owner.Id,
                    clip.Id,
                    new()
                    {
                        End = clip.End + 4,
                        LoopEnd = clip.LoopEnd + 4,
                        StartOffset = clip.StartOffset,
                    }
                );
                OnlyLines(raw, editor.ToXml(), ["<CurrentEnd Value=", "<LoopEnd Value="]);
                Assert.Equal(
                    clip.End + 4,
                    editor
                        .Set.Tracks.Single(t => t.Id == owner.Id)
                        .AudioClips.Single(c => c.Id == clip.Id)
                        .End
                );
            }

            // The markers, the fades and the crossfade: one line each, and the rest of the clip as read.
            editor = LiveSetEditor.Open(path);
            editor.EditClip(
                owner.Id,
                clip.Id,
                new()
                {
                    OutMarker = clip.OutMarker + 1,
                    HiddenLoopStart = clip.HiddenLoopStart + 1,
                    HiddenLoopEnd = clip.HiddenLoopEnd + 1,
                    FadeInLength = clip.FadeInLength + 0.125,
                    FadeOutLength = clip.FadeOutLength + 0.25,
                    CrossfadeIn = !clip.CrossfadeIn,
                }
            );
            OnlyLines(
                raw,
                editor.ToXml(),
                [
                    "<OutMarker Value=",
                    "<HiddenLoopStart Value=",
                    "<HiddenLoopEnd Value=",
                    "<FadeInLength Value=",
                    "<FadeOutLength Value=",
                    "<CrossfadeInState Value=",
                ]
            );
            var fielded = editor
                .Set.Tracks.Single(t => t.Id == owner.Id)
                .AudioClips.Single(c => c.Id == clip.Id);

            Assert.Equal(clip.Warp.Markers, fielded.Warp.Markers);
            Assert.Equal(
                clip with
                {
                    Warp = fielded.Warp,
                    OutMarker = clip.OutMarker + 1,
                    HiddenLoopStart = clip.HiddenLoopStart + 1,
                    HiddenLoopEnd = clip.HiddenLoopEnd + 1,
                    FadeInLength = clip.FadeInLength + 0.125,
                    FadeOutLength = clip.FadeOutLength + 0.25,
                    CrossfadeIn = !clip.CrossfadeIn,
                },
                fielded
            );

            // The warp: the first marker moved back a hair, every other marker as it was.
            var markers = clip.Warp.Markers.ToList();
            markers[0] = markers[0] with { Seconds = markers[0].Seconds - 0.001 };

            editor = LiveSetEditor.Open(path);
            editor.EditClip(owner.Id, clip.Id, new() { Markers = markers });
            OnlyLines(raw, editor.ToXml(), ["<WarpMarker "]);

            var warp = editor
                .Set.Tracks.Single(t => t.Id == owner.Id)
                .AudioClips.Single(c => c.Id == clip.Id)
                .Warp;

            Assert.Equal(markers, warp.Markers);
            Assert.Equal(clip.Warp with { Markers = [] }, warp with { Markers = [] });

            yield return "clip";
        }

        if (set.Tracks.FirstOrDefault(t => t.MidiClips.Count > 0) is { } midiOwner)
        {
            var clip = midiOwner.MidiClips[0];
            var editor = LiveSetEditor.Open(path);

            if (!HasRoom(midiOwner, clip.Location, clip.Start, clip.End + 1))
                yield break;

            editor.EditMidiClip(
                midiOwner.Id,
                clip.Id,
                new()
                {
                    Name = "Edited & <midi>",
                    Color = (clip.Color + 1) % 70,
                    IsDisabled = !clip.IsDisabled,
                    IsLooped = !clip.IsLooped,
                    LoopEnd = clip.LoopEnd + 1,
                    End = clip.End + 1,
                }
            );
            OnlyLines(
                raw,
                editor.ToXml(),
                [
                    "<Name Value=\"Edited",
                    "<Name Value=\"" + clip.Name,
                    "<Color Value=",
                    "<Disabled Value=",
                    "<LoopOn Value=",
                    "<LoopEnd Value=",
                    "<CurrentEnd Value=",
                ]
            );
            Assert.Equal(
                clip with
                {
                    Name = "Edited & <midi>",
                    Color = (clip.Color + 1) % 70,
                    IsDisabled = !clip.IsDisabled,
                    IsLooped = !clip.IsLooped,
                    LoopEnd = clip.LoopEnd + 1,
                    End = clip.End + 1,
                },
                editor
                    .Set.Tracks.Single(t => t.Id == midiOwner.Id)
                    .MidiClips.Single(c => c.Id == clip.Id)
            );

            yield return "midi clip";
        }

        {
            var editor = LiveSetEditor.Open(path);
            editor.SetTimeSignature(set.TimeSignature.Numerator == 7 ? 5 : 7, 8);
            OnlyLines(raw, editor.ToXml(), ["<Manual Value=", "<EnumEvent "]);
            Assert.Equal(
                (set.TimeSignature.Numerator == 7 ? 5 : 7, 8),
                (editor.Set.TimeSignature.Numerator, editor.Set.TimeSignature.Denominator)
            );
            Assert.Equal(set.TimeSignatureChanges, editor.Set.TimeSignatureChanges);
            Assert.Equal(set.Tempo, editor.Set.Tempo);
        }

        {
            var editor = LiveSetEditor.Open(path);
            var track = set.Tracks[0];

            editor.EditTrack(
                track.Id,
                new() { Delay = new(track.Delay.Value + 7, track.Delay.Unit) }
            );
            OnlyLines(raw, editor.ToXml(), ["<Value Value="]);
            Assert.Equal(
                track.Delay with
                {
                    Value = track.Delay.Value + 7,
                },
                editor.Set.Tracks[0].Delay
            );

            yield return "delay";
        }

        {
            var editor = LiveSetEditor.Open(path);

            if (set.Locators.Count > 0)
            {
                var first = set.Locators[0];

                editor.EditLocator(first.Id, beat: first.Beat + 1, name: "Renamed & <here>");
                OnlyLines(raw, editor.ToXml(), ["<Time Value=", "<Name Value="]);
                Assert.Equal(
                    new SetLocator(first.Id, first.Beat + 1, "Renamed & <here>"),
                    editor.Set.Locators[0]
                );
                Assert.Equal(set.Locators.Skip(1), editor.Set.Locators.Skip(1));

                editor.EditLocator(first.Id, beat: first.Beat, name: first.Name);

                Assert.Equal(raw, editor.ToXml());

                editor.RemoveLocator(first.Id);
                Assert.Equal(set.Locators.Skip(1), editor.Set.Locators);

                yield return "locator";
            }

            editor = LiveSetEditor.Open(path);

            var id = editor.AddLocator(12.5, "Added");

            Assert.Equal(new SetLocator(id, 12.5, "Added"), editor.Set.Locators[^1]);
            Assert.Equal(set.Locators, editor.Set.Locators.Take(set.Locators.Count));
            // Only an empty <Locators /> is opened up to hold the first locator.
            Assert.All(
                LineDiff.Of(raw, editor.ToXml()).Removed,
                line => Assert.Equal("<Locators />", line.Trim())
            );

            yield return "locator-add";
        }

        if (
            set.Tracks.FirstOrDefault(t => t.Kind is TrackKind.Audio or TrackKind.Midi) is
            { } original
        )
        {
            foreach (var withClips in new[] { true, false })
            {
                var editor = LiveSetEditor.Open(path);
                var id = editor.DuplicateTrack(original.Id, withClips);
                var read = editor.Set;
                var copy = read.Tracks.Single(t => t.Id == id);
                var at = read.Tracks.ToList().IndexOf(copy);

                Assert.Equal(set.Tracks.Count + 1, read.Tracks.Count);
                Assert.Equal(original.Id, read.Tracks[at - 1].Id);
                Assert.Equal(
                    original with
                    {
                        Id = id,
                        AudioClips = [],
                        Sends = [],
                        MidiClips = [],
                    },
                    copy with
                    {
                        AudioClips = [],
                        Sends = [],
                        MidiClips = [],
                    }
                );
                Assert.True(original.Sends.SequenceEqual(copy.Sends));
                Assert.Equal(withClips ? original.AudioClips.Count : 0, copy.AudioClips.Count);
                Assert.Equal(withClips ? original.MidiClips.Count : 0, copy.MidiClips.Count);
                Assert.Equal(
                    original.AudioClips.Select(c => c.Id).Take(withClips ? int.MaxValue : 0),
                    copy.AudioClips.Select(c => c.Id)
                );
                Assert.Equal(
                    set.Tracks.Select(t => t.Id),
                    read.Tracks.Where(t => t.Id != id).Select(t => t.Id)
                );

                var xml = editor.ToXml();
                var pointees = PointeesOf(xml);
                var next = int.Parse(NextPointeeId.Match(xml).Groups[1].Value);

                Assert.Equal(pointees.Count, pointees.Distinct().Count());
                Assert.All(
                    pointees,
                    p => Assert.True(p < next, $"pointee id {p} is not below NextPointeeId {next}")
                );

                var (removed, _) = LineDiff.Of(raw, xml);

                Assert.All(
                    removed,
                    line =>
                        Assert.True(
                            line.TrimStart().StartsWith("<NextPointeeId Value=")
                                || line.TrimStart().StartsWith("<HighlightedTrackIndex Value="),
                            $"removed: {line.Trim()}"
                        )
                );
            }

            yield return "duplicate";
        }

        if (
            set.Tracks.FirstOrDefault(t =>
                t.Kind is TrackKind.Audio or TrackKind.Midi && t.GroupId is null
            ) is
            { } plain
        )
        {
            var editor = LiveSetEditor.Open(path);

            editor.RemoveTrack(plain.Id);

            Assert.Equal(
                set.Tracks.Where(t => t.Id != plain.Id).Select(t => t.Id),
                editor.Set.Tracks.Select(t => t.Id)
            );
            Assert.All(
                LineDiff.Of(raw, editor.ToXml()).Added,
                l => Assert.StartsWith("<HighlightedTrackIndex Value=", l.TrimStart())
            );

            yield return "delete";
        }

        foreach (var kind in TrackEdits(path, set, raw))
            yield return kind;
    }

    /// <summary>Every line the edit changed, removed or added, starts with one of <paramref name="starts"/>, and the edit changed some.</summary>
    private static void OnlyLines(string before, string after, string[] starts)
    {
        var (removed, added) = LineDiff.Of(before, after);

        Assert.Equal(removed.Count, added.Count);
        Assert.NotEmpty(added);

        foreach (var line in removed.Concat(added))
            Assert.True(
                starts.Any(s => line.TrimStart().StartsWith(s)),
                $"changed a line that is not expected: {line.Trim()}"
            );
    }

    private static List<int> PointeesOf(string xml) =>
        [.. PointeeId.Matches(xml).Select(m => int.Parse(m.Groups[1].Value))];
}
