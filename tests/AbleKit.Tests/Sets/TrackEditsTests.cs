using System.Text.RegularExpressions;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>
/// Adding tracks, and moving and removing the tracks of groups (#7), on the fixture set and on sets cut
/// from it: no tracks, several returns and scenes, nested groups.
/// </summary>
public sealed partial class TrackEditsTests
{
    [GeneratedRegex("""<PointeeId Value="(\d+)" />""")]
    private static partial Regex PointeeReference { get; }

    [GeneratedRegex("<(?:[\\w.]*Target[s.\\d]*|Pointee) Id=\"(\\d+)\"")]
    private static partial Regex Pointee { get; }

    // The fixture tracks are 10 (group), 11 and 12 (in it), 13 (MIDI), 14 (return); the file has CRLF.
    private static string Fixture => SetText.FixtureXml();

    private static LiveSetEditor Open(string xml) => SetText.Edit(xml);

    /// <summary>The fixture with the audio output each Live track has: the main output, or the group for those in one.</summary>
    private static string WithRouting(string xml) =>
        TrackBlock()
            .Replace(
                xml,
                m =>
                {
                    var group = Regex
                        .Match(m.Value, """<TrackGroupId Value="(-?\d+)" />""")
                        .Groups[1]
                        .Value;
                    var (target, shown) = group is "-1"
                        ? ("Main", "Main")
                        : ("GroupTrack", "Group");

                    return m.Value.Replace(
                        "<DeviceChain>",
                        "<DeviceChain>\r\n\t\t\t\t\t<AudioOutputRouting>\r\n"
                            + $"\t\t\t\t\t\t<Target Value=\"AudioOut/{target}\" />\r\n"
                            + $"\t\t\t\t\t\t<UpperDisplayString Value=\"{shown}\" />\r\n"
                            + "\t\t\t\t\t\t<LowerDisplayString Value=\"\" />\r\n"
                            + "\t\t\t\t\t</AudioOutputRouting>",
                        StringComparison.Ordinal
                    );
                },
                count: 4
            );

    [GeneratedRegex(
        """\t\t\t<(?:AudioTrack|MidiTrack) Id="\d+".*?\r\n\t\t\t</(?:AudioTrack|MidiTrack)>""",
        RegexOptions.Singleline
    )]
    private static partial Regex TrackBlock();

    /// <summary>No tracks at all.</summary>
    private static string NoTracks(string xml) =>
        Regex.Replace(xml, @"<Tracks>.*?</Tracks>", "<Tracks />", RegexOptions.Singleline);

    /// <summary>The fixture's return track repeated until there are <paramref name="count"/> of them.</summary>
    private static string WithReturns(string xml, int count)
    {
        var block = Regex
            .Match(
                xml,
                @"\t\t\t<ReturnTrack Id=""14"".*?</ReturnTrack>\r\n",
                RegexOptions.Singleline
            )
            .Value;
        var many = string.Concat(
            Enumerable
                .Range(0, count)
                .Select(i =>
                    Renumber(
                        block.Replace("Id=\"14\"", $"Id=\"{14 + i}\"", StringComparison.Ordinal),
                        i
                    )
                )
        );

        return xml.Replace(block, many, StringComparison.Ordinal)
            .Replace(
                "<NextPointeeId Value=\"500\" />",
                $"<NextPointeeId Value=\"{500 + (1000 * count)}\" />",
                StringComparison.Ordinal
            );
    }

    /// <summary>The block's pointee ids moved up by 1000 for each copy, so that no two copies share one.</summary>
    private static string Renumber(string block, int copy) =>
        copy is 0
            ? block
            : PointeeReference.Replace(
                Regex.Replace(
                    block,
                    "(Target|Pointee) Id=\"(\\d+)\"",
                    m =>
                        $"{m.Groups[1].Value} Id=\"{int.Parse(m.Groups[2].Value) + (1000 * copy)}\""
                ),
                m => $"<PointeeId Value=\"{int.Parse(m.Groups[1].Value) + (1000 * copy)}\" />"
            );

    private static string WithScenes(string xml, int count) =>
        Regex.Replace(
            xml,
            @"<Scenes>.*?</Scenes>|<Scenes />",
            count is 0
                ? "<Scenes />"
                : "<Scenes>\r\n"
                    + string.Concat(
                        Enumerable
                            .Range(0, count)
                            .Select(i =>
                                $"\t\t\t<Scene Id=\"{i}\">\r\n\t\t\t\t<Tempo Value=\"-1\" />\r\n\t\t\t</Scene>\r\n"
                            )
                    )
                    + "\t\t</Scenes>",
            RegexOptions.Singleline
        );

    /// <summary>The fixture with a group (id 20) inside group 10, holding track 11: 10 { 20 { 11 }, 12 }, 13, 14.</summary>
    private static string Nested(string xml)
    {
        var group = Regex
            .Match(xml, @"\t\t\t<GroupTrack Id=""10"".*?</GroupTrack>\r\n", RegexOptions.Singleline)
            .Value;
        var inner = Renumber(group.Replace("Id=\"10\"", "Id=\"20\"", StringComparison.Ordinal), 1)
            .Replace(
                "<TrackGroupId Value=\"-1\" />",
                "<TrackGroupId Value=\"10\" />",
                StringComparison.Ordinal
            )
            .Replace("Value=\"Group A\"", "Value=\"Inner\"", StringComparison.Ordinal);

        return Inner(xml, group, inner);
    }

    private static string Inner(string xml, string group, string inner)
    {
        // Track 11 moves under the inner group; track 12 stays directly in 10.
        var text = xml.Replace(group, group + inner, StringComparison.Ordinal)
            .Replace(
                "<NextPointeeId Value=\"500\" />",
                "<NextPointeeId Value=\"2000\" />",
                StringComparison.Ordinal
            );
        var at = text.IndexOf("<AudioTrack Id=\"11\"", StringComparison.Ordinal);
        var end = text.IndexOf("</AudioTrack>", at, StringComparison.Ordinal);

        return text[..at]
            + text[at..end]
                .Replace(
                    "<TrackGroupId Value=\"10\" />",
                    "<TrackGroupId Value=\"20\" />",
                    StringComparison.Ordinal
                )
            + text[end..];
    }

    /// <summary>The tracks of the set, as <c>id[group]</c> in the order they are written.</summary>
    private static string Order(LiveSetEditor editor) =>
        string.Join(
            ' ',
            editor.Set.Tracks.Select(t => t.GroupId is { } g ? $"{t.Id}[{g}]" : $"{t.Id}")
        );

    /// <summary>Every group's tracks, at any depth, come straight after the group, with none of anything else among them.</summary>
    private static void Together(LiveSet set)
    {
        var tracks = set.Tracks.ToList();

        for (var i = 0; i < tracks.Count; i++)
        {
            if (tracks[i].Kind is not TrackKind.Group)
                continue;

            var members = tracks
                .Where(t => Within(tracks, t, tracks[i].Id))
                .Select(t => tracks.IndexOf(t))
                .ToList();

            Assert.Equal(Enumerable.Range(i + 1, members.Count), members);
        }

        var returns = tracks.FindIndex(t => t.Kind is TrackKind.Return);

        Assert.True(returns < 0 || tracks.Skip(returns).All(t => t.Kind is TrackKind.Return));
    }

    private static bool Within(List<SetTrack> tracks, SetTrack track, int group)
    {
        for (var up = track.GroupId; up is { } id; up = tracks.First(t => t.Id == id).GroupId)
            if (id == group)
                return true;

        return false;
    }

    private static string Block(string xml, int id)
    {
        var start = xml.IndexOf($"<AudioTrack Id=\"{id}\"", StringComparison.Ordinal);

        if (start < 0)
            start = xml.IndexOf($"<MidiTrack Id=\"{id}\"", StringComparison.Ordinal);

        return xml[
            start..xml.IndexOf(
                "Track>",
                xml.IndexOf("</", start, StringComparison.Ordinal),
                StringComparison.Ordinal
            )
        ];
    }

    private static void Sound(LiveSetEditor editor, string before)
    {
        ClipInvariants.Hold(editor);
        Together(editor.Set);

        var was = Pointee
            .Matches(before)
            .Select(m => m.Groups[1].Value)
            .GroupBy(x => x)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);
        var now = Pointee
            .Matches(editor.ToXml())
            .Select(m => m.Groups[1].Value)
            .GroupBy(x => x)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

        Assert.Empty(now.Except(was));
    }

    [Fact]
    public void An_audio_track_is_added_with_a_new_id_and_the_set_reads_back()
    {
        var editor = Open(Fixture);
        var before = editor.ToXml();
        var id = editor.AddTrack(TrackKind.Audio, 3);

        Assert.Equal(15, id);
        Assert.Equal("10 11[10] 12[10] 15 13 14", Order(editor));
        Assert.Equal(TrackKind.Audio, editor.Set.Tracks[3].Kind);
        Assert.Equal("3-Audio", editor.Set.Tracks[3].Name);
        Assert.True(editor.Set.Tracks[3].IsOn);
        Assert.Empty(editor.Set.Tracks[3].AudioClips);
        Sound(editor, before);

        // The highlight followed its track (12, now still third from the top); only it and NextPointeeId changed.
        var (removed, _) = LineDiff.Of(before, editor.ToXml());

        Assert.All(
            removed,
            l =>
                Assert.True(
                    l.TrimStart().StartsWith("<NextPointeeId")
                        || l.TrimStart().StartsWith("<HighlightedTrackIndex")
                )
        );
    }

    [Fact]
    public void A_track_is_added_to_a_set_whose_last_track_was_removed()
    {
        var editor = Open(NoTracks(Fixture));
        var only = editor.AddTrack(TrackKind.Audio, 0);

        editor.RemoveTrack(only);
        Assert.Empty(editor.Set.Tracks);

        var again = editor.AddTrack(TrackKind.Midi, 0, "Again");

        Assert.Equal([again], editor.Set.Tracks.Select(t => t.Id));
        Assert.Equal("Again", editor.Set.Tracks.Single().Name);
    }

    [Fact]
    public void A_named_and_colored_midi_track_is_added_and_a_set_with_no_tracks_takes_the_first()
    {
        var editor = Open(NoTracks(Fixture));
        var before = editor.ToXml();

        Assert.Empty(editor.Set.Tracks);

        var first = editor.AddTrack(TrackKind.Midi, 0, "Bass & <Pad>", 17);

        Assert.Equal(0, first);
        var made = editor.Set.Tracks.Single();

        Assert.Equal(
            (0, TrackKind.Midi, "Bass & <Pad>", 17, true),
            (made.Id, made.Kind, made.Name, made.Color, made.IsOn)
        );
        Assert.Empty(made.MidiClips);
        Sound(editor, before);

        var second = editor.AddTrack(TrackKind.Audio, 0);
        var third = editor.AddTrack(TrackKind.Audio, 2, "Last");

        Assert.Equal([1, 2], [second, third]);
        Assert.Equal("1 0 2", string.Join(' ', editor.Set.Tracks.Select(t => t.Id)));
        Sound(editor, before);
    }

    [Fact]
    public void A_new_track_has_a_send_for_each_return_and_a_slot_for_each_scene_in_both_lists()
    {
        foreach (var kind in new[] { TrackKind.Audio, TrackKind.Midi })
        foreach (var (returns, scenes) in new[] { (1, 1), (3, 4), (0, 6), (2, 0) })
        {
            var editor = Open(WithScenes(WithReturns(Fixture, Math.Max(returns, 1)), scenes));
            var before = editor.ToXml();

            if (returns is 0)
                editor = Open(
                    before.Replace(
                        Regex
                            .Match(
                                before,
                                @"\t\t\t<ReturnTrack Id=""14"".*?</ReturnTrack>\r\n",
                                RegexOptions.Singleline
                            )
                            .Value,
                        "",
                        StringComparison.Ordinal
                    )
                );

            before = editor.ToXml();

            var id = editor.AddTrack(kind, 4);
            var block = Block(editor.ToXml(), id);

            Assert.Equal(returns, Regex.Matches(block, "<TrackSendHolder Id=").Count);
            Assert.Equal(
                Enumerable.Range(0, returns).Select(i => $"<TrackSendHolder Id=\"{i}\">"),
                Regex.Matches(block, "<TrackSendHolder Id=\"\\d+\">").Select(m => m.Value)
            );
            // One list in the main sequencer and one in the freeze sequencer.
            Assert.Equal(2 * scenes, Regex.Matches(block, "<ClipSlot Id=").Count);
            Assert.Equal(scenes is 0 ? 2 : 0, Regex.Matches(block, "<ClipSlotList />").Count);
            Sound(editor, before);
        }
    }

    [Fact]
    public void A_new_tracks_pointee_ids_are_numbered_from_NextPointeeId_and_none_repeats()
    {
        var editor = Open(WithScenes(WithReturns(Fixture, 2), 3));
        var before = editor.ToXml();
        var next = int.Parse(
            Regex.Match(before, """<NextPointeeId Value="(\d+)" />""").Groups[1].Value
        );
        var all = Pointee.Matches(before).Select(m => int.Parse(m.Groups[1].Value)).ToList();

        Assert.All(all, p => Assert.True(p < next));

        var audio = editor.AddTrack(TrackKind.Audio, 0);
        var midi = editor.AddTrack(TrackKind.Midi, 0);
        var xml = editor.ToXml();
        var ids = Pointee.Matches(xml).Select(m => int.Parse(m.Groups[1].Value)).ToList();
        var after = int.Parse(
            Regex.Match(xml, """<NextPointeeId Value="(\d+)" />""").Groups[1].Value
        );
        var fresh = Pointee
            .Matches(Block(xml, audio) + Block(xml, midi))
            .Select(m => int.Parse(m.Groups[1].Value))
            .Order()
            .ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(Enumerable.Range(next, after - next), fresh);
        Assert.True(after > ids.Max());

        // Every reference to a target of the new tracks points at a target of the new tracks.
        var references = PointeeReference
            .Matches(Block(xml, audio) + Block(xml, midi))
            .Select(m => int.Parse(m.Groups[1].Value));

        Assert.All(references, r => Assert.Contains(r, fresh));
        Sound(editor, before);
    }

    [Fact]
    public void A_track_added_inside_a_group_joins_it_and_routes_to_it()
    {
        var editor = Open(WithRouting(Fixture));
        var before = editor.ToXml();

        Assert.Throws<InvalidOperationException>(() => editor.AddTrack(TrackKind.Audio, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            editor.AddTrack(TrackKind.Audio, 0, groupId: 10)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            editor.AddTrack(TrackKind.Audio, 4, groupId: 10)
        );
        Assert.Throws<KeyNotFoundException>(() => editor.AddTrack(TrackKind.Audio, 2, groupId: 11));
        Assert.Equal(before, editor.ToXml());

        var inside = editor.AddTrack(TrackKind.Audio, 2, groupId: 10);
        var tail = editor.AddTrack(TrackKind.Midi, 4, groupId: 10);
        var outside = editor.AddTrack(TrackKind.Audio, 5);

        Assert.Equal("10 11[10] 15[10] 12[10] 16[10] 17 13 14", Order(editor));
        Assert.Contains("AudioOut/GroupTrack", Block(editor.ToXml(), inside));
        Assert.Contains("AudioOut/GroupTrack", Block(editor.ToXml(), tail));
        Assert.Contains("AudioOut/Main", Block(editor.ToXml(), outside));
        Sound(editor, before);
    }

    [Fact]
    public void A_track_can_be_added_in_a_nested_group()
    {
        var editor = Open(Nested(Fixture));
        var before = editor.ToXml();

        Assert.Equal("10 20[10] 11[20] 12[10] 13 14", Order(editor));

        var deep = editor.AddTrack(TrackKind.Audio, 3, groupId: 20);
        var outer = editor.AddTrack(TrackKind.Audio, 4, groupId: 10);

        Assert.Equal("10 20[10] 11[20] 21[20] 22[10] 12[10] 13 14", Order(editor));
        Assert.Throws<InvalidOperationException>(() =>
            editor.AddTrack(TrackKind.Audio, 3, groupId: 10)
        );
        Sound(editor, before);
        Assert.Equal([deep, outer], [21, 22]);
    }

    [Fact]
    public void Only_audio_and_midi_tracks_can_be_added_and_never_among_the_returns()
    {
        var editor = Open(Fixture);
        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() => editor.AddTrack(TrackKind.Group, 0));
        Assert.Throws<ArgumentException>(() => editor.AddTrack(TrackKind.Return, 0));
        Assert.Throws<ArgumentException>(() => editor.AddTrack(TrackKind.Audio, 0, color: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.AddTrack(TrackKind.Audio, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.AddTrack(TrackKind.Audio, 6));
        Assert.Throws<InvalidOperationException>(() => editor.AddTrack(TrackKind.Audio, 5));
        Assert.Equal(before, editor.ToXml());

        // Just before the returns is fine.
        editor.AddTrack(TrackKind.Audio, 4);

        Assert.Equal("10 11[10] 12[10] 13 15 14", Order(editor));
    }

    [Fact]
    public void Adding_then_removing_a_track_leaves_the_set_as_it_was_but_for_NextPointeeId()
    {
        foreach (var kind in new[] { TrackKind.Audio, TrackKind.Midi })
        {
            var editor = Open(Fixture);
            var before = editor.ToXml();

            editor.RemoveTrack(editor.AddTrack(kind, 3));

            Assert.Equal(
                before.Split("\r\n").Where(l => !l.Contains("NextPointeeId")),
                editor.ToXml().Split("\r\n").Where(l => !l.Contains("NextPointeeId"))
            );
        }
    }

    [Fact]
    public void A_set_with_unix_line_endings_gets_a_track_with_them_too()
    {
        var editor = Open(Fixture.Replace("\r\n", "\n", StringComparison.Ordinal));
        var before = editor.ToXml();

        editor.AddTrack(TrackKind.Midi, 3);
        editor.MoveTrack(13, 0);

        Assert.DoesNotContain('\r', editor.ToXml());
        Sound(editor, before);
    }

    [Fact]
    public void A_track_moves_within_a_group_and_into_and_out_of_it()
    {
        var editor = Open(WithRouting(Fixture));
        var before = editor.ToXml();

        editor.MoveTrack(12, 1, 10);
        Assert.Equal("10 12[10] 11[10] 13 14", Order(editor));

        editor.MoveTrack(12, 2, 10);
        Assert.Equal("10 11[10] 12[10] 13 14", Order(editor));
        Assert.Equal(before, editor.ToXml());

        // Into the group, at its end: the track is already last before the returns, so its place does not change.
        editor.MoveTrack(13, 3, 10);
        Assert.Equal("10 11[10] 12[10] 13[10] 14", Order(editor));
        Assert.Contains("AudioOut/GroupTrack", Block(editor.ToXml(), 13));

        editor.MoveTrack(13, 1, 10);
        Assert.Equal("10 13[10] 11[10] 12[10] 14", Order(editor));

        // Out of it, to the top and to its end.
        editor.MoveTrack(11, 3);
        Assert.Equal("10 13[10] 12[10] 11 14", Order(editor));
        Assert.Contains("AudioOut/Main", Block(editor.ToXml(), 11));
        Assert.Contains("<UpperDisplayString Value=\"Main\" />", Block(editor.ToXml(), 11));

        editor.MoveTrack(11, 0);
        Assert.Equal("11 10 13[10] 12[10] 14", Order(editor));
        Sound(editor, before);
    }

    [Fact]
    public void A_move_inside_a_group_needs_its_group_id_and_one_that_exists()
    {
        var editor = Open(Fixture);
        var before = editor.ToXml();

        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(13, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.MoveTrack(13, 0, 10));
        Assert.Throws<KeyNotFoundException>(() => editor.MoveTrack(13, 2, 99));
        Assert.Throws<KeyNotFoundException>(() => editor.MoveTrack(13, 2, 12));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(13, 4, 10));
        Assert.Equal(before, editor.ToXml());

        // A track already in a group moves within it without its group id changing.
        editor.MoveTrack(11, 1, 10);
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void A_track_added_at_the_end_of_a_group_by_a_move_stays_where_it_is_but_joins_the_group()
    {
        var editor = Open(WithRouting(Fixture));
        var before = editor.ToXml();

        // 13 is third from the end already; into group 10 at the same place.
        editor.MoveTrack(13, 3, 10);

        Assert.Equal("10 11[10] 12[10] 13[10] 14", Order(editor));
        Sound(editor, before);
    }

    [Fact]
    public void Tracks_move_and_go_in_nested_groups_and_every_group_stays_together()
    {
        var editor = Open(Nested(WithRouting(Fixture)));
        var before = editor.ToXml();

        Assert.Equal("10 20[10] 11[20] 12[10] 13 14", Order(editor));

        // Into the inner group, then into the outer only (after the inner one's members, before 12).
        editor.MoveTrack(13, 3, 20);
        Assert.Equal("10 20[10] 11[20] 13[20] 12[10] 14", Order(editor));
        Together(editor.Set);

        editor.MoveTrack(13, 3, 10);
        Assert.Equal("10 20[10] 11[20] 13[10] 12[10] 14", Order(editor));
        Assert.Contains("AudioOut/GroupTrack", Block(editor.ToXml(), 13));

        // Out of the outer group altogether, past its last member.
        editor.MoveTrack(13, 4);
        Assert.Equal("10 20[10] 11[20] 12[10] 13 14", Order(editor));
        Assert.Contains("AudioOut/Main", Block(editor.ToXml(), 13));

        // Position 2 is inside the inner group, so neither no group nor the outer one holds it.
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(13, 2));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(13, 2, 10));

        // A track moves from the inner group to the outer one, and in from the top into the inner one.
        editor.MoveTrack(13, 2, 20);
        editor.MoveTrack(13, 3, 10);
        editor.MoveTrack(12, 3, 20);
        Assert.Equal("10 20[10] 11[20] 12[20] 13[10] 14", Order(editor));
        Sound(editor, before);
    }

    [Fact]
    public void A_track_is_removed_from_a_group_but_never_the_last_one()
    {
        var editor = Open(Fixture);
        var before = editor.ToXml();

        editor.RemoveTrack(11);
        Assert.Equal("10 12[10] 13 14", Order(editor));
        Sound(editor, before);

        var left = editor.ToXml();
        var remove = Assert.Throws<InvalidOperationException>(() => editor.RemoveTrack(12));
        var move = Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(12, 2));

        Assert.Contains("last track of the group 'Group A'", remove.Message);
        Assert.Contains("last track of the group 'Group A'", move.Message);
        Assert.Equal(left, editor.ToXml());

        // It can still move within its group, or the group can take another track first.
        editor.MoveTrack(12, 1, 10);
        editor.MoveTrack(13, 2, 10);
        editor.MoveTrack(12, 2);
        Assert.Equal("10 13[10] 12 14", Order(editor));
        editor.RemoveTrack(12);
        Assert.Equal("10 13[10] 14", Order(editor));
    }

    [Fact]
    public void The_last_track_of_a_nested_group_is_kept_and_the_others_can_go()
    {
        var editor = Open(Nested(Fixture));
        var before = editor.ToXml();

        Assert.Throws<InvalidOperationException>(() => editor.RemoveTrack(11));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(11, 4));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(11, 3, 10));

        editor.RemoveTrack(12);
        Assert.Equal("10 20[10] 11[20] 13 14", Order(editor));
        Sound(editor, before);
    }

    [Fact]
    public void Groups_and_returns_are_still_not_moved_or_removed_here()
    {
        var editor = Open(Fixture);
        var before = editor.ToXml();

        Assert.Throws<InvalidOperationException>(() => editor.RemoveTrack(10));
        Assert.Throws<InvalidOperationException>(() => editor.RemoveTrack(14));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(10, 3));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(14, 0));
        Assert.Throws<InvalidOperationException>(() => editor.DuplicateTrack(10, true));
        Assert.Throws<KeyNotFoundException>(() => editor.RemoveTrack(99));
        Assert.Equal(before, editor.ToXml());
    }
}
