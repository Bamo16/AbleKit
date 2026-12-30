using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>A tempo edit moves the end of a clip with Warp off, which plays seconds, as Live does.</summary>
public sealed class UnwarpedTempoTests : IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        "AbleKit.Tests",
        Guid.NewGuid().ToString("n")
    );

    public UnwarpedTempoTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);

        GC.SuppressFinalize(this);
    }

    /// <summary>A set at 120 BPM with 2 second unwarped clips, 4 beats each, at these beats.</summary>
    private (LiveSetEditor Editor, int Track) Set(params double[] starts)
    {
        var file = Path.Combine(_folder, "Two seconds.wav");
        File.WriteAllBytes(file, new byte[100]);
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Audio, 0);

        foreach (var start in starts)
            editor.AddAudioClip(track, file, start, 44100, 88200);

        return (editor, track);
    }

    private static List<SetAudioClip> Clips(LiveSetEditor editor) =>
        [.. editor.Set.Tracks[0].AudioClips.OrderBy(c => c.Start)];

    [Fact]
    public void A_ramp_ends_the_clip_where_Live_ends_it()
    {
        var (editor, _) = Set(0);

        // The ramps of the check set S4, whose clip Live saved with CurrentEnd 4.3983170475357971.
        editor.ReplaceTempoChanges([
            .. Enumerable.Range(1, 8).Select(i => new TempoChange(2 * i, i % 2 is 1 ? 150 : 100)),
        ]);

        var clip = Assert.Single(Clips(editor));
        // Exact integration gives 4.39659, 1 ms short of Live's figure.
        Assert.Equal(4.3983170475357971, clip.End, 0.002);
        Assert.Equal(2, clip.LoopEnd);
        ClipInvariants.Hold(editor);
    }

    [Fact]
    public void A_slower_tempo_ends_the_clip_earlier_and_keeps_its_loop()
    {
        var (editor, _) = Set(0, 4);

        editor.SetTempo(60);

        var clips = Clips(editor);
        Assert.Equal((2d, 6d), (clips[0].End, clips[1].End));
        Assert.Equal((2d, 2d), (clips[0].LoopEnd, clips[1].LoopEnd));
    }

    [Fact]
    public void A_faster_tempo_trims_a_clip_at_the_next_ones_start()
    {
        var (editor, _) = Set(0, 4);

        editor.SetTempo(240);

        var clips = Clips(editor);
        Assert.Equal((4d, 12d), (clips[0].End, clips[1].End));

        // 4 beats at 240 BPM are 1 of the 2 seconds; the last clip has room and keeps both.
        Assert.Equal((1d, 2d), (clips[0].LoopEnd, clips[1].LoopEnd));
        ClipInvariants.Hold(editor);
    }
}
