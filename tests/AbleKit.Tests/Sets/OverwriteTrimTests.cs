using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>What an overwrite leaves in a clip it cuts, and lengths no edit may leave (#6).</summary>
public sealed class OverwriteTrimTests : IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        "AbleKit.Tests",
        Guid.NewGuid().ToString("n")
    );

    public OverwriteTrimTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);

        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData(-8, 4, -4)] // still before the loop: plays on into it, not wrapped
    [InlineData(-2, 6, 0)] // past the loop's end: wraps
    public void A_looped_clip_that_starts_before_its_loop_plays_the_same_when_cut_at_its_start(
        double offset,
        double cut,
        double expected
    )
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0);
        var clip = editor.AddMidiClip(track, 0, 16, "A").ClipIds[0];
        editor.EditMidiClip(track, clip, new() { LoopEnd = 4, StartOffset = offset });

        editor.AddMidiClip(track, 0, cut, "B");

        var kept = editor.Set.Tracks[0].MidiClips.Single(c => c.Id == clip);
        Assert.Equal(expected, kept.StartOffset);
    }
}
