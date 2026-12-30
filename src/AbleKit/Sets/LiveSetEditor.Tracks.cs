using System.Globalization;
using System.Text.RegularExpressions;

namespace AbleKit.Sets;

public sealed partial class LiveSetEditor
{
    /// <summary>An element that carries a pointee id: the targets that automation and modulation point at, and <c>Pointee</c>.</summary>
    [GeneratedRegex("(?<=<)([\\w.]+)( (?:[^>]*? )?)Id=\"(\\d+)\"")]
    private static partial Regex IdAttribute { get; }

    [GeneratedRegex("""<PointeeId Value="(\d+)" />""")]
    private static partial Regex PointeeReference { get; }

    /// <summary>A routing's way of naming a track, such as <c>AudioIn/Track.7/PostFxOut</c>.</summary>
    [GeneratedRegex("""(?:Audio|Midi)(?:In|Out)/Track\.(\d+)""")]
    private static partial Regex TrackReference { get; }

    /// <summary>The highest id of a track this editor has removed; -1 for none.</summary>
    private int _removedTrackId = -1;

    /// <summary>
    /// One above every id a track of the set has, one this editor removed had or a routing names, so a
    /// routing left pointing at a track that is gone does not pick up a new one.
    /// </summary>
    private int NewTrackId(List<XmlNode> tracks) =>
        tracks
            .Select(TrackId)
            .Concat(
                TrackReference
                    .Matches(_xml.Text)
                    .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            )
            .Append(_removedTrackId)
            .Max() + 1;

    /// <summary>Changes a track's name (both name elements), color, on/off switch or delay; a property left null stays.</summary>
    /// <param name="trackId">The track's id, <see cref="SetTrack.Id"/>.</param>
    /// <param name="changes">What to change.</param>
    /// <exception cref="KeyNotFoundException">There is no track with this id.</exception>
    /// <exception cref="ArgumentException">The delay is not finite, or the name holds control characters.</exception>
    public void EditTrack(int trackId, TrackChanges changes)
    {
        var track = TrackNode(trackId);

        if (changes.Delay is { } delay)
            Finite(delay.Value, nameof(changes));

        if (changes.Delay is { Unit: not (DelayUnit.Milliseconds or DelayUnit.Samples) })
            throw new ArgumentException("the delay unit is not one Live has", nameof(changes));

        var name = _xml.Need(track, "Name");

        Commit([
            Text(name, "EffectiveName", changes.Name),
            Text(name, "UserName", changes.Name),
            Whole(track, "Color", changes.Color),
            Flag(_xml.Need(track, "DeviceChain/Mixer/On"), "Manual", changes.IsOn),
            changes.Delay is { } d
                ? _xml.SetValue(track, "TrackDelay/Value", SetXml.Number(d.Value))
                : null,
            changes.Delay is { } u
                ? _xml.SetValue(
                    track,
                    "TrackDelay/IsValueSampleBased",
                    u.Unit is DelayUnit.Samples ? "true" : "false"
                )
                : null,
        ]);
    }

    /// <summary>
    /// Moves a track to <paramref name="toIndex"/> in <see cref="LiveSet.Tracks"/>, as that list will
    /// read after the move, into the group <paramref name="groupId"/> or, without one, out of every group.
    /// A track moved into or out of a group changes its audio output with it: from the main output to
    /// the group, or back. The highlighted track stays the same track.
    /// </summary>
    /// <param name="trackId">The track's id, <see cref="SetTrack.Id"/>.</param>
    /// <param name="toIndex">The track's place in the list after the move.</param>
    /// <param name="groupId">
    /// The group the track ends up in, a nested one included, or null for none. A group is a track too,
    /// so its members follow it in the list: <paramref name="toIndex"/> must fall after the group's own
    /// place and no further than just after its last member.
    /// </param>
    /// <exception cref="KeyNotFoundException">There is no track with this id, or no group with <paramref name="groupId"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="toIndex"/> is not a position in the list, or not one inside the group.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The track is a group or a return track; <paramref name="toIndex"/> is among the return tracks, or
    /// inside a group other than <paramref name="groupId"/>; or the move would take the last track out
    /// of its group.
    /// </exception>
    public void MoveTrack(int trackId, int toIndex, int? groupId = null)
    {
        var tracks = TrackNodes();
        var track = TrackNode(trackId);
        var from = tracks.IndexOf(track);

        Plain(track, "moved");
        ArgumentOutOfRangeException.ThrowIfNegative(toIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(toIndex, tracks.Count);

        var rest = tracks.Where(t => t != track).ToList();
        var group = Place(rest, toIndex, groupId);
        var was = GroupOf(track);

        if (group != was && was >= 0 && tracks.Count(t => GroupOf(t) == was) is 1)
            throw LastInGroup(tracks, was, "moved out of");

        if (toIndex == from && group == was)
            return;

        var (start, end) = _xml.Lines(track);
        var text = InGroup(_xml.Text[start..end], group, was);
        var at = toIndex < rest.Count ? _xml.Lines(rest[toIndex]).Start : _xml.Lines(rest[^1]).End;
        var after = rest.Select(TrackId).ToList();

        after.Insert(toIndex, trackId);

        Commit([new(start, end, ""), new(at, at, text), Highlight(tracks, after)]);
    }

    /// <summary>
    /// Adds an empty track, made from a track Live wrote (Live 12.4): a new track id (above every id in
    /// use, removed by this editor or named by a routing), automation and modulation targets numbered from <c>NextPointeeId</c>, which moves past
    /// them, one send for each return track at Live's lowest level, and one empty session slot for each
    /// scene. A track put in a group routes its audio to the group.
    /// </summary>
    /// <param name="kind">Audio or MIDI.</param>
    /// <param name="index">The track's place in <see cref="LiveSet.Tracks"/> after the add.</param>
    /// <param name="name">The track's name, in both name elements; Live's own (such as <c>2-Audio</c>) when null.</param>
    /// <param name="color">Live's color index for the track; the template's when null.</param>
    /// <param name="groupId">The group the track goes in, as for <see cref="MoveTrack"/>; null for none.</param>
    /// <returns>The new track's id.</returns>
    /// <exception cref="ArgumentException">The kind is not audio or MIDI, or the color is negative.</exception>
    /// <exception cref="KeyNotFoundException">There is no group with <paramref name="groupId"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is not a position in the list, or not one inside the group.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="index"/> is among the return tracks or inside another group.</exception>
    public int AddTrack(
        TrackKind kind,
        int index,
        string? name = null,
        int? color = null,
        int? groupId = null
    )
    {
        if (kind is not (TrackKind.Audio or TrackKind.Midi))
            throw new ArgumentException("only an audio or MIDI track can be added", nameof(kind));

        if (color < 0)
            throw new ArgumentException("the color is not one of Live's", nameof(color));

        var tracks = TrackNodes();

        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, tracks.Count);

        var group = Place(tracks, index, groupId);
        var live = LiveSetNode();
        var element = kind is TrackKind.Audio ? "AudioTrack" : "MidiTrack";
        var newId = NewTrackId(tracks);
        var next = int.Parse(_xml.ValueOf(live, "NextPointeeId"), CultureInfo.InvariantCulture);
        var scenes = _xml.Find(live, "Scenes")?.Children.Count(c => c.Name is "Scene") ?? 0;
        var returns = tracks.Count(t => t.Name is "ReturnTrack");
        var kinds = tracks.Count(t => t.Name == element);

        var part = new SetXml(Template($"{element[..^5]}Track.xml"));
        var holder = Template("TrackSend.xml");
        var names = part.Need(part.Root, "Name");
        var shown = name ?? $"{kinds + 1}-{(kind is TrackKind.Audio ? "Audio" : "MIDI")}";
        var (idStart, idEnd) =
            part.AttributeSpan(part.Root, "Id")
            ?? throw new InvalidDataException("A track template has no Id.");

        List<Splice?> inner =
        [
            new(idStart, idEnd, newId.ToString(CultureInfo.InvariantCulture)),
            Text(part, names, "EffectiveName", shown),
            Text(part, names, "UserName", name),
            Whole(part, part.Root, "Color", color),
            SendsOf(part, holder, returns),
        ];

        foreach (var list in Descendants(part.Root).Where(n => n.Name is "ClipSlotList"))
            inner.Add(SlotsOf(part, list, scenes));

        var text = SetXml.Apply(part.Text, inner.OfType<Splice>());
        var pointees = Pointees(text, next);

        text = InGroup(pointees.Text, group, -1);

        var eol = _xml.Eol;
        var tracksNode = _xml.Need(live, "Tracks");
        var indent = tracks.Count is 0
            ? _xml.IndentOf(tracksNode) + "\t"
            : _xml.IndentOf(tracks[0]);
        var block = string.Concat(
            text.Split('\n').Select(l => l.Length is 0 ? l + eol : indent + l + eol)
        );
        var after = tracks.Select(TrackId).ToList();

        after.Insert(index, newId);

        Splice place;

        // A set whose tracks were all removed keeps <Tracks> with only whitespace in it.
        if (tracksNode.IsEmpty || tracks.Count is 0)
            place = new(
                tracksNode.Start,
                tracksNode.End,
                $"<Tracks>{eol}{block}{_xml.IndentOf(tracksNode)}</Tracks>"
            );
        else
        {
            var at =
                index < tracks.Count ? _xml.Lines(tracks[index]).Start : _xml.Lines(tracks[^1]).End;

            place = new(at, at, block);
        }

        Commit([
            place,
            _xml.SetValue(
                live,
                "NextPointeeId",
                (next + pointees.Count).ToString(CultureInfo.InvariantCulture)
            ),
            Highlight(tracks, after),
        ]);

        return newId;
    }

    /// <summary>
    /// Deletes a track with its clips. Nothing that pointed at it is fixed: another track routed to it
    /// keeps a routing that names a track that is gone. The last track of a group is not deleted: that
    /// would leave an empty group, which Live may well not take as it is.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no track with this id.</exception>
    /// <exception cref="InvalidOperationException">
    /// The track is a group or a return track, or the only track in its group.
    /// </exception>
    public void RemoveTrack(int trackId)
    {
        var tracks = TrackNodes();
        var track = TrackNode(trackId);

        Plain(track, "deleted");

        if (Descendants(track).Any(n => n.Name is "AudioClip" && IsLeader(n)))
            throw new InvalidOperationException(
                $"Track {trackId} holds the clip that leads the set's tempo, so it cannot be deleted: the tempo curve Live wrote would no longer fit it. Nothing was changed."
            );

        if (GroupOf(track) is var group and >= 0 && tracks.Count(t => GroupOf(t) == group) is 1)
            throw LastInGroup(tracks, group, "deleted from");

        var (start, end) = _xml.Lines(track);

        Commit([
            new(start, end, ""),
            Highlight(tracks, tracks.Where(t => t != track).Select(TrackId).ToList()),
        ]);
        _removedTrackId = Math.Max(_removedTrackId, trackId);
    }

    /// <summary>
    /// Duplicates a track just below itself, under a new track id (as <see cref="AddTrack"/> picks one) and with
    /// fresh pointee ids: every automation and modulation target in the copy, and the references to
    /// them, are numbered from <c>NextPointeeId</c>, which moves past them.
    /// </summary>
    /// <param name="trackId">The track to copy.</param>
    /// <param name="withClips">Whether the copy keeps the track's clips, arrangement, session and take lanes; otherwise it holds none.</param>
    /// <param name="name">A name for the copy, in both name elements; the original's name when null.</param>
    /// <returns>The copy's track id.</returns>
    /// <exception cref="KeyNotFoundException">There is no track with this id.</exception>
    /// <exception cref="InvalidOperationException">The track is a group or a return track.</exception>
    public int DuplicateTrack(int trackId, bool withClips, string? name = null)
    {
        var tracks = TrackNodes();
        var track = TrackNode(trackId);

        if (track.Name is "GroupTrack" or "ReturnTrack")
            throw new InvalidOperationException("A group or return track cannot be duplicated.");

        var live = LiveSetNode();
        var (start, end) = _xml.Lines(track);
        var pointee = _xml.Need(live, "NextPointeeId");
        var next = int.Parse(_xml.ValueOf(live, "NextPointeeId"), CultureInfo.InvariantCulture);
        var newId = NewTrackId(tracks);

        var ids = new Dictionary<string, int>();
        var copy = IdAttribute.Replace(
            _xml.Text[start..end],
            match =>
            {
                if (!IsPointee(match.Groups[1].Value))
                    return match.Value;

                var old = match.Groups[3].Value;

                if (!ids.TryGetValue(old, out var fresh))
                    ids[old] = fresh = next + ids.Count;

                return $"{match.Groups[1].Value}{match.Groups[2].Value}Id=\"{fresh}\"";
            }
        );

        copy = PointeeReference.Replace(
            copy,
            match =>
                ids.TryGetValue(match.Groups[1].Value, out var fresh)
                    ? $"<PointeeId Value=\"{fresh}\" />"
                    : match.Value
        );

        var part = new SetXml(copy);
        var (idStart, idEnd) =
            part.AttributeSpan(part.Root, "Id")
            ?? throw new InvalidDataException("A track has no Id.");
        List<Splice> inner = [new(idStart, idEnd, newId.ToString(CultureInfo.InvariantCulture))];

        if (name is not null)
        {
            var names = part.Need(part.Root, "Name");

            inner.AddRange(
                new[] { "EffectiveName", "UserName" }.Select(tag =>
                    part.SetValue(names, tag, SetXml.Escape(name)) ?? new Splice(0, 0, "")
                )
            );
        }

        if (!withClips && part.Find(part.Root, "DeviceChain/MainSequencer") is { } sequencer)
        {
            foreach (var node in Descendants(sequencer))
            {
                if (node is { Name: "Events", IsEmpty: false, Parent.Name: "ArrangerAutomation" })
                    inner.Add(new(node.Start, node.End, "<Events />"));
                else if (
                    node is
                    {
                        Name: "Value",
                        IsEmpty: false,
                        Parent.Name: "ClipSlot",
                        Parent.Parent.Name: "ClipSlot"
                    }
                )
                    inner.Add(new(node.Start, node.End, "<Value />"));
            }
        }

        // A take lane's clips are clips of the track too.
        if (!withClips && part.Find(part.Root, "TakeLanes") is { } lanes)
        {
            inner.AddRange(
                Descendants(lanes)
                    .Where(n =>
                        n is { Name: "Events", IsEmpty: false, Parent.Name: "ClipAutomation" }
                    )
                    .Select(n => new Splice(n.Start, n.End, "<Events />"))
            );
        }

        // Only one clip leads the tempo, and it is not in the copy.
        foreach (var node in Descendants(part.Root))
        {
            if (
                node is { Name: "IsSongTempoLeader" }
                && part.AttributeSpan(node, "Value") is var (from, to)
                && part.Attribute(node, "Value") == "true"
                && inner.All(s => s.End <= from || s.Start >= to)
            )
                inner.Add(new(from, to, "false"));
        }

        copy = SetXml.Apply(copy, inner);

        var after = tracks.Select(TrackId).ToList();

        after.Insert(tracks.IndexOf(track) + 1, newId);

        Commit([
            new(end, end, copy),
            _xml.SetValue(
                live,
                "NextPointeeId",
                (next + ids.Count).ToString(CultureInfo.InvariantCulture)
            ),
            Highlight(tracks, after),
        ]);

        return newId;
    }

    private List<XmlNode> TrackNodes() => [.. _xml.Need(LiveSetNode(), "Tracks").Children];

    private XmlNode TrackNode(int id) =>
        TrackNodes()
            .FirstOrDefault(t =>
                _xml.Attribute(t, "Id") == id.ToString(CultureInfo.InvariantCulture)
            )
        ?? throw new KeyNotFoundException($"The set has no track with id {id}.");

    private int TrackId(XmlNode track) =>
        int.Parse(_xml.Attribute(track, "Id") ?? "-1", CultureInfo.InvariantCulture);

    private int GroupOf(XmlNode track) =>
        int.Parse(_xml.ValueOf(track, "TrackGroupId"), CultureInfo.InvariantCulture);

    private void Plain(XmlNode track, string verb)
    {
        if (track.Name is "GroupTrack" or "ReturnTrack")
            throw new InvalidOperationException(
                $"A group track and a return track cannot be {verb} here."
            );
    }

    private InvalidOperationException LastInGroup(List<XmlNode> tracks, int group, string verb)
    {
        var name = tracks.FirstOrDefault(t => TrackId(t) == group) is { } node
            ? _xml.Attribute(_xml.Need(node, "Name/EffectiveName"), "Value")
            : null;

        return new(
            $"The last track of the group '{name}' cannot be {verb} it: that would leave an empty group, "
                + "and groups are not edited here. Put a track in first, or edit the group in Live."
        );
    }

    /// <summary>The index of the group's last member (any depth) in <paramref name="list"/>, or its own when it has none.</summary>
    private int LastOf(List<XmlNode> list, int groupIndex)
    {
        var last = groupIndex;
        var id = TrackId(list[groupIndex]);

        while (last + 1 < list.Count && Inside(list, list[last + 1], id))
            last++;

        return last;
    }

    private bool Inside(List<XmlNode> list, XmlNode track, int groupId)
    {
        for (var up = GroupOf(track); up >= 0; up = GroupOf(list.First(t => TrackId(t) == up)))
            if (up == groupId)
                return true;

        return false;
    }

    /// <summary>
    /// Checks that <paramref name="toIndex"/> in <paramref name="rest"/> (the tracks without the one
    /// that moves) is a place for a track of the group <paramref name="groupId"/>, or of no group.
    /// </summary>
    /// <returns>The group id to write for the track, -1 for none.</returns>
    private int Place(List<XmlNode> rest, int toIndex, int? groupId)
    {
        if (toIndex > rest.Count(t => t.Name is not "ReturnTrack"))
            throw new InvalidOperationException(
                "A track cannot be moved in among the return tracks."
            );

        var home = -1;

        if (groupId is { } wanted)
        {
            home = rest.FindIndex(t => t.Name is "GroupTrack" && TrackId(t) == wanted);

            if (home < 0)
                throw new KeyNotFoundException($"The set has no group track with id {wanted}.");

            if (toIndex <= home || toIndex > LastOf(rest, home) + 1)
                throw new ArgumentOutOfRangeException(
                    nameof(toIndex),
                    $"Position {toIndex} is not inside group {wanted}, which holds positions {home + 1} to {LastOf(rest, home) + 1}."
                );
        }

        for (var p = 0; p < rest.Count; p++)
        {
            if (rest[p].Name is not "GroupTrack")
                continue;

            var id = TrackId(rest[p]);

            if (id == groupId || (home >= 0 && Inside(rest, rest[home], id)))
                continue;

            if (toIndex > p && toIndex <= LastOf(rest, p))
                throw new InvalidOperationException(
                    $"Position {toIndex} is inside group {id}: say so with its group id, or move the track to a place outside it."
                );
        }

        return groupId ?? -1;
    }

    /// <summary>
    /// The track's text for a new group: its <c>TrackGroupId</c>, and its audio output switched from
    /// the main output to the group when it goes in one, and back when it comes out.
    /// </summary>
    private static string InGroup(string text, int group, int was)
    {
        var part = new SetXml(text);
        var routing = part.Find(part.Root, "DeviceChain/AudioOutputRouting");
        var target = routing is null ? null : part.Attribute(part.Need(routing, "Target"), "Value");
        List<Splice?> splices =
        [
            part.SetValue(part.Root, "TrackGroupId", group.ToString(CultureInfo.InvariantCulture)),
        ];

        if (routing is not null && (group >= 0) != (was >= 0))
        {
            var (to, upper) =
                group >= 0 && target is "AudioOut/Main" ? ("AudioOut/GroupTrack", "Group")
                : group < 0 && target is "AudioOut/GroupTrack" ? ("AudioOut/Main", "Main")
                : (null, null);

            if (to is not null)
            {
                splices.Add(part.SetValue(routing, "Target", to));
                splices.Add(part.SetValue(routing, "UpperDisplayString", upper!));
                splices.Add(part.SetValue(routing, "LowerDisplayString", ""));
            }
        }

        return SetXml.Apply(text, splices.OfType<Splice>());
    }

    /// <summary>A track's send, one for each return track, from Live's own send.</summary>
    private static Splice? SendsOf(SetXml part, string holder, int returns)
    {
        var sends = part.Need(part.Root, "DeviceChain/Mixer/Sends");

        if (returns is 0 || !sends.IsEmpty)
            return null;

        var indent = part.IndentOf(sends);
        var lines = Enumerable
            .Range(0, returns)
            .SelectMany(i =>
                holder
                    .Replace("Id=\"0\">", $"Id=\"{i}\">", StringComparison.Ordinal)
                    .Replace(
                        "Id=\"1558\"",
                        $"Id=\"{PlaceholderPointee + (2 * i)}\"",
                        StringComparison.Ordinal
                    )
                    .Replace(
                        "Id=\"1559\"",
                        $"Id=\"{PlaceholderPointee + (2 * i) + 1}\"",
                        StringComparison.Ordinal
                    )
                    .Split('\n')
            );

        return new(
            sends.Start,
            sends.End,
            $"<Sends>\n{string.Concat(lines.Select(l => $"{indent}\t{l}\n"))}{indent}</Sends>"
        );
    }

    private const int PlaceholderPointee = 900_000_000;

    /// <summary>A clip slot list with one empty slot for each scene, from the list's own first slot.</summary>
    private static Splice SlotsOf(SetXml part, XmlNode list, int scenes)
    {
        if (scenes is 0 || list.Children.Count is 0)
            return new(list.Start, list.End, "<ClipSlotList />");

        var indent = part.IndentOf(list);
        var slot = part.Text[list.Children[0].Start..list.Children[0].End];
        var slots = Enumerable
            .Range(0, scenes)
            .Select(i =>
                $"{indent}\t{slot.Replace("Id=\"0\"", $"Id=\"{i}\"", StringComparison.Ordinal)}\n"
            );

        return new(
            list.Start,
            list.End,
            $"<ClipSlotList>\n{string.Concat(slots)}{indent}</ClipSlotList>"
        );
    }

    private static bool IsPointee(string element) =>
        element is "Pointee"
        || element.EndsWith("Target", StringComparison.Ordinal)
        || element.StartsWith("ControllerTargets.", StringComparison.Ordinal);

    /// <summary>The text with every pointee id numbered afresh from <paramref name="start"/>, and how many it used.</summary>
    private static (string Text, int Count) Pointees(string text, int start)
    {
        var ids = new Dictionary<string, int>();
        var copy = IdAttribute.Replace(
            text,
            match =>
            {
                if (!IsPointee(match.Groups[1].Value))
                    return match.Value;

                if (!ids.TryGetValue(match.Groups[3].Value, out var fresh))
                    ids[match.Groups[3].Value] = fresh = start + ids.Count;

                return $"{match.Groups[1].Value}{match.Groups[2].Value}Id=\"{fresh}\"";
            }
        );

        return (
            PointeeReference.Replace(
                copy,
                match =>
                    ids.TryGetValue(match.Groups[1].Value, out var fresh)
                        ? $"<PointeeId Value=\"{fresh}\" />"
                        : match.Value
            ),
            ids.Count
        );
    }

    /// <summary>
    /// Keeps <c>HighlightedTrackIndex</c> on the same track after tracks come, go or move: it counts
    /// tracks from the top. If its track is gone it stays at its place, held to the last track.
    /// </summary>
    private Splice? Highlight(List<XmlNode> before, List<int> after)
    {
        var live = LiveSetNode();

        if (_xml.Find(live, "HighlightedTrackIndex") is null)
            return null;

        var index = int.Parse(
            _xml.ValueOf(live, "HighlightedTrackIndex"),
            CultureInfo.InvariantCulture
        );

        if (index >= before.Count)
            return null;

        var moved = after.IndexOf(TrackId(before[index]));
        var now = moved >= 0 ? moved : Math.Min(index, after.Count - 1);

        return _xml.SetValue(
            live,
            "HighlightedTrackIndex",
            Math.Max(now, 0).ToString(CultureInfo.InvariantCulture)
        );
    }
}
