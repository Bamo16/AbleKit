using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AbleKit.Sets;

public sealed partial class LiveSetEditor
{
    /// <summary>The time Live stamps on a control's first automation event, far before the arrangement.</summary>
    private const string BeforeEverything = "-63072000";

    /// <summary>The latest beat a point can sit on: Live's own start time, mirrored.</summary>
    private const double LastBeat = 63072000;

    [GeneratedRegex("""<(?:Float|Enum|Bool)Event Id="(\d+)""")]
    private static partial Regex EventId { get; }

    /// <summary>
    /// Replaces the whole list of tempo changes after the opening tempo (<see cref="LiveSet.TempoChanges"/>),
    /// which stays as it is. A jump is two changes on one beat, and between two changes on different beats
    /// the tempo runs in a straight line, from the opening tempo too: to hold the opening tempo up to a
    /// beat, start with a change to it on that beat, as Live writes. The changes are written as given, so
    /// the set reads back with the same list. The main track's tempo value is set to agree with the
    /// opening event. A list equal to the one the set has changes nothing.
    /// </summary>
    /// <remarks>
    /// An arrangement clip with Warp off plays seconds, so its end in beats follows the tempo, as in
    /// Live: the edit moves it. One that would reach into the next clip is cut off at that clip's start,
    /// with its loop end moved to match and no fade out, and setting the tempo back does not bring the
    /// cut part back. In a set with curved tempo ramps (<see cref="LiveSet.HasCurvedTempo"/>) no end is
    /// moved: open and save it in Live. Over a straight ramp the end can differ from Live's by a few
    /// thousandths of a beat.
    /// </remarks>
    /// <returns>
    /// The clips cut off at the next clip's start, each with its old and new end; empty when no audio was
    /// cut. A clip that only ends earlier or later is not listed.
    /// </returns>
    /// <param name="changes">The changes, in order, each on a beat above 0.</param>
    /// <exception cref="ArgumentException">
    /// A beat is not finite, is 0 or less, or comes before the one before it, or a tempo is outside 20
    /// to 999 BPM.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A clip leads the set's tempo (<see cref="LiveSet.TempoLeader"/>), or the tempo automation has
    /// curved ramps (<see cref="LiveSet.HasCurvedTempo"/>), which a list of straight ones would flatten.
    /// </exception>
    public IReadOnlyList<ClipTrim> ReplaceTempoChanges(IReadOnlyList<TempoChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        RefuseWhileLed("tempo edits");

        double? last = null;

        foreach (var (beat, bpm) in changes)
        {
            CheckBeat(beat, last, nameof(changes));
            last = beat;

            if (!(bpm is >= 20 and <= 999))
                throw new ArgumentException(
                    $"a tempo of {bpm} is outside 20 to 999 BPM",
                    nameof(changes)
                );
        }

        var main = _xml.Need(LiveSetNode(), "MainTrack");
        var control = _xml.Need(main, "DeviceChain/Mixer/Tempo");
        var lane = ReadLane(main, control);
        var wanted = changes.Select(c => new AutomationPoint(c.Beat, c.Bpm)).ToList();

        if (!lane.Curved && lane.Points.SequenceEqual(wanted))
            return [];

        if (lane.Curved)
            throw new InvalidOperationException(
                "The tempo automation has curved ramps, which AbleKit does not write: replacing the changes would flatten them. Nothing was changed."
            );

        return CommitTempo(
            WriteLane(main, control, lane, "FloatEvent", lane.Opening, wanted, true),
            lane.Opening,
            changes
        );
    }

    /// <summary>
    /// Replaces the whole list of time signature changes after the opening time signature
    /// (<see cref="LiveSet.TimeSignatureChanges"/>), which stays as it is. The main track's value is set
    /// to agree with the opening event. A list equal to the one the set has changes nothing.
    /// A change in the middle of a bar is written as given: Live's own editing may not allow this; not checked.
    /// </summary>
    /// <param name="changes">The changes, in order, each with its beat in <see cref="Analysis.TimeSignature.Time"/>.</param>
    /// <exception cref="ArgumentException">
    /// A numerator is outside 1 to 99, a denominator is not 1, 2, 4, 8 or 16, or a beat is not finite,
    /// is 0 or less, or is not after the one before it.
    /// </exception>
    public void ReplaceTimeSignatureChanges(IReadOnlyList<Analysis.TimeSignature> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        double? last = null;
        List<AutomationPoint> wanted = [];

        foreach (var change in changes)
        {
            CheckBeat(change.Time, last, nameof(changes));

            if (change.Time == last)
                throw new ArgumentException(
                    $"two time signatures start on beat {change.Time}",
                    nameof(changes)
                );

            if (change.Numerator is < 1 or > 99)
                throw new ArgumentException(
                    $"a numerator of {change.Numerator} is outside 1 to 99",
                    nameof(changes)
                );

            if (change.Denominator is not (1 or 2 or 4 or 8 or 16))
                throw new ArgumentException(
                    $"a denominator of {change.Denominator} is not 1, 2, 4, 8 or 16",
                    nameof(changes)
                );

            last = change.Time;
            wanted.Add(new(change.Time, change.Numerator - 1 + 99 * int.Log2(change.Denominator)));
        }

        var main = _xml.Need(LiveSetNode(), "MainTrack");
        var control = _xml.Need(main, "DeviceChain/Mixer/TimeSignature");
        var lane = ReadLane(main, control);

        if (lane.Points.SequenceEqual(wanted))
            return;

        Commit(WriteLane(main, control, lane, "EnumEvent", lane.Opening, wanted, true));
    }

    /// <summary>
    /// Replaces a track's volume and its automation, as <see cref="SetTrack.Volume"/> reads them. The
    /// value is a gain factor from the control's own range, 0.0003162277571 (-70 dB) to 1.99526238 (+6 dB),
    /// where 1 is 0 dB; see docs/set-mixer-automation.md. With no points the control is not automated
    /// afterwards. A control equal to the one the track has changes nothing.
    /// </summary>
    /// <param name="trackId">The track's id.</param>
    /// <param name="volume">The new value and points.</param>
    /// <exception cref="KeyNotFoundException">There is no track with this id.</exception>
    /// <exception cref="ArgumentException">A value is outside the control's range, or a beat is not finite, is 0 or less, or comes before the one before it.</exception>
    public void ReplaceVolumeAutomation(int trackId, MixerControl volume)
    {
        var track = TrackNode(trackId);

        ReplaceControl(track, _xml.Need(track, "DeviceChain/Mixer/Volume"), volume, 0, 2);
    }

    /// <summary>
    /// Replaces a track's pan and its automation, as <see cref="SetTrack.Pan"/> reads them. The value runs
    /// from -1 (left) to 1 (right), 0 in the centre. With no points the control is not automated
    /// afterwards. A control equal to the one the track has changes nothing.
    /// </summary>
    /// <param name="trackId">The track's id.</param>
    /// <param name="pan">The new value and points.</param>
    /// <exception cref="KeyNotFoundException">There is no track with this id.</exception>
    /// <exception cref="ArgumentException">A value is outside -1 to 1, or a beat is not finite, is 0 or less, or comes before the one before it.</exception>
    public void ReplacePanAutomation(int trackId, MixerControl pan)
    {
        var track = TrackNode(trackId);

        ReplaceControl(track, _xml.Need(track, "DeviceChain/Mixer/Pan"), pan, -1, 1);
    }

    /// <summary>
    /// Replaces one of a track's sends and its automation, as <see cref="SetTrack.Sends"/> reads them.
    /// The value is a gain factor from 0.0003162277571 (the bottom, shown as -inf) to 1 (0 dB). With no
    /// points the control is not automated afterwards. A control equal to the one the track has changes
    /// nothing.
    /// </summary>
    /// <param name="trackId">The track's id.</param>
    /// <param name="sendIndex">Which send: 0 for the first, the one to the first return track.</param>
    /// <param name="send">The new value and points.</param>
    /// <exception cref="KeyNotFoundException">There is no track with this id, or it has no send at this index.</exception>
    /// <exception cref="ArgumentException">A value is outside the control's range, or a beat is not finite, is 0 or less, or comes before the one before it.</exception>
    public void ReplaceSendAutomation(int trackId, int sendIndex, MixerControl send)
    {
        var track = TrackNode(trackId);
        var holders = _xml.Find(track, "DeviceChain/Mixer/Sends")?.Children ?? [];

        if (sendIndex < 0 || sendIndex >= holders.Count)
            throw new KeyNotFoundException(
                $"Track {trackId} has no send {sendIndex}; it has {holders.Count}."
            );

        ReplaceControl(track, _xml.Need(holders[sendIndex], "Send"), send, 0, 2);
    }

    private void ReplaceControl(
        XmlNode track,
        XmlNode control,
        MixerControl wanted,
        double lowest,
        double highest
    )
    {
        ArgumentNullException.ThrowIfNull(wanted);

        var lane = ReadLane(track, control);

        if (lane.Opening.Equals(wanted.Value) && lane.Points.SequenceEqual(wanted.Points))
            return;

        // The range the control states for itself, which Live clamps to; the given one when it states none.
        if (_xml.Find(control, "MidiControllerRange") is { } range)
        {
            lowest = _xml.NumberOf(range, "Min");
            highest = _xml.NumberOf(range, "Max");
        }

        CheckValue(wanted.Value, lowest, highest);

        double? last = null;

        foreach (var point in wanted.Points)
        {
            CheckBeat(point.Beat, last, nameof(wanted));
            last = point.Beat;
            CheckValue(point.Value, lowest, highest);

            if (
                point.Curve is { } c
                && !(
                    double.IsFinite(c.X1)
                    && double.IsFinite(c.Y1)
                    && double.IsFinite(c.X2)
                    && double.IsFinite(c.Y2)
                    && c.X1 is >= 0 and <= 1
                    && c.X2 is >= 0 and <= 1
                )
            )
                throw new ArgumentException(
                    "a curve's control points are not finite, or their x is outside 0 to 1",
                    nameof(wanted)
                );
        }

        Commit(
            WriteLane(track, control, lane, "FloatEvent", wanted.Value, [.. wanted.Points], false)
        );
    }

    private static void CheckValue(double value, double lowest, double highest)
    {
        // The range Live states is a rounded decimal of the real bound, so allow a hair either side.
        var slack = 1e-6 * Math.Max(Math.Abs(lowest), Math.Abs(highest));

        if (!(value >= lowest - slack && value <= highest + slack))
            throw new ArgumentException(
                $"a value of {value.ToString(CultureInfo.InvariantCulture)} is outside the control's range, {lowest.ToString(CultureInfo.InvariantCulture)} to {highest.ToString(CultureInfo.InvariantCulture)}"
            );
    }

    private static void CheckBeat(double beat, double? previous, string name)
    {
        if (!double.IsFinite(beat) || beat <= 0 || beat >= LastBeat)
            throw new ArgumentException(
                $"a beat of {beat.ToString(CultureInfo.InvariantCulture)} is not above 0 and below {LastBeat}",
                name
            );

        if (beat < previous)
            throw new ArgumentException(
                $"a beat of {beat.ToString(CultureInfo.InvariantCulture)} comes before the one before it, {previous?.ToString(CultureInfo.InvariantCulture)}",
                name
            );
    }

    /// <summary>A control's automation as the text holds it, read as <see cref="LiveSet"/> reads it.</summary>
    private sealed record AutomationLane(
        double Opening,
        List<AutomationPoint> Points,
        bool Curved,
        XmlNode? Envelope,
        List<XmlNode> EventNodes,
        string? OpeningTime
    );

    private AutomationLane ReadLane(XmlNode owner, XmlNode control)
    {
        var target = _xml.Attribute(_xml.Need(control, "AutomationTarget"), "Id");
        var container = _xml.Find(owner, "AutomationEnvelopes/Envelopes");
        var envelope = container?.Children.FirstOrDefault(e =>
            e.Name == "AutomationEnvelope"
            && _xml.Find(e, "EnvelopeTarget/PointeeId") is { } p
            && _xml.Attribute(p, "Value") == target
        );
        var nodes = envelope is null
            ? []
            : _xml.Find(envelope, "Automation/Events")?.Children ?? [];

        var events = nodes
            .Select(n =>
                (
                    Node: n,
                    Point: new AutomationPoint(
                        Real(_xml.Attribute(n, "Time")),
                        Real(_xml.Attribute(n, "Value")),
                        CurveOf(n)
                    )
                )
            )
            .OrderBy(e => e.Point.Beat)
            .ToList();
        var at = events.FindLastIndex(e => e.Point.Beat <= 0);

        return new(
            at >= 0 ? events[at].Point.Value : _xml.NumberOf(control, "Manual"),
            [.. events.Skip(at + 1).Select(e => e.Point)],
            events.Any(e => e.Point.Curve is not null),
            envelope,
            [.. nodes],
            events.Count > 0 && events[0].Point.Beat <= 0
                ? _xml.Attribute(events[0].Node, "Time")
                : null
        );
    }

    private AutomationCurve? CurveOf(XmlNode e) =>
        _xml.Attribute(e, "CurveControl1X") is null
            ? null
            : new(
                Real(_xml.Attribute(e, "CurveControl1X")),
                Real(_xml.Attribute(e, "CurveControl1Y")),
                Real(_xml.Attribute(e, "CurveControl2X")),
                Real(_xml.Attribute(e, "CurveControl2Y"))
            );

    /// <summary>
    /// The changes that give a control the opening value and the points: its manual value and the
    /// events of its envelope, which is made when it has none and there are points, and dropped when it
    /// has one and there are none, unless <paramref name="keepEnvelope"/> (the main track's controls always have one).
    /// </summary>
    private List<Splice?> WriteLane(
        XmlNode owner,
        XmlNode control,
        AutomationLane lane,
        string tag,
        double opening,
        List<AutomationPoint> points,
        bool keepEnvelope
    )
    {
        List<Splice?> splices = [_xml.SetValue(control, "Manual", SetXml.Number(opening))];

        if (lane.Envelope is null && points.Count is 0 && !keepEnvelope)
            return splices;

        var specs = new List<(string Time, double Value, AutomationCurve? Curve)>
        {
            (lane.OpeningTime ?? BeforeEverything, opening, null),
        };

        specs.AddRange(points.Select(p => (SetXml.Number(p.Beat), p.Value, p.Curve)));

        // Live numbers events from the same counter as the targets, so no two share an id: an event keeps
        // the id it has only while no target and no other event holds it; any other gets the next one.
        var live = LiveSetNode();
        var next = int.Parse(_xml.ValueOf(live, "NextPointeeId"), CultureInfo.InvariantCulture);
        var first = next;
        var own = lane.EventNodes.Select(n => _xml.Attribute(n, "Id") ?? "0").ToList();
        var taken = new HashSet<string>(
            IdAttribute
                .Matches(_xml.Text)
                .Where(m => IsPointee(m.Groups[1].Value))
                .Select(m => m.Groups[3].Value)
        );
        var elsewhere = new HashSet<string>(
            EventId
                .Matches(_xml.Text)
                .Select(m => m.Groups[1].Value)
                .GroupBy(i => i)
                .Where(g => g.Count() > own.Count(o => o == g.Key))
                .Select(g => g.Key)
        );
        var ids = own.Select(i =>
                taken.Contains(i) || elsewhere.Contains(i) || own.Count(o => o == i) > 1 ? null : i
            )
            .ToList();
        var eol = _xml.Eol;

        void Counter()
        {
            if (next > first)
                splices.Add(
                    _xml.SetValue(
                        live,
                        "NextPointeeId",
                        next.ToString(CultureInfo.InvariantCulture)
                    )
                );
        }

        string Lines(string indent) =>
            string.Concat(
                specs.Select(
                    (s, i) =>
                        $"{indent}<{tag} Id=\"{(i < ids.Count && ids[i] is { } kept ? kept : (next++).ToString(CultureInfo.InvariantCulture))}\" Time=\"{s.Time}\" Value=\"{SetXml.Number(s.Value)}\"{CurveText(s.Curve)} />{eol}"
                )
            );

        if (lane.Envelope is { } envelope)
        {
            var events = _xml.Need(envelope, "Automation/Events");

            if (points.Count is 0 && !keepEnvelope)
            {
                var container = envelope.Parent!;

                if (container.Children.Count is 1)
                    splices.Add(new(container.Start, container.End, "<Envelopes />"));
                else
                {
                    var (start, end) = _xml.Lines(envelope);

                    splices.Add(new(start, end, ""));
                }

                return splices;
            }

            var outer = _xml.IndentOf(events);
            var indent =
                events.Children.Count > 0 ? _xml.IndentOf(events.Children[0]) : outer + "\t";
            var body = Lines(indent);

            splices.Add(
                events.IsEmpty
                    ? new(events.Start, events.End, $"<Events>{eol}{body}{outer}</Events>")
                    : new(events.StartTagEnd, events.EndTagStart, $"{eol}{body}{outer}")
            );
            Counter();

            return splices;
        }

        var list =
            _xml.Find(owner, "AutomationEnvelopes/Envelopes")
            ?? throw new InvalidDataException(
                "Not a Live set AbleKit edits: the track has no <AutomationEnvelopes>/<Envelopes>."
            );
        var listOuter = _xml.IndentOf(list);
        var at = list.Children.Count > 0 ? _xml.IndentOf(list.Children[0]) : listOuter + "\t";
        var id =
            list.Children.Select(e =>
                    int.Parse(_xml.Attribute(e, "Id") ?? "-1", CultureInfo.InvariantCulture)
                )
                .DefaultIfEmpty(-1)
                .Max() + 1;
        var target = _xml.Attribute(_xml.Need(control, "AutomationTarget"), "Id");
        var block = new StringBuilder()
            .Append($"{at}<AutomationEnvelope Id=\"{id}\">{eol}")
            .Append($"{at}\t<EnvelopeTarget>{eol}")
            .Append($"{at}\t\t<PointeeId Value=\"{target}\" />{eol}")
            .Append($"{at}\t</EnvelopeTarget>{eol}")
            .Append($"{at}\t<Automation>{eol}")
            .Append($"{at}\t\t<Events>{eol}")
            .Append(Lines(at + "\t\t\t"))
            .Append($"{at}\t\t</Events>{eol}")
            .Append($"{at}\t\t<AutomationTransformViewState>{eol}")
            .Append($"{at}\t\t\t<IsTransformPending Value=\"false\" />{eol}")
            .Append($"{at}\t\t\t<TimeAndValueTransforms />{eol}")
            .Append($"{at}\t\t</AutomationTransformViewState>{eol}")
            .Append($"{at}\t</Automation>{eol}")
            .Append($"{at}</AutomationEnvelope>{eol}")
            .ToString();

        if (list.IsEmpty)
            splices.Add(
                new(list.Start, list.End, $"<Envelopes>{eol}{block}{listOuter}</Envelopes>")
            );
        else if (list.Children.Count > 0)
        {
            var end = _xml.Lines(list.Children[^1]).End;

            splices.Add(new(end, end, block));
        }
        else
            splices.Add(new(list.StartTagEnd, list.EndTagStart, $"{eol}{block}{listOuter}"));

        Counter();

        return splices;
    }

    private static string CurveText(AutomationCurve? curve) =>
        curve is { } c
            ? $" CurveControl1X=\"{SetXml.Number(c.X1)}\" CurveControl1Y=\"{SetXml.Number(c.Y1)}\" CurveControl2X=\"{SetXml.Number(c.X2)}\" CurveControl2Y=\"{SetXml.Number(c.Y2)}\""
            : "";

    // The Leader. A clip the set's tempo follows has its tempo curve written by Live to fit it, so the
    // edits that would make the curve stop fitting are refused.

    /// <summary>Whether the clip is the one the set's tempo follows.</summary>
    private bool IsLeader(XmlNode clip) =>
        _xml.Find(clip, "IsSongTempoLeader") is { } n && _xml.Attribute(n, "Value") == "true";

    private static bool IsLeader(Entry clip) =>
        clip.Text.Has("IsSongTempoLeader") && clip.Text.IsTrue("IsSongTempoLeader");

    /// <summary>Refuses an edit of the tempo while a clip leads it.</summary>
    private void RefuseWhileLed(string what)
    {
        if (Set.TempoLeader is { } leader)
            throw new InvalidOperationException(
                $"Clip {leader.ClipId} of track {leader.TrackId} leads the set's tempo, so {what} are refused: Live writes the tempo curve itself. Nothing was changed."
            );
    }

    /// <summary>Refuses an edit that would move, rewarp or remove the Leader.</summary>
    private static void RefuseLeader(Entry clip, string what)
    {
        if (IsLeader(clip))
            throw new InvalidOperationException(LeaderMessage(clip.Id, what));
    }

    private void RefuseLeader(XmlNode clip, string what)
    {
        if (IsLeader(clip))
            throw new InvalidOperationException(
                LeaderMessage(
                    int.Parse(_xml.Attribute(clip, "Id") ?? "-1", CultureInfo.InvariantCulture),
                    what
                )
            );
    }

    private static string LeaderMessage(int clipId, string what) =>
        $"Clip {clipId} leads the set's tempo, so it cannot be {what}: the tempo curve Live wrote would no longer fit it. Nothing was changed.";
}
