namespace AbleKit.Sets;

/// <summary>
/// A set's tempo along the arrangement, to turn beats into seconds and back. It follows the automation
/// events as written: straight lines between them, as Live draws it, and two changes on one beat are a
/// step. The opening tempo is an event too, which Live stamps at <see cref="OpeningBeat"/>, so it ramps
/// to the first change unless a hold (the opening tempo again at the first change's beat) comes first.
/// After the last change the tempo stays.
/// </summary>
internal sealed class TempoMap
{
    /// <summary>Where Live stamps a set's opening tempo event, far before the start.</summary>
    public const double OpeningBeat = -63072000;

    private readonly List<(double Beat, double Bpm)> _points;

    public TempoMap(double opening, IEnumerable<TempoChange> changes) =>
        _points = [
            (double.NegativeInfinity, opening),
            (OpeningBeat, opening),
            .. changes.Select(c => (c.Beat, c.Bpm)),
        ];

    public static TempoMap Of(LiveSet set) => new(set.Tempo, set.TempoChanges);

    /// <summary>The tempo at <paramref name="beat"/>, in BPM; at a step, the value after it.</summary>
    public double TempoAt(double beat)
    {
        var i = _points.FindLastIndex(p => p.Beat <= beat);

        return Piece(i, beat).Start;
    }

    /// <summary>The seconds from beat <paramref name="from"/> to beat <paramref name="to"/>, which is not before it.</summary>
    public double Seconds(double from, double to)
    {
        var total = 0.0;

        for (var i = 0; i < _points.Count; i++)
        {
            var (x0, x1) = (Math.Max(from, _points[i].Beat), Math.Min(to, EndOf(i)));

            if (x1 > x0)
            {
                var (start, slope) = Piece(i, x0);

                total += SecondsOf(start, slope, x1 - x0);
            }
        }

        return total;
    }

    /// <summary>The beat that is <paramref name="seconds"/> after beat <paramref name="from"/>.</summary>
    public double BeatAfter(double from, double seconds)
    {
        var left = seconds;

        for (var i = 0; i < _points.Count; i++)
        {
            var end = EndOf(i);

            if (end <= from)
                continue;

            var x0 = Math.Max(from, _points[i].Beat);

            // The last segment never ends, and holds its tempo.
            if (double.IsInfinity(end))
                return x0 + left * Piece(i, x0).Start / 60;

            var (ta, slope) = Piece(i, x0);
            var piece = SecondsOf(ta, slope, end - x0);

            if (left <= piece)
            {
                if (slope is 0)
                    return x0 + left * ta / 60;

                return x0 + ta * double.ExpM1(slope * left / 60) / slope;
            }

            left -= piece;
        }

        return from;
    }

    private double EndOf(int i) =>
        i + 1 < _points.Count ? _points[i + 1].Beat : double.PositiveInfinity;

    /// <summary>The tempo at beat <paramref name="x"/>, inside segment <paramref name="i"/>, and its change per beat there.</summary>
    private (double Start, double Slope) Piece(int i, double x)
    {
        if (i < 0)
            return (_points[0].Bpm, 0);

        var (beat, bpm) = _points[i];
        var flat = i is 0 || i + 1 >= _points.Count || _points[i + 1].Beat <= beat;

        if (flat)
            return (bpm, 0);

        var next = _points[i + 1];
        var slope = (next.Bpm - bpm) / (next.Beat - beat);

        return (bpm + slope * (x - beat), slope);
    }

    /// <summary>The seconds over <paramref name="beats"/> that start at a tempo and change by <paramref name="slope"/> BPM per beat.</summary>
    private static double SecondsOf(double start, double slope, double beats)
    {
        // 60 * beats / (end - start) * ln(end / start), arranged so a nearly flat ramp loses nothing.
        var x = slope * beats / start;

        return 60 * beats / start * (x is 0 ? 1 : double.LogP1(x) / x);
    }
}
