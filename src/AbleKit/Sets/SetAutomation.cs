namespace AbleKit.Sets;

/// <summary>
/// The bend of one segment of an automation lane, as Live writes it on a curved ramp: the two control
/// points of a cubic Bezier curve, each from 0 to 1 across the segment (x along its beats, y from the
/// value it starts at to the value it ends at). A segment without one is a straight line.
/// </summary>
/// <param name="X1">The first control point's position along the segment.</param>
/// <param name="Y1">The first control point's height between the segment's two values.</param>
/// <param name="X2">The second control point's position along the segment.</param>
/// <param name="Y2">The second control point's height between the segment's two values.</param>
public readonly record struct AutomationCurve(double X1, double Y1, double X2, double Y2);

/// <summary>A point of an automation lane.</summary>
/// <param name="Beat">Where it is, in arrangement beats; above 0.</param>
/// <param name="Value">The value from there, in the control's own units.</param>
/// <param name="Curve">The bend of the segment that starts at this point, or null for a straight line.</param>
public readonly record struct AutomationPoint(
    double Beat,
    double Value,
    AutomationCurve? Curve = null
);

/// <summary>
/// A track control that can be automated (volume, pan or a send): its value at the start of the
/// arrangement and the points after it. Between two points the value runs in a straight line, or along
/// the bend of the earlier point's <see cref="AutomationPoint.Curve"/>; two points on one beat are a step;
/// after the last point the value stays. The start is an event of its own that Live stamps far before
/// the arrangement, so the first point ramps from it: to hold the start value up to a beat, begin
/// with a point on that beat at the start value, as Live writes.
/// </summary>
/// <param name="Value">
/// The value at the start of the arrangement: the control's first automation event, or its own value
/// when it is not automated.
/// </param>
/// <param name="Points">The points after the start, in order; empty when the control is not automated.</param>
public sealed record MixerControl(double Value, IReadOnlyList<AutomationPoint> Points)
{
    /// <summary>A control that is not automated and holds <paramref name="value"/>.</summary>
    public MixerControl(double value)
        : this(value, []) { }

    /// <summary>Whether the control holds the same value and the same points as <paramref name="other"/>.</summary>
    public bool Equals(MixerControl? other) =>
        other is not null && Value.Equals(other.Value) && Points.SequenceEqual(other.Points);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Value, Points.Count);
}

/// <summary>Where a clip is in a set: its track's <see cref="SetTrack.Id"/> and its own id in that track.</summary>
/// <param name="TrackId">The id of the track the clip is in.</param>
/// <param name="ClipId">The clip's id, <see cref="SetAudioClip.Id"/>.</param>
public readonly record struct ClipReference(int TrackId, int ClipId);
