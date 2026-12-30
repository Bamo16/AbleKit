using System.Globalization;
using System.Text;
using AbleKit.Analysis;

namespace AbleKit.Sets;

public sealed partial class LiveSetEditor
{
    /// <summary>Beats closer than this are the same beat: clips that touch are written with the same number, up to rounding.</summary>
    private const double Tolerance = 1e-9;

    /// <summary>
    /// Adds an audio clip to the arrangement from an audio file. If the file has an analysis file
    /// (<c>.asd</c>) with a saved default clip, its warp and clip settings are used and the clip is as
    /// long as that clip. Without one the clip is unwarped, as long as the file and at unity gain. Its
    /// name is the file's name; change anything else afterwards with <see cref="EditClip"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The clip is made from a template Live wrote (Live 12.4.17), with an id one above the highest in the
    /// track. It overwrites what it lands on, as Live's arrangement does: a clip it covers whole is
    /// removed, one it covers at an end is trimmed, and one it lands inside is split in two. What is
    /// left of a cut clip plays the same part of its sample at the same beats as before, and the new edge
    /// has no fade; a crossfade with a clip that is gone or no longer touches is switched off. The clips
    /// it changed are returned, so nothing is lost silently. See
    /// <c>docs/adr/0002-clips-overwrite-what-they-land-on.md</c>.
    /// </para>
    /// <para>
    /// On an unwarped clip Live counts the loop and markers in seconds, as its saves show: the
    /// clip's length in beats is the file's seconds at the set's tempo from its start.
    /// </para>
    /// </remarks>
    /// <param name="trackId">The audio track to add the clip to.</param>
    /// <param name="audioFile">The audio file, which must exist; it is read for its size and CRC.</param>
    /// <param name="start">Where the clip starts, in arrangement beats.</param>
    /// <param name="sampleRate">The file's sample rate, in Hz.</param>
    /// <param name="frames">The file's length in sample frames.</param>
    /// <returns>The new clip's id, and the clips it overwrote.</returns>
    /// <exception cref="KeyNotFoundException">There is no such track.</exception>
    /// <exception cref="FileNotFoundException"><paramref name="audioFile"/> is not there.</exception>
    /// <exception cref="ArgumentException"><paramref name="start"/> is not finite, or the track is not an audio track.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sampleRate"/> or <paramref name="frames"/> is not above 0.</exception>
    /// <exception cref="InvalidDataException">The file's analysis file cannot be read.</exception>
    public ClipEditResult AddAudioClip(
        int trackId,
        string audioFile,
        double start,
        int sampleRate,
        long frames
    )
    {
        Finite(start, nameof(start));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);

        var info = new FileInfo(audioFile);

        if (!info.Exists)
            throw new FileNotFoundException("The audio file is not there.", audioFile);

        var run = new Run();
        var lane = LaneOf(run, trackId);

        if (!lane.IsAudio)
            throw new ArgumentException($"Track {trackId} is a MIDI track.", nameof(trackId));

        var clip = BuildAudioClip(run, lane, info, start, sampleRate, frames);

        return Land(run, lane, clip);
    }

    /// <summary>
    /// Adds an empty MIDI clip to the arrangement, looping over its whole length, from a template Live
    /// wrote. It overwrites what it lands on, as <see cref="AddAudioClip"/> describes.
    /// </summary>
    /// <param name="trackId">The MIDI track to add the clip to.</param>
    /// <param name="start">Where the clip starts, in arrangement beats.</param>
    /// <param name="end">Where the clip ends; after <paramref name="start"/>.</param>
    /// <param name="name">The clip's name.</param>
    /// <returns>The new clip's id, and the clips it overwrote.</returns>
    /// <exception cref="KeyNotFoundException">There is no such track.</exception>
    /// <exception cref="ArgumentException">
    /// A position is not finite, <paramref name="end"/> is not after <paramref name="start"/>, the name
    /// holds control characters, or the track is an audio track.
    /// </exception>
    public ClipEditResult AddMidiClip(int trackId, double start, double end, string name)
    {
        Finite(start, nameof(start));
        Finite(end, nameof(end));

        if (end <= start)
            throw new ArgumentException($"the clip ends at {end}, not after it starts at {start}");

        var escaped = SetXml.Escape(name);
        var run = new Run();
        var lane = LaneOf(run, trackId);

        if (lane.IsAudio)
            throw new ArgumentException($"Track {trackId} is an audio track.", nameof(trackId));

        var length = SetXml.Number(end - start);
        var text = new ClipText(Template("MidiClip.xml"));

        foreach (
            var (path, raw) in new[]
            {
                ("Loop/LoopEnd", length),
                ("Loop/OutMarker", length),
                ("Loop/HiddenLoopEnd", length),
                ("ScrollerTimePreserver/RightTime", length),
                ("Name", escaped),
                ("Color", TrackColor(lane)),
            }
        )
            text.Set(path, raw);

        var clip = new Entry(text, isAudio: false) { Id = lane.NewId() };

        text.SetAttribute("Id", clip.Id.ToString(CultureInfo.InvariantCulture));
        SetBounds(clip, start, end);

        return Land(run, lane, clip);
    }

    /// <summary>
    /// Duplicates an arrangement clip to another beat, on its own track or on another track of the same
    /// kind. The copy has an id of its own and fresh automation and modulation targets, keeps the
    /// original's fades but not its crossfade, and overwrites what it lands on, as
    /// <see cref="AddAudioClip"/> describes (the original too, if it lands on it). On another track its
    /// clip envelopes are dropped, because they point at the first track's controls.
    /// </summary>
    /// <param name="trackId">The track the clip is on.</param>
    /// <param name="clipId">The clip's id.</param>
    /// <param name="start">Where the copy starts, in arrangement beats.</param>
    /// <param name="toTrackId">The track the copy goes to; null for the clip's own track.</param>
    /// <returns>The copy's id, and the clips it overwrote.</returns>
    /// <exception cref="KeyNotFoundException">There is no such track, or no arrangement clip with this id on it.</exception>
    /// <exception cref="ArgumentException"><paramref name="start"/> is not finite, or the tracks hold different kinds of clip.</exception>
    public ClipEditResult DuplicateClip(
        int trackId,
        int clipId,
        double start,
        int? toTrackId = null
    )
    {
        Finite(start, nameof(start));

        var run = new Run();
        var from = LaneOf(run, trackId);
        var source = Find(from, clipId);
        var to = toTrackId is { } other && other != trackId ? LaneOf(run, other) : from;

        SameKind(from, to);

        var copy = new Entry(new ClipText(FreshPointees(run, source.Text.Xml)), source.IsAudio)
        {
            Id = to.NewId(),
        };

        copy.Text.SetAttribute("Id", copy.Id.ToString(CultureInfo.InvariantCulture));

        if (to != from)
            DropEnvelopes(copy);

        if (copy.Text.Has("Fades/CrossfadeInState"))
            copy.Text.Set("Fades/CrossfadeInState", "0");

        // Only one clip leads the tempo, and it is not the copy.
        if (IsLeader(copy))
            copy.Text.Set("IsSongTempoLeader", "false");

        SetBounds(copy, start, EndAt(run, source, start));

        return Land(run, to, copy);
    }

    /// <summary>Moves an arrangement clip, as <see cref="MoveClips"/> does for one.</summary>
    /// <param name="trackId">The track the clip is on.</param>
    /// <param name="clipId">The clip's id.</param>
    /// <param name="start">Where the clip is to start, in arrangement beats; it keeps its length, in seconds when it is unwarped.</param>
    /// <param name="toTrackId">The track it goes to, of the same kind; null to stay on its own.</param>
    /// <returns>The clip's id afterwards, and the clips it overwrote.</returns>
    /// <exception cref="KeyNotFoundException">There is no such track, or no arrangement clip with this id on it.</exception>
    /// <exception cref="ArgumentException"><paramref name="start"/> is not finite, or the tracks hold different kinds of clip.</exception>
    public ClipEditResult MoveClip(int trackId, int clipId, double start, int? toTrackId = null) =>
        MoveClips([new(trackId, clipId, start, toTrackId)]);

    /// <summary>
    /// Moves arrangement clips, in one operation. Each keeps its length, its loop and what it plays, and
    /// overwrites what it lands on, as <see cref="AddAudioClip"/> describes, apart from the clips moved
    /// with it: those do not overwrite each other, so a run of touching clips can move along by less
    /// than its length, and a clip can move onto the place another one is leaving. A moved clip keeps
    /// its crossfade only into a clip that moved with it and still touches it. On another track a clip
    /// keeps its id if the track has none like it and is given the next free one if not, and its clip
    /// envelopes are dropped, because they point at the first track's controls.
    /// </summary>
    /// <remarks>
    /// An unwarped clip keeps its length in seconds, so over a tempo change it covers more or fewer
    /// beats than before.
    /// </remarks>
    /// <param name="moves">The clips to move.</param>
    /// <returns>The clips' ids afterwards, in the order given, and the clips the moves overwrote.</returns>
    /// <exception cref="KeyNotFoundException">There is no such track, or no arrangement clip with an id on it.</exception>
    /// <exception cref="ArgumentException">
    /// A position is not finite, a clip is moved twice, the tracks hold different kinds of clip, or the
    /// moved clips would overlap each other.
    /// </exception>
    public ClipEditResult MoveClips(IReadOnlyList<ClipMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);

        if (moves.Count is 0)
            return new([], []);

        var run = new Run();
        List<(Lane From, Lane To, Entry Clip, double Start, double End)> plan = [];

        foreach (var move in moves)
        {
            Finite(move.Start, nameof(moves));

            var from = LaneOf(run, move.TrackId);
            var clip = Find(from, move.ClipId);

            RefuseLeader(clip, "moved");

            var to =
                move.ToTrackId is { } other && other != move.TrackId ? LaneOf(run, other) : from;

            if (plan.Any(p => p.Clip == clip))
                throw new ArgumentException(
                    $"Clip {move.ClipId} of track {move.TrackId} is moved twice.",
                    nameof(moves)
                );

            SameKind(from, to);
            plan.Add((from, to, clip, move.Start, EndAt(run, clip, move.Start)));
        }

        for (var i = 0; i < plan.Count; i++)
        {
            for (var j = i + 1; j < plan.Count; j++)
            {
                if (
                    plan[i].To == plan[j].To
                    && plan[i].Start < plan[j].End - Tolerance
                    && plan[j].Start < plan[i].End - Tolerance
                )
                    throw new ArgumentException(
                        "Moved clips would overlap each other.",
                        nameof(moves)
                    );
            }
        }

        var moving = plan.Select(p => p.Clip).ToHashSet();

        foreach (var (from, _, clip, _, _) in plan)
            from.Entries.Remove(clip);

        foreach (var (from, to, clip, start, end) in plan.OrderBy(p => p.Start))
        {
            if (to != from)
            {
                DropEnvelopes(clip);

                if (!to.UsedIds.Add(clip.Id))
                {
                    clip.Id = to.NewId();
                    clip.Text.SetAttribute("Id", clip.Id.ToString(CultureInfo.InvariantCulture));
                }
            }

            SetBounds(clip, start, end);
            Cut(run, to, start, end, moving);
            Insert(to, clip);
        }

        var overwritten = Finish(run);

        return new([.. plan.Select(p => p.Clip.Id)], overwritten);
    }

    /// <summary>
    /// Removes an arrangement clip. A crossfade into the clip that followed it is switched off.
    /// </summary>
    /// <param name="trackId">The track the clip is on.</param>
    /// <param name="clipId">The clip's id.</param>
    /// <exception cref="KeyNotFoundException">There is no such track, or no arrangement clip with this id on it.</exception>
    public void RemoveClip(int trackId, int clipId)
    {
        var run = new Run();
        var lane = LaneOf(run, trackId);

        var clip = Find(lane, clipId);

        RefuseLeader(clip, "removed");
        lane.Entries.Remove(clip);
        Finish(run);
    }

    // The engine. An edit that puts clips on a track reads the track's arrangement clips into a Lane, cuts
    // and places them there, and writes the lane back as one change of the track's <Events>; a clip nobody
    // touched is written back as the very lines it was read from.

    /// <summary>One edit's state: the lanes it reads and the clips it cut.</summary>
    private sealed class Run
    {
        public Dictionary<int, Lane> Lanes { get; } = [];

        /// <summary>The clips that were on the arrangement before the edit and have been cut, with what they were.</summary>
        public Dictionary<Entry, (Lane Lane, double Start, double End)> Hits { get; } = [];

        /// <summary>Clips whose crossfade the caller set, which is not switched off for want of a neighbour.</summary>
        public HashSet<Entry> KeepCrossfade { get; } = [];

        public int? PointeeStart { get; set; }

        public int PointeesTaken { get; set; }

        public TempoMap? Tempo { get; set; }
    }

    /// <summary>The arrangement clips of one track, in the order they are written.</summary>
    private sealed class Lane(int trackId, XmlNode track, XmlNode events, bool isAudio)
    {
        public int TrackId { get; } = trackId;

        public XmlNode Track { get; } = track;

        public XmlNode Events { get; } = events;

        public bool IsAudio { get; } = isAudio;

        public List<Entry> Entries { get; } = [];

        /// <summary>The entries as they were read, to tell whether the lane changed.</summary>
        public List<Entry> Original { get; } = [];

        /// <summary>Every clip id the track has, in the arrangement and in session slots.</summary>
        public HashSet<int> UsedIds { get; } = [];

        /// <summary>A clip id the track has none of: one above the highest.</summary>
        public int NewId()
        {
            var id = UsedIds.DefaultIfEmpty(-1).Max() + 1;

            UsedIds.Add(id);

            return id;
        }
    }

    /// <summary>One arrangement clip: its text, apart from the document, and where it is on the timeline.</summary>
    private sealed class Entry
    {
        public Entry(ClipText text, bool isAudio)
        {
            Text = text;
            IsAudio = isAudio;
            Id = int.Parse(text.Attribute("Id") ?? "0", CultureInfo.InvariantCulture);
            Start = text.Number("CurrentStart");
            End = text.Number("CurrentEnd");
        }

        public ClipText Text { get; }

        public bool IsAudio { get; }

        public int Id { get; set; }

        public double Start { get; set; }

        public double End { get; set; }

        /// <summary>The lines it was read from, written back while its text is as it was; null for a new clip.</summary>
        public string? Raw { get; init; }

        public string? OriginalXml { get; init; }

        public XmlNode? Node { get; init; }

        /// <summary>The clip a cut made this one from, which is also the clip it is reported as.</summary>
        public Entry? Origin { get; init; }

        /// <summary>What stands for the clip across cuts: the pieces of a split share it, so the crossfade into a clip stays with the tail.</summary>
        public object Family { get; init; } = new();

        /// <summary>The family of the clip it crossfaded into when read, or null.</summary>
        public object? PredecessorFamily { get; set; }

        public bool IsUnchanged => Raw is not null && Text.Xml == OriginalXml;
    }

    /// <summary>A clip's XML as text in a document of its own, with the edits that read and write its elements.</summary>
    private sealed class ClipText(string xml)
    {
        private SetXml? _part;

        public string Xml { get; private set; } = xml;

        public SetXml Part => _part ??= new SetXml(Xml);

        public XmlNode Root => Part.Root;

        public ClipText Copy() => new(Xml);

        public bool Has(string path) => Part.Find(Root, path) is not null;

        public double Number(string path) => Part.NumberOf(Root, path);

        public bool IsTrue(string path) => Part.ValueOf(Root, path) is "true";

        public string? Attribute(string name) => Part.Attribute(Root, name);

        public void Apply(IEnumerable<Splice?> splices)
        {
            var changes = splices.OfType<Splice>().ToList();

            if (changes.Count is 0)
                return;

            Xml = SetXml.Apply(Xml, changes);
            _part = null;
        }

        public void Set(string path, string raw) => Apply([Part.SetValue(Root, path, raw)]);

        public void SetAttribute(string name, string raw)
        {
            if (
                Part.AttributeSpan(Root, name) is { } span
                && !Xml.AsSpan(span.Start, span.End - span.Start).SequenceEqual(raw)
            )
                Apply([new Splice(span.Start, span.End, raw)]);
        }
    }

    private Lane LaneOf(Run run, int trackId)
    {
        if (run.Lanes.TryGetValue(trackId, out var known))
            return known;

        var track = TrackNode(trackId);

        if (track.Name is not ("AudioTrack" or "MidiTrack"))
            throw new InvalidOperationException(
                $"Track {trackId} is a {(track.Name is "GroupTrack" ? "group" : "return")} track, which holds no clips of its own."
            );

        var sequencer = _xml.Need(track, "DeviceChain/MainSequencer");
        var events = Descendants(sequencer).FirstOrDefault(n => n.Name is "ArrangerAutomation")
            is { } arranger
            ? _xml.Find(arranger, "Events")
            : null;

        var lane = new Lane(
            trackId,
            track,
            events
                ?? throw new InvalidDataException(
                    $"Not a Live set AbleKit edits: track {trackId} has no arrangement (<ArrangerAutomation>/<Events>)."
                ),
            track.Name is "AudioTrack"
        );

        foreach (var clip in Descendants(sequencer).Where(n => n.Name is "AudioClip" or "MidiClip"))
        {
            if (int.TryParse(_xml.Attribute(clip, "Id"), CultureInfo.InvariantCulture, out var id))
                lane.UsedIds.Add(id);
        }

        foreach (var node in events.Children)
            lane.Entries.Add(ReadEntry(node));

        lane.Original.AddRange(lane.Entries);

        foreach (var entry in lane.Entries.Where(e => HasCrossfade(e)))
            entry.PredecessorFamily = Predecessor(lane, entry)?.Family;

        run.Lanes[trackId] = lane;

        return lane;
    }

    private Entry ReadEntry(XmlNode node)
    {
        if (node.Name is not ("AudioClip" or "MidiClip"))
            throw new InvalidDataException(
                $"Not a Live set AbleKit edits: the arrangement holds a <{node.Name}>."
            );

        var (from, to) = _xml.Lines(node);
        var indent = _xml.IndentOf(node);
        var xml = _xml.Text[node.Start..node.End].Replace("\r\n", "\n", StringComparison.Ordinal);

        if (indent.Length > 0)
            xml = xml.Replace("\n" + indent, "\n", StringComparison.Ordinal);

        return new(new ClipText(xml), node.Name is "AudioClip")
        {
            Raw = _xml.Text[from..to],
            OriginalXml = xml,
            Node = node,
        };
    }

    private static Entry Find(Lane lane, int clipId) =>
        lane.Entries.FirstOrDefault(e => e.Id == clipId)
        ?? throw new KeyNotFoundException(
            $"Track {lane.TrackId} has no arrangement clip with id {clipId}."
        );

    private static void SameKind(Lane from, Lane to)
    {
        if (from.IsAudio != to.IsAudio)
            throw new ArgumentException(
                $"A {(from.IsAudio ? "audio" : "MIDI")} clip cannot go to track {to.TrackId}, which holds {(to.IsAudio ? "audio" : "MIDI")} clips."
            );
    }

    private static bool HasCrossfade(Entry e) =>
        e.IsAudio
        && e.Text.Has("Fades/CrossfadeInState")
        && e.Text.Number("Fades/CrossfadeInState") != 0;

    /// <summary>The clip that ends where <paramref name="clip"/> starts.</summary>
    private static Entry? Predecessor(Lane lane, Entry clip) =>
        lane.Entries.FirstOrDefault(p => p != clip && Math.Abs(p.End - clip.Start) <= Tolerance);

    /// <summary>The track's color as the clip color to give a new clip.</summary>
    private string TrackColor(Lane lane) => _xml.ValueOf(lane.Track, "Color");

    /// <summary>The clip as it lands: it overwrites what is under it, takes its place and the edit is written.</summary>
    private ClipEditResult Land(Run run, Lane lane, Entry clip)
    {
        Cut(run, lane, clip.Start, clip.End, [clip]);
        Insert(lane, clip);

        var overwritten = Finish(run);

        return new([clip.Id], overwritten);
    }

    /// <summary>An edit of a clip that is on the arrangement and moves or is lengthened.</summary>
    private ClipEditResult EditPlaced(
        int trackId,
        XmlNode clip,
        Func<SetXml, XmlNode, List<Splice?>> patches,
        bool keepsCrossfade,
        bool loopEndFollows
    )
    {
        var run = new Run();
        var lane = LaneOf(run, trackId);
        var entry = lane.Entries.Single(e => e.Node == clip);
        var (oldStart, oldEnd) = (entry.Start, entry.End);

        // Reads only until the patches are made, so a refused value leaves everything as it was.
        var splices = patches(entry.Text.Part, entry.Text.Root);

        entry.Text.Apply(splices);
        entry.Start = entry.Text.Number("CurrentStart");
        entry.End = entry.Text.Number("CurrentEnd");

        if (loopEndFollows)
            FollowLength(run, entry, oldStart, oldEnd);

        if (keepsCrossfade)
            run.KeepCrossfade.Add(entry);

        if (entry.Start != oldStart || entry.End != oldEnd)
        {
            lane.Entries.Remove(entry);
            Cut(run, lane, entry.Start, entry.End, [entry]);
            Insert(lane, entry);
        }

        var overwritten = Finish(run);

        return new([entry.Id], overwritten);
    }

    private static void Insert(Lane lane, Entry clip)
    {
        var at = lane.Entries.FindIndex(e => e.Start > clip.Start + Tolerance);

        if (at < 0)
            lane.Entries.Add(clip);
        else
            lane.Entries.Insert(at, clip);
    }

    /// <summary>
    /// Cuts what the span from <paramref name="from"/> to <paramref name="to"/> lands on, in every clip
    /// of the lane but those in <paramref name="skip"/>: a clip inside it is removed, one it lands inside
    /// is split, and one it reaches an end of is trimmed there.
    /// </summary>
    private void Cut(Run run, Lane lane, double from, double to, ICollection<Entry> skip)
    {
        if (to - from <= Tolerance)
            return;

        foreach (var clip in lane.Entries.ToList())
        {
            if (skip.Contains(clip) || clip.End <= from + Tolerance || clip.Start >= to - Tolerance)
                continue;

            RefuseLeader(clip, "overwritten");

            run.Hits.TryAdd(clip.Origin ?? clip, (lane, clip.Start, clip.End));

            if (from <= clip.Start + Tolerance && clip.End <= to + Tolerance)
                lane.Entries.Remove(clip);
            else if (clip.Start < from - Tolerance && clip.End > to + Tolerance)
            {
                var after = Piece(run, lane, clip, to);

                TrimEnd(run, clip, from);
                Insert(lane, after);
            }
            else if (clip.Start < from - Tolerance)
                TrimEnd(run, clip, from);
            else
                TrimStart(run, clip, to);
        }
    }

    /// <summary>The part of a clip from <paramref name="start"/> on, as a clip of its own that plays what the clip played there.</summary>
    private Entry Piece(Run run, Lane lane, Entry clip, double start)
    {
        var piece = new Entry(new ClipText(FreshPointees(run, clip.Text.Xml)), clip.IsAudio)
        {
            Origin = clip.Origin ?? clip,
            Family = clip.Family,
            Id = lane.NewId(),
        };

        piece.Text.SetAttribute("Id", piece.Id.ToString(CultureInfo.InvariantCulture));
        TrimStart(run, piece, start);

        return piece;
    }

    /// <summary>Cuts a clip off at <paramref name="end"/>: the new end has no fade.</summary>
    private void TrimEnd(Run run, Entry clip, double end)
    {
        // With Loop off, the loop's end is the end Live uses, and it ends where the clip does.
        if (clip.Text.Has("Loop") && !clip.Text.IsTrue("Loop/LoopOn"))
        {
            var length = IsUnwarped(clip)
                ? (run.Tempo ??= TempoMap.Of(Set)).Seconds(clip.Start, end)
                : end - clip.Start;
            var at =
                clip.Text.Number("Loop/LoopStart")
                + clip.Text.Number("Loop/StartRelative")
                + length;

            if (at < clip.Text.Number("Loop/LoopEnd") - Tolerance)
                clip.Text.Set("Loop/LoopEnd", SetXml.Number(at));
        }

        SetBounds(clip, clip.Start, end);

        if (clip.Text.Has("Fades/FadeOutLength"))
            clip.Text.Set("Fades/FadeOutLength", "0");
    }

    /// <summary>
    /// Cuts the start of a clip off, to <paramref name="start"/>, so that it plays what it played there
    /// before: a clip with Loop off starts later in its sample, and one with Loop on starts further into
    /// its loop. The new edge has no fade and no crossfade. An unwarped audio clip counts its sample in
    /// seconds, so the cut is the seconds between the beats at the set's tempo.
    /// </summary>
    private void TrimStart(Run run, Entry clip, double start)
    {
        if (!clip.Text.Has("Loop"))
            throw new InvalidOperationException(
                $"Clip {clip.Id} has no <Loop>, so its start cannot be cut without losing what it plays: AbleKit does not add elements to a clip that lacks them."
            );

        var moved = IsUnwarped(clip)
            ? (run.Tempo ??= TempoMap.Of(Set)).Seconds(clip.Start, start)
            : start - clip.Start;
        var loopStart = clip.Text.Number("Loop/LoopStart");
        var loopEnd = clip.Text.Number("Loop/LoopEnd");

        if (clip.Text.IsTrue("Loop/LoopOn"))
        {
            var length = loopEnd - loopStart;

            if (length > 0)
            {
                var at = clip.Text.Number("Loop/StartRelative") + moved;

                // A start before the loop region plays on into it; only past its end does it wrap.
                if (at >= 0)
                    at = Math.Max(at - length * Math.Floor(at / length), 0);

                clip.Text.Set("Loop/StartRelative", SetXml.Number(at));
            }
        }
        else
            clip.Text.Set("Loop/LoopStart", SetXml.Number(Math.Min(loopStart + moved, loopEnd)));

        SetBounds(clip, start, clip.End);

        if (clip.Text.Has("Fades/FadeInLength"))
            clip.Text.Set("Fades/FadeInLength", "0");

        if (clip.Text.Has("Fades/CrossfadeInState"))
            clip.Text.Set("Fades/CrossfadeInState", "0");
    }

    private static bool IsUnwarped(Entry clip) =>
        clip.IsAudio && clip.Text.Has("IsWarped") && !clip.Text.IsTrue("IsWarped");

    /// <summary>The seconds an unwarped clip plays: what Live works its end out from. Null without a <c>Loop</c>.</summary>
    private static double? Seconds(Entry clip) =>
        clip.Text.Has("Loop")
            ? clip.Text.Number("Loop/LoopEnd")
                - clip.Text.Number("Loop/LoopStart")
                - clip.Text.Number("Loop/StartRelative")
            : null;

    /// <summary>
    /// Ends each unwarped arrangement clip where its seconds now end, as Live does after a tempo edit,
    /// and writes that with the tempo's own changes. A clip that would reach into the next one is cut
    /// off at its start.
    /// </summary>
    private void CommitTempo(
        List<Splice?> tempoChanges,
        double opening,
        IReadOnlyList<TempoChange> changes
    )
    {
        var old = TempoMap.Of(Set);
        var run = new Run { Tempo = new TempoMap(opening, changes) };

        // A curved ramp is not one the map can follow, so no end is worked out in a set that has one.
        var tracks = Set.HasCurvedTempo
            ? []
            : Set.Tracks.Where(t =>
                t.AudioClips.Any(c => c.Location is ClipLocation.Arrangement && !c.Warp.IsWarped)
            );

        foreach (var track in tracks)
        {
            var clips = LaneOf(run, track.Id).Entries;

            for (var i = 0; i < clips.Count; i++)
            {
                var clip = clips[i];

                if (!IsUnwarped(clip) || Seconds(clip) is not > 0)
                    continue;

                var seconds = Seconds(clip)!.Value;
                var end = run.Tempo.BeatAfter(clip.Start, seconds);

                if (Math.Abs(end - old.BeatAfter(clip.Start, seconds)) <= Tolerance)
                    continue;

                var next = i + 1 < clips.Count ? clips[i + 1].Start : double.PositiveInfinity;

                if (next > clip.Start + Tolerance && end > next + Tolerance)
                    TrimEnd(run, clip, next);
                else
                    SetBounds(clip, clip.Start, end);
            }
        }

        Finish(run, tempoChanges);
    }

    /// <summary>
    /// Where a clip that goes to <paramref name="start"/> ends: as far on in beats as before, or for an
    /// unwarped clip where its seconds end at the tempo there.
    /// </summary>
    private double EndAt(Run run, Entry clip, double start)
    {
        var kept = start + (clip.End - clip.Start);

        if (start == clip.Start || !IsUnwarped(clip) || Seconds(clip) is not > 0)
            return kept;

        var end = (run.Tempo ??= TempoMap.Of(Set)).BeatAfter(start, Seconds(clip)!.Value);

        return Math.Abs(end - kept) <= Tolerance ? kept : end;
    }

    /// <summary>With Loop off, moves the loop's end with a clip that an edit made longer or shorter.</summary>
    private void FollowLength(Run run, Entry clip, double oldStart, double oldEnd)
    {
        if (!clip.Text.Has("Loop") || clip.Text.IsTrue("Loop/LoopOn"))
            return;

        double Length(double from, double to) =>
            IsUnwarped(clip) ? (run.Tempo ??= TempoMap.Of(Set)).Seconds(from, to) : to - from;

        var length = Length(clip.Start, clip.End);

        if (Math.Abs(length - Length(oldStart, oldEnd)) > Tolerance)
            clip.Text.Set(
                "Loop/LoopEnd",
                SetXml.Number(
                    clip.Text.Number("Loop/LoopStart")
                        + clip.Text.Number("Loop/StartRelative")
                        + length
                )
            );
    }

    /// <summary>Puts a clip's start and end, and the <c>Time</c> of its element, at a place.</summary>
    private static void SetBounds(Entry clip, double start, double end)
    {
        clip.Text.Set("CurrentStart", SetXml.Number(start));
        clip.Text.Set("CurrentEnd", SetXml.Number(end));
        clip.Text.SetAttribute("Time", SetXml.Number(start));
        clip.Start = start;
        clip.End = end;
    }

    /// <summary>Empties a clip's envelopes, which point at the controls of the track the clip was on.</summary>
    private static void DropEnvelopes(Entry clip)
    {
        if (clip.Text.Part.Find(clip.Text.Root, "Envelopes/Envelopes") is { IsEmpty: false } node)
            clip.Text.Apply([new Splice(node.Start, node.End, "<Envelopes />")]);
    }

    /// <summary>
    /// The clip's text with every automation and modulation target numbered afresh, from the set's
    /// <c>NextPointeeId</c>, as <see cref="DuplicateTrack"/> numbers a copied track's.
    /// </summary>
    private string FreshPointees(Run run, string xml)
    {
        var live = LiveSetNode();
        var start = run.PointeeStart ??= int.Parse(
            _xml.ValueOf(live, "NextPointeeId"),
            CultureInfo.InvariantCulture
        );
        var ids = new Dictionary<string, int>();

        var copy = IdAttribute.Replace(
            xml,
            match =>
            {
                if (!IsPointee(match.Groups[1].Value))
                    return match.Value;

                if (!ids.TryGetValue(match.Groups[3].Value, out var fresh))
                    ids[match.Groups[3].Value] = fresh = start + run.PointeesTaken++;

                return $"{match.Groups[1].Value}{match.Groups[2].Value}Id=\"{fresh}\"";
            }
        );

        return PointeeReference.Replace(
            copy,
            match =>
                ids.TryGetValue(match.Groups[1].Value, out var fresh)
                    ? $"<PointeeId Value=\"{fresh}\" />"
                    : match.Value
        );
    }

    /// <summary>
    /// Writes an edit's lanes: switches off the crossfades whose clip before is gone, changed or no
    /// longer touches, writes each lane that changed, and moves on <c>NextPointeeId</c>.
    /// </summary>
    /// <returns>The clips of the set that the edit cut.</returns>
    private List<ClipOverwrite> Finish(Run run, IEnumerable<Splice?>? also = null)
    {
        List<Splice?> splices = [.. also ?? []];

        foreach (var lane in run.Lanes.Values)
        {
            foreach (
                var clip in lane.Entries.Where(e =>
                    HasCrossfade(e) && !run.KeepCrossfade.Contains(e)
                )
            )
            {
                if (!ReferenceEquals(Predecessor(lane, clip)?.Family, clip.PredecessorFamily))
                    clip.Text.Set("Fades/CrossfadeInState", "0");
            }

            splices.Add(LaneChange(lane));
        }

        if (run.PointeesTaken > 0)
            splices.Add(
                _xml.SetValue(
                    LiveSetNode(),
                    "NextPointeeId",
                    (run.PointeeStart!.Value + run.PointeesTaken).ToString(
                        CultureInfo.InvariantCulture
                    )
                )
            );

        List<ClipOverwrite> overwritten = [];

        foreach (
            var (cut, (lane, start, end)) in run
                .Hits.OrderBy(h => h.Value.Lane.TrackId)
                .ThenBy(h => h.Value.Start)
        )
        {
            var left = lane.Entries.Where(e => (e.Origin ?? e) == cut).ToList();

            overwritten.Add(
                new(
                    lane.TrackId,
                    cut.Id,
                    left.Count is 0 ? OverwriteKind.Removed
                        : left is [var only] && only == cut ? OverwriteKind.Trimmed
                        : OverwriteKind.Split,
                    start,
                    end,
                    [.. left.Where(e => e != cut).Select(e => e.Id)]
                )
            );
        }

        Commit(splices);

        return overwritten;
    }

    /// <summary>The change of a lane's <c>Events</c>, or null when no clip in it changed.</summary>
    private Splice? LaneChange(Lane lane)
    {
        if (lane.Entries.SequenceEqual(lane.Original) && lane.Entries.All(e => e.IsUnchanged))
            return null;

        var events = lane.Events;
        var outer = _xml.IndentOf(events);
        var indent = events.Children.Count > 0 ? _xml.IndentOf(events.Children[0]) : outer + "\t";
        var eol = _xml.Eol;

        if (lane.Entries.Count is 0)
            return new(events.Start, events.End, "<Events />");

        var lines = new StringBuilder();

        foreach (var clip in lane.Entries)
        {
            if (clip.IsUnchanged)
                lines.Append(clip.Raw);
            else
            {
                foreach (var line in clip.Text.Xml.Split('\n'))
                    lines.Append(indent).Append(line).Append(eol);
            }
        }

        return events.IsEmpty
            ? new(events.Start, events.End, $"<Events>{eol}{lines}{outer}</Events>")
            : new(events.StartTagEnd, events.EndTagStart, $"{eol}{lines}{outer}");
    }

    private static string Template(string name)
    {
        using var stream =
            typeof(LiveSetEditor).Assembly.GetManifestResourceStream($"AbleKit.Templates.{name}")
            ?? throw new InvalidOperationException($"The template {name} is missing from AbleKit.");
        using var reader = new StreamReader(stream, Encoding.UTF8);

        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
    }

    /// <summary>
    /// A new audio clip made from a template Live wrote and the file's analysis file, or without one the
    /// defaults of an unwarped clip.
    /// </summary>
    private Entry BuildAudioClip(
        Run run,
        Lane lane,
        FileInfo info,
        double start,
        int sampleRate,
        long frames
    )
    {
        var seconds = (double)frames / sampleRate;
        var tempo = run.Tempo ??= TempoMap.Of(Set);

        // Live ignores an analysis file whose default clip was not saved, and brings the sample in unwarped.
        var saved =
            AnalysisFile.TryRead(info.FullName + ".asd", out var asd)
            && asd.DefaultClip is { } span
            && span.End > span.Start
            && asd.Warp.Markers.Count >= 2
                ? asd
                : null;

        Warp warp;
        AbleKit.Analysis.Clip settings;
        double length;

        if (saved is not null)
        {
            warp = saved.Warp;
            settings = saved.Clip;

            // A warped clip's length is in beats; an unwarped one's is in the seconds Live counts it in.
            length = saved.DefaultClip!.End - saved.DefaultClip.Start;
            length = warp.IsWarped ? length : tempo.BeatAfter(start, length) - start;
        }
        else
        {
            warp = Warp.Off(0, tempo.TempoAt(start));
            settings = new()
            {
                LoopStart = 0,
                LoopEnd = seconds,
                OutMarker = seconds,
                HiddenLoopStart = 0,
                HiddenLoopEnd = seconds,
                LoopOn = false,
            };
            length = tempo.BeatAfter(start, seconds) - start;
        }

        var text = new ClipText(Template("AudioClip.xml"));
        var color =
            settings.Color.Index >= 0
                ? settings.Color.Index.ToString(CultureInfo.InvariantCulture)
                : TrackColor(lane);
        var signature = warp.TimeSignature;
        const string Signature = "TimeSignature/TimeSignatures/RemoteableTimeSignature/";

        foreach (
            var (path, raw) in new[]
            {
                ("Name", SetXml.Escape(System.IO.Path.GetFileNameWithoutExtension(info.Name))),
                ("Color", color),
                ("Loop/LoopStart", SetXml.Number(settings.LoopStart)),
                ("Loop/LoopEnd", SetXml.Number(settings.LoopEnd)),
                ("Loop/StartRelative", SetXml.Number(settings.SampleOffset)),
                ("Loop/LoopOn", settings.LoopOn ? "true" : "false"),
                ("Loop/OutMarker", SetXml.Number(settings.OutMarker)),
                ("Loop/HiddenLoopStart", SetXml.Number(settings.HiddenLoopStart)),
                ("Loop/HiddenLoopEnd", SetXml.Number(settings.HiddenLoopEnd)),
                ("ScrollerTimePreserver/LeftTime", SetXml.Number(settings.LoopStart)),
                ("ScrollerTimePreserver/RightTime", SetXml.Number(settings.LoopEnd)),
                (
                    Signature + "Numerator",
                    signature.Numerator.ToString(CultureInfo.InvariantCulture)
                ),
                (
                    Signature + "Denominator",
                    signature.Denominator.ToString(CultureInfo.InvariantCulture)
                ),
                (Signature + "Time", SetXml.Number(signature.Time)),
                ("IsWarped", warp.IsWarped ? "true" : "false"),
                ("WarpMode", ((int)warp.Mode).ToString(CultureInfo.InvariantCulture)),
                ("GranularityTones", Float(warp.GranularityTones)),
                ("GranularityTexture", Float(warp.GranularityTexture)),
                ("FluctuationTexture", Float(warp.FluctuationTexture)),
                (
                    "TransientResolution",
                    warp.TransientResolution.ToString(CultureInfo.InvariantCulture)
                ),
                (
                    "TransientLoopMode",
                    warp.TransientLoopMode.ToString(CultureInfo.InvariantCulture)
                ),
                ("TransientEnvelope", Float(warp.TransientEnvelope)),
                ("ComplexProFormants", Float(warp.ComplexProFormants)),
                ("ComplexProEnvelope", Float(warp.ComplexProEnvelope)),
                ("Sync", settings.Sync ? "true" : "false"),
                ("HiQ", settings.HiQ ? "true" : "false"),
                ("Fade", settings.Fade ? "true" : "false"),
                ("PitchCoarse", Float(settings.PitchCoarse)),
                ("PitchFine", Float(settings.PitchFine)),
                ("SampleVolume", Float(settings.SampleVolume)),
                ("MarkersGenerated", warp.MarkersGenerated ? "true" : "false"),
            }
        )
            text.Set(path, raw);

        var (relative, type) = RelativePath(_path, info);

        text.Apply(
            SampleReference(
                text.Part,
                text.Root,
                info,
                sampleRate,
                frames,
                _ => SetXml.Escape(relative)
            )
        );
        text.Set("SampleRef/FileRef/RelativePathType", type.ToString(CultureInfo.InvariantCulture));

        var ids = warp.Markers.All(m => m.Id is null)
            ? [.. warp.Markers.Select((m, i) => m with { Id = i })]
            : warp.Markers;

        text.Apply([Markers(text.Part, text.Root, ids)]);

        var clip = new Entry(text, isAudio: true) { Id = lane.NewId() };

        text.SetAttribute("Id", clip.Id.ToString(CultureInfo.InvariantCulture));
        SetBounds(clip, start, start + length);

        return clip;
    }

    /// <summary>
    /// The file's path from the set's folder as Live writes it, with the type that says how: 3 inside the project,
    /// 1 from the set's own folder, 0 and no path when unknown. A folder is a project only when it holds the
    /// "Ableton Project Info" folder; in any other (a set made by <see cref="Create"/> and saved by hand) Live
    /// does not find a type 3 path, so a sample beside the set gets type 1 like one outside it.
    /// </summary>
    private static (string Path, int Type) RelativePath(string? set, FileInfo info)
    {
        if (set is null)
            return ("", 0);

        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(set))!;
        var relative = System.IO.Path.GetRelativePath(folder, info.FullName);

        if (System.IO.Path.IsPathRooted(relative))
            return ("", 0);

        relative = relative.Replace('\\', '/');

        var project = Directory.Exists(System.IO.Path.Combine(folder, "Ableton Project Info"));

        return (relative, !project || relative.StartsWith("../", StringComparison.Ordinal) ? 1 : 3);
    }

    private static string Float(float value) => value.ToString("R", CultureInfo.InvariantCulture);
}
