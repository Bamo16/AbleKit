namespace AbleKit.Tests.Sets;

/// <summary>The lines two texts do not share: those only in the first (removed) and only in the second (added), by Myers' diff.</summary>
internal static class LineDiff
{
    public static (List<string> Removed, List<string> Added) Of(string before, string after) =>
        Of(before.Split('\n'), after.Split('\n'));

    public static (List<string> Removed, List<string> Added) Of(string[] a, string[] b)
    {
        var head = 0;

        while (head < a.Length && head < b.Length && a[head] == b[head])
            head++;

        var tail = 0;

        while (tail < a.Length - head && tail < b.Length - head && a[^(tail + 1)] == b[^(tail + 1)])
            tail++;

        var left = a[head..(a.Length - tail)];
        var right = b[head..(b.Length - tail)];
        List<string> removed = [];
        List<string> added = [];
        int n = left.Length,
            m = right.Length,
            max = n + m;

        if (max is 0)
            return (removed, added);

        var v = new int[2 * max + 2];
        var offset = max;
        List<int[]> trace = [];

        for (var d = 0; d <= max; d++)
        {
            var found = false;

            for (var k = -d; k <= d; k += 2)
            {
                var x =
                    k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])
                        ? v[offset + k + 1]
                        : v[offset + k - 1] + 1;
                var y = x - k;

                while (x < n && y < m && left[x] == right[y])
                {
                    x++;
                    y++;
                }

                v[offset + k] = x;

                if (x >= n && y >= m)
                {
                    found = true;

                    break;
                }
            }

            trace.Add(v[(offset - d)..(offset + d + 1)]);

            if (found)
                break;
        }

        int px = n,
            py = m;

        for (var d = trace.Count - 1; d > 0; d--)
        {
            var previous = trace[d - 1];
            var k = px - py;
            var up = k == -d || (k != d && previous[k - 1 + d - 1] < previous[k + 1 + d - 1]);
            var pk = up ? k + 1 : k - 1;
            var sx = previous[pk + d - 1];
            var sy = sx - pk;

            if (up)
                added.Add(right[sy]);
            else
                removed.Add(left[sx]);

            (px, py) = (sx, sy);
        }

        removed.Reverse();
        added.Reverse();

        return (removed, added);
    }
}
