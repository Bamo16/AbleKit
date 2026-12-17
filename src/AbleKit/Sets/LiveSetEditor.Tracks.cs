using System.Globalization;
using System.Text.RegularExpressions;

namespace AbleKit.Sets;

public sealed partial class LiveSetEditor
{
    /// <summary>An element that carries a pointee id: the targets that automation and modulation point at, and <c>Pointee</c>.</summary>
    [GeneratedRegex("(?<=<)(\\w+)( (?:[^>]*? )?)Id=\"(\\d+)\"")]
    private static partial Regex IdAttribute { get; }

    [GeneratedRegex("""<PointeeId Value="(\d+)" />""")]
    private static partial Regex PointeeReference { get; }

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
    /// read after the move. The highlighted track stays the same track.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no track with this id.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="toIndex"/> is not a position in the list.</exception>
    /// <exception cref="InvalidOperationException">
    /// The track is a group, in a group, or a return track, or <paramref name="toIndex"/> is inside a
    /// group or among the return tracks. Those moves are out of scope.
    /// </exception>
    public void MoveTrack(int trackId, int toIndex)
    {
        var tracks = TrackNodes();
        var track = TrackNode(trackId);
        var from = tracks.IndexOf(track);

        Plain(track, "moved");
        ArgumentOutOfRangeException.ThrowIfNegative(toIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(toIndex, tracks.Count);

        var rest = tracks.Where(t => t != track).ToList();

        if (toIndex > rest.Count(t => t.Name is not "ReturnTrack"))
            throw new InvalidOperationException(
                "A track cannot be moved in among the return tracks."
            );

        for (var p = 0; p < rest.Count; p++)
        {
            if (rest[p].Name is not "GroupTrack")
                continue;

            var last = rest.FindLastIndex(t => GroupOf(t) == TrackId(rest[p]));

            if (toIndex > p && toIndex <= last)
                throw new InvalidOperationException("A track cannot be moved into a group.");
        }

        if (toIndex == from)
            return;

        var (start, end) = _xml.Lines(track);
        var text = _xml.Text[start..end];
        var at = toIndex < rest.Count ? _xml.Lines(rest[toIndex]).Start : _xml.Lines(rest[^1]).End;
        var after = rest.Select(TrackId).ToList();

        after.Insert(toIndex, trackId);

        Commit([new(start, end, ""), new(at, at, text), Highlight(tracks, after)]);
    }

    /// <summary>
    /// Deletes a track with its clips. Nothing that pointed at it is fixed: another track routed to it
    /// keeps a routing that names a track that is gone.
    /// </summary>
    /// <exception cref="KeyNotFoundException">There is no track with this id.</exception>
    /// <exception cref="InvalidOperationException">The track is a group, in a group, or a return track.</exception>
    public void DeleteTrack(int trackId)
    {
        var tracks = TrackNodes();
        var track = TrackNode(trackId);

        Plain(track, "deleted");

        var (start, end) = _xml.Lines(track);

        Commit([
            new(start, end, ""),
            Highlight(tracks, tracks.Where(t => t != track).Select(TrackId).ToList()),
        ]);
    }

    /// <summary>
    /// Duplicates a track just below itself, under a new track id (the highest in use plus one) and with
    /// fresh pointee ids: every automation and modulation target in the copy, and the references to
    /// them, are numbered from <c>NextPointeeId</c>, which moves past them.
    /// </summary>
    /// <param name="trackId">The track to copy.</param>
    /// <param name="withClips">Whether the copy keeps the track's clips, arrangement and session; otherwise it holds none.</param>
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
        var newId = tracks.Max(TrackId) + 1;

        var ids = new Dictionary<string, int>();
        var copy = IdAttribute.Replace(
            _xml.Text[start..end],
            match =>
            {
                if (
                    match.Groups[1].Value is not "Pointee"
                    && !match.Groups[1].Value.EndsWith("Target", StringComparison.Ordinal)
                )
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
        if (track.Name is "GroupTrack" or "ReturnTrack" || GroupOf(track) >= 0)
            throw new InvalidOperationException(
                $"A group track, a track in a group and a return track cannot be {verb} here."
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
