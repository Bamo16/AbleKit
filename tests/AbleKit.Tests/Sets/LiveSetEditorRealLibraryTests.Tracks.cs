using System.Text.RegularExpressions;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

public sealed partial class LiveSetEditorRealLibraryTests
{
    /// <summary>
    /// Adds audio and MIDI tracks at the start, at the end and in a group, and takes tracks out of,
    /// into and within a group, on a fresh editor each time; the kinds of edit the set allowed.
    /// </summary>
    private static IEnumerable<string> TrackEdits(string path, LiveSet set, string raw)
    {
        var returns = set.Tracks.Count(t => t.Kind is TrackKind.Return);
        var scenes = Regex
            .Matches(
                Regex.Match(raw, "<Scenes>.*?</Scenes>", RegexOptions.Singleline).Value,
                "<Scene Id="
            )
            .Count;
        var regular = set.Tracks.Count(t => t.Kind is not TrackKind.Return);

        // What Live wrote for a track the set already has is what an added one must match.
        if (
            set.Tracks.FirstOrDefault(t => t.Kind is TrackKind.Audio or TrackKind.Midi) is
            { } sample
        )
        {
            var block = Block(raw, sample.Id);

            Assert.Equal(returns, Regex.Matches(block, "<TrackSendHolder Id=").Count);
            Assert.Equal(2 * scenes, Regex.Matches(block, "<ClipSlot Id=").Count);
        }

        foreach (var (kind, index) in new[] { (TrackKind.Audio, 0), (TrackKind.Midi, regular) })
        {
            var editor = LiveSetEditor.Open(path);
            var id = editor.AddTrack(kind, index, "New & <track>", 5);
            var read = editor.Set;

            Assert.Equal(set.Tracks.Count + 1, read.Tracks.Count);
            Assert.Equal(id, read.Tracks[index].Id);
            Assert.Equal(
                (kind, "New & <track>", 5, true),
                (
                    read.Tracks[index].Kind,
                    read.Tracks[index].Name,
                    read.Tracks[index].Color,
                    read.Tracks[index].IsOn
                )
            );
            Assert.Null(read.Tracks[index].GroupId);
            Assert.Equal(
                set.Tracks.Select(t => t.Id),
                read.Tracks.Where(t => t.Id != id).Select(t => t.Id)
            );

            var xml = editor.ToXml();
            var added = Block(xml, id);

            Assert.Equal(returns, Regex.Matches(added, "<TrackSendHolder Id=").Count);
            Assert.Equal(2 * scenes, Regex.Matches(added, "<ClipSlot Id=").Count);
            Sound(raw, xml, set, read);
            Only(raw, xml, removed: ["<NextPointeeId Value=", "<HighlightedTrackIndex Value="]);
        }

        if (set.Tracks.FirstOrDefault(t => t.Kind is TrackKind.Group) is { } group)
        {
            var editor = LiveSetEditor.Open(path);
            var at = set.Tracks.ToList().FindIndex(t => t.Id == group.Id) + 1;
            var id = editor.AddTrack(TrackKind.Audio, at, groupId: group.Id);

            Assert.Equal(group.Id, editor.Set.Tracks[at].GroupId);
            Assert.Contains("AudioOut/GroupTrack", Block(editor.ToXml(), id));
            Sound(raw, editor.ToXml(), set, editor.Set);
        }

        yield return "track-add";

        // A group with two plain tracks directly in it: one goes, comes out and goes back in.
        var tracks = set.Tracks.ToList();
        var home = tracks.FirstOrDefault(g =>
            g.Kind is TrackKind.Group
            && tracks.Count(t => t.GroupId == g.Id) >= 2
            && tracks.Count(t => t.GroupId == g.Id && t.Kind is TrackKind.Audio or TrackKind.Midi)
                >= 1
        );

        if (home is null)
            yield break;

        var member = tracks.First(t =>
            t.GroupId == home.Id && t.Kind is TrackKind.Audio or TrackKind.Midi
        );
        var first = tracks.FindIndex(t => t.Id == home.Id);
        var without = tracks.Where(t => t.Id != member.Id).ToList();

        // Within the group.
        var within = LiveSetEditor.Open(path);
        within.MoveTrack(member.Id, first + 1, home.Id);

        Assert.Equal(home.Id, within.Set.Tracks.Single(t => t.Id == member.Id).GroupId);
        Sound(raw, within.ToXml(), set, within.Set);

        // Out of it, to just after the group, and back in at its end.
        var outside = LiveSetEditor.Open(path);
        var after = without.FindLastIndex(t => Within(without, t, home.Id)) + 1;

        outside.MoveTrack(member.Id, after);

        var moved = outside.Set.Tracks.Single(t => t.Id == member.Id);

        Assert.Equal(home.GroupId, moved.GroupId);
        Sound(raw, outside.ToXml(), set, outside.Set);

        var round = LiveSetEditor.Open(path);

        round.MoveTrack(member.Id, after);
        round.MoveTrack(member.Id, after - 1, home.Id);

        Assert.Equal(home.Id, round.Set.Tracks.Single(t => t.Id == member.Id).GroupId);
        Sound(raw, round.ToXml(), set, round.Set);

        // The track's own lines are all that change: its group id, its routing, and the highlight.
        Only(
            raw,
            outside.ToXml(),
            removed:
            [
                "<HighlightedTrackIndex Value=",
                "<TrackGroupId Value=",
                "<Target Value=\"AudioOut/",
                "<UpperDisplayString Value=",
            ],
            added:
            [
                "<HighlightedTrackIndex Value=",
                "<TrackGroupId Value=",
                "<Target Value=\"AudioOut/",
                "<UpperDisplayString Value=",
            ]
        );

        // Taking one out of the group altogether.
        var gone = LiveSetEditor.Open(path);

        gone.RemoveTrack(member.Id);

        Assert.Equal(without.Select(t => t.Id), gone.Set.Tracks.Select(t => t.Id));
        Together(gone.Set);

        yield return "group-move";
    }

    private static bool Within(List<SetTrack> tracks, SetTrack track, int group)
    {
        for (var up = track.GroupId; up is { } id; up = tracks.First(t => t.Id == id).GroupId)
            if (id == group)
                return true;

        return false;
    }

    private static void Together(LiveSet set)
    {
        var tracks = set.Tracks.ToList();

        for (var i = 0; i < tracks.Count; i++)
            if (tracks[i].Kind is TrackKind.Group)
            {
                var members = tracks
                    .Select((t, at) => (t, at))
                    .Where(p => Within(tracks, p.t, tracks[i].Id))
                    .Select(p => p.at)
                    .ToList();

                Assert.Equal(Enumerable.Range(i + 1, members.Count), members);
            }
    }

    /// <summary>The set reads back with the same tracks and groups together, no pointee id repeats and NextPointeeId is above them all.</summary>
    private static void Sound(string raw, string xml, LiveSet before, LiveSet after)
    {
        Together(after);
        var pointees = PointeesOf(xml);
        var next = int.Parse(NextPointeeId.Match(xml).Groups[1].Value);

        Assert.Equal(pointees.Count, pointees.Distinct().Count());
        Assert.All(
            pointees,
            p => Assert.True(p < next, $"pointee id {p} is not below NextPointeeId {next}")
        );
        Assert.Equal(
            raw.Contains("\r\n", StringComparison.Ordinal),
            xml.Contains("\r\n", StringComparison.Ordinal)
        );
    }

    private static string Block(string xml, int id)
    {
        var start = Regex.Match(xml, $"<(?:Audio|Midi)Track Id=\"{id}\"").Index;
        var end = Regex.Match(xml[start..], "</(?:Audio|Midi)Track>").Index;

        return xml[start..(start + end)];
    }

    /// <summary>The lines of the edit that the text lost and gained, as sets of lines (a move shows no change), start with the given prefixes.</summary>
    private static void Only(string before, string after, string[] removed, string[]? added = null)
    {
        var a = before
            .Split('\n')
            .Select(l => l.Trim())
            .GroupBy(l => l)
            .ToDictionary(g => g.Key, g => g.Count());
        var b = after
            .Split('\n')
            .Select(l => l.Trim())
            .GroupBy(l => l)
            .ToDictionary(g => g.Key, g => g.Count());
        var lost = a.Where(p => b.GetValueOrDefault(p.Key) < p.Value).Select(p => p.Key);
        var gained = b.Where(p => a.GetValueOrDefault(p.Key) < p.Value).Select(p => p.Key);

        Assert.All(lost, l => Assert.True(removed.Any(l.StartsWith), $"lost a line: {l}"));

        if (added is not null)
            Assert.All(gained, l => Assert.True(added.Any(l.StartsWith), $"gained a line: {l}"));
    }
}
