using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>With Loop off a clip's loop ends where the clip does, and an unwarped clip keeps its seconds.</summary>
public sealed class LoopOffLengthTests : IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        "AbleKit.Tests",
        Guid.NewGuid().ToString("n")
    );

    public LoopOffLengthTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);

        GC.SuppressFinalize(this);
    }

    private string Sound()
    {
        var file = Path.Combine(_folder, "Two seconds.wav");
        File.WriteAllBytes(file, new byte[100]);

        return file;
    }

    [Theory]
    [InlineData(6, 3)]
    [InlineData(2, 1)]
    public void Resizing_an_unwarped_clip_moves_its_loop_end_in_seconds(double end, double loopEnd)
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Audio, 0);
        var clip = editor.AddAudioClip(track, Sound(), 0, 44100, 88200).ClipIds[0];

        editor.EditClip(track, clip, new() { End = end });

        Assert.Equal(loopEnd, editor.Set.Tracks[0].AudioClips[0].LoopEnd);
    }

    [Fact]
    public void Resizing_a_midi_clip_with_loop_off_moves_its_loop_end_unless_one_is_given()
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0);
        var clip = editor.AddMidiClip(track, 0, 4, "A").ClipIds[0];
        editor.EditMidiClip(track, clip, new() { IsLooped = false });

        editor.EditMidiClip(track, clip, new() { End = 8 });
        Assert.Equal(8, editor.Set.Tracks[0].MidiClips[0].LoopEnd);

        editor.EditMidiClip(track, clip, new() { Start = 2 });
        Assert.Equal(6, editor.Set.Tracks[0].MidiClips[0].LoopEnd);

        editor.EditMidiClip(track, clip, new() { End = 6, LoopEnd = 16 });
        Assert.Equal(16, editor.Set.Tracks[0].MidiClips[0].LoopEnd);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unwarped_clip_moved_or_copied_into_another_tempo_keeps_its_seconds(bool copy)
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Audio, 0);
        var clip = editor.AddAudioClip(track, Sound(), 0, 44100, 88200).ClipIds[0];
        editor.ReplaceTempoChanges([new(8, 120), new(8, 240)]);

        var result = copy
            ? editor.DuplicateClip(track, clip, 16)
            : editor.MoveClip(track, clip, 16);

        var placed = editor.Set.Tracks[0].AudioClips.Single(c => c.Id == result.ClipIds[0]);
        Assert.Equal((16d, 24d, 2d), (placed.Start, placed.End, placed.LoopEnd));
    }
}
