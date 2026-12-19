namespace AbleKit.Sets;

/// <summary>
/// A set's tempo along the arrangement, to turn beats into seconds and back. It is the opening tempo,
/// held until the first change, and then straight lines between the changes, as Live draws automation;
/// two changes on one beat are a step. After the last change the tempo stays.
/// </summary>
internal sealed class TempoMap
{
    private readonly List<(double Beat, double Bpm)> _points;

    public TempoMap(double opening, IEnumerable<TempoChange> changes) =>
        _points = [(double.NegativeInfinity, opening), .. changes.Select(c => (c.Beat, c.Bpm))];

    public static TempoMap Of(LiveSet set) => new(set.Tempo, set.TempoChanges);

    /// <summary>The tempo at <paramref name="beat"/>, in BPM; at a step, the value after it.</summary>
    public double TempoAt(double beat)
    {
        var i = _points.FindLastIndex(p => p.Beat <= beat);

        return Piece(i, beat, beat).Start;
    }

    /// <summary>The seconds from beat <paramref name="from"/> to beat <paramref name="to"/>, which is not before it.</summary>
    public double Seconds(double from, double to)
    {
        var total = 0.0;

        for (var i = 0; i < _points.Count; i++)
        {
            var (x0, x1) = (Math.Max(from, _points[i].Beat), Math.Min(to, EndOf(i)));

            if (x1 > x0)
                total += SecondsOf(Piece(i, x0, x1), x1 - x0);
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
                return x0 + left * Piece(i, x0, x0).Start / 60;

            var (ta, tb) = Piece(i, x0, end);
            var piece = SecondsOf((ta, tb), end - x0);

            if (left <= piece)
            {
                if (Math.Abs(tb - ta) < 1e-9)
                    return x0 + left * ta / 60;

                var slope = (tb - ta) / (end - x0);

                return x0 + (ta * Math.Exp(slope * left / 60) - ta) / slope;
            }

            left -= piece;
        }

        return from;
    }

    private double EndOf(int i) =>
        i + 1 < _points.Count ? _points[i + 1].Beat : double.PositiveInfinity;

    /// <summary>The tempo at the start and the end of the part of segment <paramref name="i"/> between two beats inside it.</summary>
    private (double Start, double End) Piece(int i, double x0, double x1)
    {
        if (i < 0)
            return (_points[0].Bpm, _points[0].Bpm);

        var (beat, bpm) = _points[i];
        var flat = i is 0 || i + 1 >= _points.Count || _points[i + 1].Beat <= beat;

        if (flat)
            return (bpm, bpm);

        var next = _points[i + 1];
        double At(double x) => bpm + (next.Bpm - bpm) * (x - beat) / (next.Beat - beat);

        return (At(x0), At(x1));
    }

    private static double SecondsOf((double Start, double End) tempo, double beats) =>
        Math.Abs(tempo.End - tempo.Start) < 1e-9
            ? 60 * beats / tempo.Start
            : 60 * beats / (tempo.End - tempo.Start) * Math.Log(tempo.End / tempo.Start);
}
