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

    [Fact]
    public void A_clip_with_loop_off_ends_its_loop_where_it_is_cut_off()
    {
        var editor = LiveSetEditor.Create();
        var midi = editor.AddTrack(TrackKind.Midi, 0);
        var audio = editor.AddTrack(TrackKind.Audio, 1);
        var file = Path.Combine(_folder, "Kick.wav");
        File.WriteAllBytes(file, new byte[100]);
        var notes = editor.AddMidiClip(midi, 0, 16, "A").ClipIds[0];
        editor.EditMidiClip(midi, notes, new() { IsLooped = false });

        // 10 seconds at 120 BPM: 20 beats, unwarped, so its loop counts seconds.
        var sound = editor.AddAudioClip(audio, file, 0, 44100, 441000).ClipIds[0];

        editor.AddMidiClip(midi, 8, 16, "B");
        editor.AddAudioClip(audio, file, 8, 44100, 441000);

        Assert.Equal(8, editor.Set.Tracks[0].MidiClips.Single(c => c.Id == notes).LoopEnd);
        Assert.Equal(4, editor.Set.Tracks[1].AudioClips.Single(c => c.Id == sound).LoopEnd);
    }

    [Fact]
    public void An_edit_cannot_leave_a_clip_with_no_length()
    {
        var editor = LiveSetEditor.Create();
        var midi = editor.AddTrack(TrackKind.Midi, 0);
        var audio = editor.AddTrack(TrackKind.Audio, 1);
        var file = Path.Combine(_folder, "Kick.wav");
        File.WriteAllBytes(file, new byte[100]);
        var notes = editor.AddMidiClip(midi, 4, 8, "A").ClipIds[0];
        var sound = editor.AddAudioClip(audio, file, 4, 44100, 441000).ClipIds[0];
        var before = editor.ToXml();

        Assert.Throws<ArgumentException>(() => editor.EditMidiClip(midi, notes, new() { End = 4 }));
        Assert.Throws<ArgumentException>(() => editor.EditClip(audio, sound, new() { Start = 24 }));
        Assert.Equal(before, editor.ToXml());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Saving_into_another_folder_keeps_each_sample_findable_from_there(bool project)
    {
        var song = Directory.CreateDirectory(Path.Combine(_folder, "Song")).FullName;
        Directory.CreateDirectory(Path.Combine(song, "Ableton Project Info"));
        Directory.CreateDirectory(Path.Combine(song, "Samples"));
        var file = Path.Combine(song, "Samples", "Kick.wav");
        File.WriteAllBytes(file, new byte[100]);
        var first = LiveSetEditor.Create();
        first.SaveAs(Path.Combine(song, "Song.als"));
        var audio = first.AddTrack(TrackKind.Audio, 0);
        first.AddAudioClip(audio, file, 0, 44100, 441000);
        first.Save("Test");
        var other = Directory.CreateDirectory(Path.Combine(_folder, "Other")).FullName;

        if (project)
            Directory.CreateDirectory(Path.Combine(other, "Ableton Project Info"));

        first.SaveAs(Path.Combine(other, "Copy.als"));

        var xml = SetText.Unzip(File.ReadAllBytes(Path.Combine(other, "Copy.als")));
        Assert.Contains("<RelativePathType Value=\"1\" />\n", xml.Replace("\r\n", "\n"));
        Assert.Contains("<RelativePath Value=\"../Song/Samples/Kick.wav\" />", xml);
        Assert.Contains("../Song/Samples/Kick.wav", first.ToXml());
    }
}
