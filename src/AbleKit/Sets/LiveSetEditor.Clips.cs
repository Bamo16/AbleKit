using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AbleKit.Analysis;

namespace AbleKit.Sets;

public sealed partial class LiveSetEditor
{
    /// <summary>
    /// Changes an audio clip. Only the properties set on <paramref name="changes"/> are written, each over
    /// its own value; the rest of the clip is as it was. Nothing is changed when any value is refused.
    /// </summary>
    /// <remarks>
    /// An arrangement clip that moves or is lengthened overwrites what it lands on, as
    /// <see cref="AddMidiClip"/> describes, and the clips it changed are returned. The clip's loop and
    /// warp are written as given, so moving it keeps what it plays, and lengthening it plays on from where
    /// it ended: with Loop off, a new <see cref="ClipChanges.Start"/> or <see cref="ClipChanges.End"/> that
    /// changes the clip's length moves its loop end to match, unless <see cref="ClipChanges.LoopEnd"/> is
    /// given. It is not held to the sample's length. Its crossfade into the clip before it is switched off when it no longer starts where that
    /// clip ends, unless <see cref="ClipChanges.CrossfadeIn"/> is set in the same call.
    /// </remarks>
    /// <param name="trackId">The id of the track the clip is in, <see cref="SetTrack.Id"/>.</param>
    /// <param name="clipId">The clip's id, <see cref="SetAudioClip.Id"/>.</param>
    /// <param name="changes">What to change.</param>
    /// <returns>The clip's id, and the clips it overwrote.</returns>
    /// <exception cref="KeyNotFoundException">There is no such track, or no audio clip with this id in it.</exception>
    /// <exception cref="ArgumentException">
    /// A number is not finite or out of Live's range, the end is not after the start, the loop end is before
    /// the loop start, or the markers are fewer than two, repeat or go back, or a warped clip would have
    /// fewer than two.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The clip has no <c>Fades</c> and a fade or crossfade is set, or the clip overlaps on the
    /// arrangement and a clip it overwrites cannot be cut (see <see cref="AddMidiClip"/>), or the clip
    /// leads the set's tempo (<see cref="LiveSet.TempoLeader"/>) and its start, end, loop, start offset,
    /// Loop, disabled switch, warp switch, mode or markers are changed, or it would overwrite that clip.
    /// </exception>
    public ClipEditResult EditClip(int trackId, int clipId, ClipChanges changes)
    {
        var clip = AudioClip(trackId, clipId);

        if (MovesOrRewarps(changes))
            RefuseLeader(clip, "moved, resized, looped differently or rewarped");

        if (!(IsArrangement(clip) && (changes.Start is not null || changes.End is not null)))
        {
            Commit(AudioPatches(_xml, clip, changes));

            return new([clipId], []);
        }

        return EditPlaced(
            trackId,
            clip,
            (xml, node) => AudioPatches(xml, node, changes),
            changes.CrossfadeIn is not null,
            changes.LoopEnd is null && changes.IsWarped is null
        );
    }

    /// <summary>Whether the changes alter where the clip is, what it plays or how it is warped: what a Leader's tempo curve was written for.</summary>
    private static bool MovesOrRewarps(ClipChanges c) =>
        c.Start is not null
        || c.End is not null
        || c.LoopStart is not null
        || c.LoopEnd is not null
        || c.StartOffset is not null
        || c.IsLooped is not null
        || c.IsDisabled is not null
        || c.OutMarker is not null
        || c.HiddenLoopStart is not null
        || c.HiddenLoopEnd is not null
        || c.IsWarped is not null
        || c.WarpMode is not null
        || c.Markers is not null;

    private static List<Splice?> AudioPatches(SetXml xml, XmlNode clip, ClipChanges changes)
    {
        var loop = xml.Need(clip, "Loop");
        var fades = FadesFor(xml, clip, changes);
        var oldStart = xml.NumberOf(clip, "CurrentStart");

        var start = changes.Start ?? oldStart;
        var end = changes.End ?? xml.NumberOf(clip, "CurrentEnd");
        var loopStart = changes.LoopStart ?? xml.NumberOf(loop, "LoopStart");
        var loopEnd = changes.LoopEnd ?? xml.NumberOf(loop, "LoopEnd");

        foreach (
            var (value, name) in new (double?, string)[]
            {
                (changes.Start, "Start"),
                (changes.End, "End"),
                (changes.LoopStart, "LoopStart"),
                (changes.LoopEnd, "LoopEnd"),
                (changes.StartOffset, "StartOffset"),
                (changes.OutMarker, "OutMarker"),
                (changes.HiddenLoopStart, "HiddenLoopStart"),
                (changes.HiddenLoopEnd, "HiddenLoopEnd"),
                (changes.FadeInLength, "FadeInLength"),
                (changes.FadeOutLength, "FadeOutLength"),
                (changes.Gain, "Gain"),
                (changes.PitchFine, "PitchFine"),
            }
        )
        {
            if (value is { } v)
                Finite(v, name);
        }

        CheckLength(start, end, changes.Start ?? changes.End);

        if (loopEnd < loopStart)
            throw new ArgumentException(
                $"the loop ends at {loopEnd}, before it starts at {loopStart}"
            );

        if (changes.FadeInLength is < 0 || changes.FadeOutLength is < 0)
            throw new ArgumentException("a fade length is below 0", nameof(changes));

        if (changes.Gain is < 0)
            throw new ArgumentException("the gain is below 0", nameof(changes));

        if (changes.PitchCoarse is < -48 or > 48)
            throw new ArgumentException(
                "the transpose is outside -48 to 48 semitones",
                nameof(changes)
            );

        if (changes.PitchFine is < -50 or > 50)
            throw new ArgumentException("the detune is outside -50 to 50 cents", nameof(changes));

        if (changes.WarpMode is { } mode && !Enum.IsDefined(mode))
            throw new ArgumentException("the warp mode is not one Live has", nameof(changes));

        var markerCount = changes.Markers?.Count ?? xml.Need(clip, "WarpMarkers").Children.Count;

        if ((changes.Markers is not null || changes.IsWarped is true) && markerCount < 2)
            throw new ArgumentException($"a warp needs at least 2 markers, not {markerCount}");

        var splices = new List<Splice?>
        {
            Text(xml, clip, "Name", changes.Name),
            Whole(xml, clip, "Color", changes.Color),
            Real(xml, clip, "CurrentStart", changes.Start),
            Real(xml, clip, "CurrentEnd", changes.End),
            Real(xml, loop, "LoopStart", changes.LoopStart),
            Real(xml, loop, "LoopEnd", changes.LoopEnd),
            Real(xml, loop, "StartRelative", changes.StartOffset),
            Real(xml, loop, "OutMarker", changes.OutMarker),
            Real(xml, loop, "HiddenLoopStart", changes.HiddenLoopStart),
            Real(xml, loop, "HiddenLoopEnd", changes.HiddenLoopEnd),
            fades is null ? null : Real(xml, fades, "FadeInLength", changes.FadeInLength),
            fades is null ? null : Real(xml, fades, "FadeOutLength", changes.FadeOutLength),
            fades is null
                ? null
                : Whole(
                    xml,
                    fades,
                    "CrossfadeInState",
                    changes.CrossfadeIn is { } x ? (x ? 1 : 0) : null
                ),
            Flag(xml, loop, "LoopOn", changes.IsLooped),
            Flag(xml, clip, "Disabled", changes.IsDisabled),
            Flag(xml, clip, "IsWarped", changes.IsWarped),
            Whole(xml, clip, "WarpMode", changes.WarpMode is { } m ? (int)m : null),
            Real(xml, clip, "SampleVolume", changes.Gain),
            Whole(xml, clip, "PitchCoarse", changes.PitchCoarse),
            Real(xml, clip, "PitchFine", changes.PitchFine),
        };

        splices.Add(TimeFollowsStart(xml, clip, changes.Start, oldStart));

        if (changes.Markers is { } markers)
            splices.Add(Markers(xml, clip, markers));

        return splices;
    }

    /// <summary>
    /// Changes a MIDI clip. Only the properties set on <paramref name="changes"/> are written, each over
    /// its own value; the notes and the rest of the clip are as they were. Nothing is changed when any
    /// value is refused.
    /// </summary>
    /// <remarks>An arrangement clip that moves or is lengthened overwrites what it lands on, as <see cref="EditClip"/> does.</remarks>
    /// <param name="trackId">The id of the track the clip is in, <see cref="SetTrack.Id"/>.</param>
    /// <param name="clipId">The clip's id, <see cref="SetMidiClip.Id"/>.</param>
    /// <param name="changes">What to change.</param>
    /// <returns>The clip's id, and the clips it overwrote.</returns>
    /// <exception cref="KeyNotFoundException">There is no such track, or no MIDI clip with this id in it.</exception>
    /// <exception cref="ArgumentException">A number is not finite, the end is not after the start, or the loop end is before the loop start.</exception>
    /// <exception cref="InvalidOperationException">The clip has no <c>Loop</c> and a loop property is set, or a clip it overwrites cannot be cut.</exception>
    public ClipEditResult EditMidiClip(int trackId, int clipId, MidiClipChanges changes)
    {
        var clip = Clip(trackId, clipId, "MidiClip", "MIDI");

        if (!(IsArrangement(clip) && (changes.Start is not null || changes.End is not null)))
        {
            Commit(MidiPatches(_xml, clip, changes));

            return new([clipId], []);
        }

        return EditPlaced(
            trackId,
            clip,
            (xml, node) => MidiPatches(xml, node, changes),
            keepsCrossfade: false,
            loopEndFollows: changes.LoopEnd is null
        );
    }

    private static List<Splice?> MidiPatches(SetXml xml, XmlNode clip, MidiClipChanges changes)
    {
        var wantsLoop =
            changes.LoopStart is not null
            || changes.LoopEnd is not null
            || changes.StartOffset is not null
            || changes.IsLooped is not null;

        // A clip with no <Loop> can still be renamed, moved or deactivated; its loop is not invented.
        var loop = wantsLoop ? Required(xml, clip, "Loop", "its loop") : xml.Find(clip, "Loop");
        var oldStart = xml.NumberOf(clip, "CurrentStart");

        var start = changes.Start ?? oldStart;
        var end = changes.End ?? xml.NumberOf(clip, "CurrentEnd");
        var loopStart = changes.LoopStart ?? (loop is null ? 0 : xml.NumberOf(loop, "LoopStart"));
        var loopEnd = changes.LoopEnd ?? (loop is null ? 0 : xml.NumberOf(loop, "LoopEnd"));

        foreach (
            var (value, name) in new (double?, string)[]
            {
                (changes.Start, "Start"),
                (changes.End, "End"),
                (changes.LoopStart, "LoopStart"),
                (changes.LoopEnd, "LoopEnd"),
                (changes.StartOffset, "StartOffset"),
            }
        )
        {
            if (value is { } v)
                Finite(v, name);
        }

        CheckLength(start, end, changes.Start ?? changes.End);

        if (loopEnd < loopStart)
            throw new ArgumentException(
                $"the loop ends at {loopEnd}, before it starts at {loopStart}"
            );

        return
        [
            Text(xml, clip, "Name", changes.Name),
            Whole(xml, clip, "Color", changes.Color),
            Real(xml, clip, "CurrentStart", changes.Start),
            Real(xml, clip, "CurrentEnd", changes.End),
            loop is null ? null : Real(xml, loop, "LoopStart", changes.LoopStart),
            loop is null ? null : Real(xml, loop, "LoopEnd", changes.LoopEnd),
            loop is null ? null : Real(xml, loop, "StartRelative", changes.StartOffset),
            loop is null ? null : Flag(xml, loop, "LoopOn", changes.IsLooped),
            Flag(xml, clip, "Disabled", changes.IsDisabled),
            TimeFollowsStart(xml, clip, changes.Start, oldStart),
        ];
    }

    /// <summary>Refuses a new start or end that leaves the clip no length.</summary>
    private static void CheckLength(double start, double end, double? changed)
    {
        if (end < start || (end == start && changed is not null))
            throw new ArgumentException($"the clip ends at {end}, not after it starts at {start}");
    }

    /// <summary>
    /// The clip's <c>Fades</c> when <paramref name="changes"/> sets a fade or crossfade, which the clip
    /// must then have in full; null when it sets none. A clip without them is refused rather than given
    /// XML it never had.
    /// </summary>
    private static XmlNode? FadesFor(SetXml xml, XmlNode clip, ClipChanges changes)
    {
        (string Name, bool Wanted)[] fields =
        [
            ("FadeInLength", changes.FadeInLength is not null),
            ("FadeOutLength", changes.FadeOutLength is not null),
            ("CrossfadeInState", changes.CrossfadeIn is not null),
        ];

        if (!fields.Any(f => f.Wanted))
            return null;

        var fades = Required(xml, clip, "Fades", "a fade or crossfade");

        foreach (var (name, _) in fields.Where(f => f.Wanted))
            Required(xml, fades, name, "a fade or crossfade");

        return fades;
    }

    /// <summary>The element at <paramref name="path"/>, or a refusal saying the clip lacks it.</summary>
    private static XmlNode Required(SetXml xml, XmlNode from, string path, string what) =>
        xml.Find(from, path)
        ?? throw new InvalidOperationException(
            $"The clip has no <{path}>, so {what} cannot be changed: AbleKit does not add elements to a clip that lacks them."
        );

    /// <summary>An arrangement clip repeats its start as the <c>Time</c> of its element, which Live keeps in step.</summary>
    private static Splice? TimeFollowsStart(
        SetXml xml,
        XmlNode clip,
        double? newStart,
        double oldStart
    ) =>
        newStart is { } start
        && xml.AttributeSpan(clip, "Time") is var (from, to)
        && double.TryParse(
            xml.Text.AsSpan(from, to - from),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var time
        )
        && time == oldStart
            ? new Splice(from, to, SetXml.Number(start))
            : null;

    /// <summary>
    /// Points a clip at another audio file the way Live writes a kept sample's reference: the file's
    /// full path (forward slashes), the name in its relative path (its folders stay), its size, its
    /// <c>OriginalCrc</c> (CRC-16 over the first 16384 bytes, which Live uses with the size to find a
    /// moved file), its modified time, and its length and sample rate. The reference's source context is
    /// emptied. The clip's warp, loop and position are not touched: change them with
    /// <see cref="EditClip"/>.
    /// </summary>
    /// <param name="trackId">The id of the track the clip is in.</param>
    /// <param name="clipId">The clip's id.</param>
    /// <param name="audioFile">The audio file, which must exist; it is read for its size and CRC.</param>
    /// <param name="sampleRate">The file's sample rate, in Hz.</param>
    /// <param name="frames">The file's length in sample frames.</param>
    /// <exception cref="KeyNotFoundException">There is no such track or clip.</exception>
    /// <exception cref="FileNotFoundException"><paramref name="audioFile"/> is not there.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sampleRate"/> or <paramref name="frames"/> is not above 0.</exception>
    public void ReplaceClipSample(
        int trackId,
        int clipId,
        string audioFile,
        int sampleRate,
        long frames
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);

        var clip = AudioClip(trackId, clipId);

        RefuseLeader(clip, "given another sample");

        var info = new FileInfo(audioFile);

        if (!info.Exists)
            throw new FileNotFoundException("The audio file is not there.", audioFile);

        Commit(
            SampleReference(
                _xml,
                clip,
                info,
                sampleRate,
                frames,
                relative =>
                    relative.Length is 0
                        ? relative
                        : relative[..(relative.LastIndexOf('/') + 1)] + SetXml.Escape(info.Name)
            )
        );
    }

    /// <summary>
    /// The changes that make a clip's <c>SampleRef</c> describe <paramref name="info"/>, with the
    /// reference's relative path as <paramref name="relativePath"/> makes it from the one there.
    /// </summary>
    private static List<Splice?> SampleReference(
        SetXml xml,
        XmlNode clip,
        FileInfo info,
        int sampleRate,
        long frames,
        Func<string, string> relativePath
    )
    {
        var full = info.FullName.Replace('\\', '/');
        var sampleRef = xml.Need(clip, "SampleRef");
        var fileRef = xml.Need(sampleRef, "FileRef");

        List<Splice?> splices =
        [
            xml.SetValue(fileRef, "Path", SetXml.Escape(full)),
            xml.SetValue(
                fileRef,
                "RelativePath",
                relativePath(xml.ValueOf(fileRef, "RelativePath"))
            ),
            xml.SetValue(
                fileRef,
                "OriginalFileSize",
                info.Length.ToString(CultureInfo.InvariantCulture)
            ),
            xml.SetValue(
                fileRef,
                "OriginalCrc",
                Crc16(info.FullName).ToString(CultureInfo.InvariantCulture)
            ),
            xml.SetValue(
                sampleRef,
                "LastModDate",
                new DateTimeOffset(info.LastWriteTimeUtc)
                    .ToUnixTimeSeconds()
                    .ToString(CultureInfo.InvariantCulture)
            ),
            xml.SetValue(
                sampleRef,
                "DefaultDuration",
                frames.ToString(CultureInfo.InvariantCulture)
            ),
            xml.SetValue(
                sampleRef,
                "DefaultSampleRate",
                sampleRate.ToString(CultureInfo.InvariantCulture)
            ),
        ];

        if (xml.Find(sampleRef, "SourceContext") is { IsEmpty: false } context)
            splices.Add(new(context.Start, context.End, "<SourceContext />"));

        return splices;
    }

    /// <summary>Live's <c>OriginalCrc</c>: CRC-16/BUYPASS over the first 16384 bytes of the file, or all of a shorter one.</summary>
    internal static int Crc16(string file)
    {
        using var stream = new FileStream(
            file,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );
        var head = new byte[16384];
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        var crc = 0;

        for (var i = 0; i < read; i++)
        {
            crc ^= head[i] << 8;

            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 0x8000) is not 0
                    ? ((crc << 1) ^ 0x8005) & 0xFFFF
                    : (crc << 1) & 0xFFFF;
        }

        return crc;
    }

    private XmlNode AudioClip(int trackId, int clipId) =>
        Clip(trackId, clipId, "AudioClip", "audio");

    private XmlNode Clip(int trackId, int clipId, string element, string kind)
    {
        var track = TrackNode(trackId);

        return _xml.Find(track, "DeviceChain/MainSequencer") is { } sequencer
            ? Descendants(sequencer)
                .FirstOrDefault(n =>
                    n.Name == element
                    && _xml.Attribute(n, "Id") == clipId.ToString(CultureInfo.InvariantCulture)
                )
                ?? throw new KeyNotFoundException(
                    $"Track {trackId} has no {kind} clip with id {clipId}."
                )
            : throw new KeyNotFoundException(
                $"Track {trackId} has no {kind} clip with id {clipId}."
            );
    }

    /// <summary>Whether the clip is on the arrangement's timeline, and not in a session slot.</summary>
    private static bool IsArrangement(XmlNode clip) =>
        clip.Parent is { Name: "Events", Parent.Name: "ArrangerAutomation" };

    private static IEnumerable<XmlNode> Descendants(XmlNode node)
    {
        foreach (var child in node.Children)
        {
            yield return child;

            foreach (var below in Descendants(child))
                yield return below;
        }
    }

    private Splice? Text(XmlNode parent, string name, string? value) =>
        Text(_xml, parent, name, value);

    private Splice? Whole(XmlNode parent, string name, int? value) =>
        Whole(_xml, parent, name, value);

    private Splice? Real(XmlNode parent, string name, double? value) =>
        Real(_xml, parent, name, value);

    private Splice? Flag(XmlNode parent, string name, bool? value) =>
        Flag(_xml, parent, name, value);

    private static Splice? Text(SetXml xml, XmlNode parent, string name, string? value) =>
        value is null ? null : xml.SetValue(parent, name, SetXml.Escape(value));

    private static Splice? Whole(SetXml xml, XmlNode parent, string name, int? value) =>
        value is null
            ? null
            : xml.SetValue(parent, name, value.Value.ToString(CultureInfo.InvariantCulture));

    private static Splice? Real(SetXml xml, XmlNode parent, string name, double? value) =>
        value is null ? null : xml.SetValue(parent, name, SetXml.Number(value.Value));

    private static Splice? Flag(SetXml xml, XmlNode parent, string name, bool? value) =>
        value is null ? null : xml.SetValue(parent, name, value.Value ? "true" : "false");

    /// <summary>The change that puts <paramref name="markers"/> in the clip's <c>WarpMarkers</c>, one line each.</summary>
    private static Splice Markers(SetXml xml, XmlNode clip, IReadOnlyList<WarpMarker> markers)
    {
        if (markers.Count < 2)
            throw new ArgumentException($"a warp needs at least 2 markers, not {markers.Count}");

        var given = markers.Where(m => m.Id is not null).Select(m => m.Id!.Value).ToList();

        if (given.Any(id => id < 0) || given.Distinct().Count() != given.Count)
            throw new ArgumentException("warp marker ids must be 0 or more and no two the same");

        for (var i = 0; i < markers.Count; i++)
        {
            if (!double.IsFinite(markers[i].Seconds) || !double.IsFinite(markers[i].Beat))
                throw new ArgumentException($"warp marker {i} is not a finite position");

            if (
                i > 0
                && (
                    markers[i].Seconds < markers[i - 1].Seconds
                    || markers[i].Beat <= markers[i - 1].Beat
                )
            )
                throw new ArgumentException(
                    $"warp marker {i} does not come after the one before it"
                );
        }

        var node = xml.Need(clip, "WarpMarkers");
        var eol = xml.Eol;
        var outer = xml.IndentOf(node);
        var indent = node.Children.Count > 0 ? xml.IndentOf(node.Children[0]) : outer + "\t";

        // A marker without an id is numbered above every id in use, as the analysis file writer numbers it.
        var next =
            Math.Max(
                given.DefaultIfEmpty(-1).Max(),
                node.Children.Select(c =>
                        int.TryParse(xml.Attribute(c, "Id"), out var id) ? id : -1
                    )
                    .DefaultIfEmpty(-1)
                    .Max()
            ) + 1;

        var lines = new StringBuilder();

        foreach (var marker in markers)
        {
            lines
                .Append(indent)
                .Append(
                    $"<WarpMarker Id=\"{marker.Id ?? next++}\" SecTime=\"{SetXml.Number(marker.Seconds)}\" BeatTime=\"{SetXml.Number(marker.Beat)}\" />"
                )
                .Append(eol);
        }

        var inner = $"{eol}{lines}{outer}";

        return node.IsEmpty
            ? new(node.Start, node.End, $"<WarpMarkers>{inner}</WarpMarkers>")
            : new(node.StartTagEnd, node.EndTagStart, inner);
    }
}
