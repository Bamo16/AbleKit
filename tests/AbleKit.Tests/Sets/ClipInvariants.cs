using System.Text.RegularExpressions;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>What must hold of a set after any clip edit, and what a clip plays, for the tests of clip placement.</summary>
internal static partial class ClipInvariants
{
    [GeneratedRegex("<(?:[\\w.]*Target[s.\\d]*|Pointee) Id=\"(\\d+)\"")]
    private static partial Regex PointeeId { get; }

    [GeneratedRegex("<NextPointeeId Value=\"(\\d+)\" />")]
    private static partial Regex NextPointeeId { get; }

    /// <summary>The edited set reads back, no track has two arrangement clips that overlap, and no track repeats a clip id.</summary>
    public static void Hold(LiveSetEditor editor)
    {
        var set = editor.Set;

        foreach (var track in set.Tracks)
        {
            var spans = track
                .AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
                .Select(c => (c.Id, c.Start, c.End))
                .Concat(
                    track
                        .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
                        .Select(c => (c.Id, c.Start, c.End))
                )
                .OrderBy(s => s.Start)
                .ToList();

            for (var i = 1; i < spans.Count; i++)
                Assert.True(
                    spans[i].Start >= spans[i - 1].End - 1e-9,
                    $"track {track.Id}: clip {spans[i - 1].Id} [{spans[i - 1].Start}, {spans[i - 1].End}) overlaps clip {spans[i].Id} [{spans[i].Start}, {spans[i].End})"
                );

            Assert.All(
                spans,
                s =>
                    Assert.True(
                        s.End >= s.Start,
                        $"track {track.Id}: clip {s.Id} ends before it starts"
                    )
            );

            var ids = track
                .AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
                .Select(c => c.Id)
                .Concat(
                    track
                        .MidiClips.Where(c => c.Location is ClipLocation.Arrangement)
                        .Select(c => c.Id)
                )
                .ToList();

            Assert.Equal(ids.Count, ids.Distinct().Count());
        }

        var xml = editor.ToXml();
        var pointees = PointeeId.Matches(xml).Select(m => int.Parse(m.Groups[1].Value)).ToList();
        var next = int.Parse(NextPointeeId.Match(xml).Groups[1].Value);

        Assert.Equal(pointees.Count, pointees.Distinct().Count());
        Assert.All(
            pointees,
            p => Assert.True(p < next, $"pointee {p} is not below NextPointeeId {next}")
        );

        // The line endings stay the set's own: all CRLF or all LF.
        Assert.False(
            xml.Contains("\r\n") ? NakedLineFeed().IsMatch(xml) : xml.Contains('\r'),
            "the edit mixed line endings"
        );
    }

    [GeneratedRegex("(?<!\r)\n")]
    private static partial Regex NakedLineFeed();

    /// <summary>
    /// Where in its sample a clip plays at an arrangement beat: the loop region's start plus how far
    /// in, wrapping inside the loop with Loop on. Unwarped clips count in seconds.
    /// </summary>
    public static double? Plays(
        double start,
        double end,
        double loopStart,
        double loopEnd,
        double offset,
        bool looped,
        bool warped,
        TempoMap tempo,
        double beat
    )
    {
        if (beat < start || beat >= end)
            return null;

        var moved = warped ? beat - start : tempo.Seconds(start, beat);

        if (!looped)
            return loopStart + offset + moved;

        var length = loopEnd - loopStart;
        var at = offset + moved;

        return loopStart + (at < 0 ? at : at - length * Math.Floor(at / length));
    }

    /// <summary>The sample position every audio clip plays at each beat of a grid, by track id and beat.</summary>
    public static Dictionary<(int Track, double Beat), (int Clip, double Position)> Audio(
        LiveSet set
    )
    {
        var tempo = TempoMap.Of(set);
        Dictionary<(int, double), (int, double)> map = [];

        foreach (var track in set.Tracks)
        {
            foreach (
                var clip in track.AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
            )
            {
                for (var beat = Math.Ceiling(clip.Start * 8) / 8; beat < clip.End; beat += 0.125)
                {
                    var position = Plays(
                        clip.Start,
                        clip.End,
                        clip.LoopStart,
                        clip.LoopEnd,
                        clip.StartOffset,
                        clip.IsLooped,
                        clip.Warp.IsWarped,
                        tempo,
                        beat
                    );

                    if (position is { } p)
                        map[(track.Id, beat)] = (clip.Id, p);
                }
            }
        }

        return map;
    }

    /// <summary>The same for MIDI clips: where in the clip's own beats it plays.</summary>
    public static Dictionary<(int Track, double Beat), (int Clip, double Position)> Midi(
        LiveSet set
    )
    {
        var tempo = TempoMap.Of(set);
        Dictionary<(int, double), (int, double)> map = [];

        foreach (var track in set.Tracks)
        {
            foreach (var clip in track.MidiClips.Where(c => c.Location is ClipLocation.Arrangement))
            {
                for (var beat = Math.Ceiling(clip.Start * 8) / 8; beat < clip.End; beat += 0.125)
                {
                    var position = Plays(
                        clip.Start,
                        clip.End,
                        clip.LoopStart,
                        clip.LoopEnd,
                        clip.StartOffset,
                        clip.IsLooped,
                        warped: true,
                        tempo,
                        beat
                    );

                    if (position is { } p)
                        map[(track.Id, beat)] = (clip.Id, p);
                }
            }
        }

        return map;
    }

    /// <summary>
    /// What is left of <paramref name="before"/> after an edit plays what it played: every beat outside
    /// the spans the edit placed clips on, where a clip played, plays the same sample position, and
    /// no beat outside them gained a clip.
    /// </summary>
    public static void Preserved(
        Dictionary<(int Track, double Beat), (int Clip, double Position)> before,
        Dictionary<(int Track, double Beat), (int Clip, double Position)> after,
        params (int Track, double Start, double End)[] placed
    )
    {
        bool Inside((int Track, double Beat) key) =>
            placed.Any(p => p.Track == key.Track && key.Beat >= p.Start && key.Beat < p.End);

        foreach (var (key, was) in before.Where(b => !Inside(b.Key)))
        {
            Assert.True(
                after.TryGetValue(key, out var now),
                $"track {key.Track} stopped playing at beat {key.Beat}"
            );
            Assert.True(
                Math.Abs(now.Position - was.Position) < 1e-6,
                $"track {key.Track} at beat {key.Beat} played {was.Position} and now plays {now.Position}"
            );
        }

        foreach (var key in after.Keys.Where(k => !Inside(k)))
            Assert.True(
                before.ContainsKey(key),
                $"track {key.Track} started playing at beat {key.Beat}"
            );
    }
}
