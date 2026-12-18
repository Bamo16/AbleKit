using System.Globalization;
using System.IO.Compression;
using System.Text;
using AbleKit.Analysis;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>Reading <c>set-small.als</c>, a small made-up set with the shapes of Live 12's.</summary>
public sealed class LiveSetTests
{
    private static readonly LiveSet Small = LiveSet.Read(
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "set-small.als")
    );

    [Fact]
    public void The_set_says_what_wrote_it()
    {
        Assert.Equal("Ableton Live 12.4.1", Small.Creator);
        Assert.Equal("12.0_12401", Small.MinorVersion);
    }

    [Fact]
    public void The_opening_tempo_is_the_automation_and_not_the_stale_manual_value()
    {
        Assert.Equal(120, Small.Tempo);
        Assert.Equal([new TempoChange(32, 120), new TempoChange(32, 140.5)], Small.TempoChanges);
    }

    [Fact]
    public void Time_signatures_are_decoded_from_their_codes()
    {
        Assert.Equal(new TimeSignature(3, 4), Small.TimeSignature);
        Assert.Equal(
            [new TimeSignature(6, 8, 16), new TimeSignature(4, 4, 64)],
            Small.TimeSignatureChanges
        );
    }

    [Fact]
    public void Locators_keep_their_ids_beats_and_names()
    {
        Assert.Equal(
            [
                new SetLocator(0, 0, "Intro"),
                new SetLocator(1, 16.5, "Verse & Hook"),
                new SetLocator(2, 64, ""),
            ],
            Small.Locators
        );
    }

    [Fact]
    public void Tracks_come_in_file_order_with_their_kind_group_and_delay()
    {
        Assert.Equal(
            [
                (10, TrackKind.Group, "Group A", null, true),
                (11, TrackKind.Audio, "Drums & Bass", 10, true),
                (12, TrackKind.Audio, "Late", 10, false),
                (13, TrackKind.Midi, "Keys", null, true),
                (14, TrackKind.Return, "A Reverb", null, true),
            ],
            Small.Tracks.Select(t => (t.Id, t.Kind, t.Name, t.GroupId, t.IsOn))
        );
        Assert.Equal(new TrackDelay(-18, DelayUnit.Milliseconds), Small.Tracks[1].Delay);
        Assert.Equal(new TrackDelay(441, DelayUnit.Samples), Small.Tracks[2].Delay);
        Assert.Equal(5, Small.Tracks[1].Color);
    }

    [Fact]
    public void An_arrangement_clip_has_its_loop_pitch_gain_and_sample()
    {
        var clip = Small.Tracks[1].AudioClips[0];

        Assert.Equal(0, clip.Id);
        Assert.Equal(ClipLocation.Arrangement, clip.Location);
        Assert.Null(clip.SlotIndex);
        Assert.Equal("Loop & Chop", clip.Name);
        Assert.Equal(14, clip.Color);
        Assert.Equal((8, 24), (clip.Start, clip.End));
        Assert.Equal((2, 6, 1), (clip.LoopStart, clip.LoopEnd, clip.StartOffset));
        Assert.True(clip.IsLooped);
        Assert.False(clip.IsDisabled);
        Assert.Equal((-3, 25), (clip.PitchCoarse, clip.PitchFine));
        Assert.Equal(0.5, clip.Gain);
        Assert.Equal(-6.02, clip.GainDecibels, 2);
        Assert.Equal("C:/Samples/Break.wav", clip.SamplePath);
    }

    [Fact]
    public void A_clips_warp_keeps_the_marker_ids_and_the_hidden_last_marker()
    {
        var warp = Small.Tracks[1].AudioClips[0].Warp;

        Assert.True(warp.IsWarped);
        Assert.Equal(WarpMode.Complex, warp.Mode);
        Assert.Equal(
            [
                new WarpMarker(0, 2, 4),
                new WarpMarker(2, 6, 7),
                new WarpMarker(2.015625, 6.03125, 1),
            ],
            warp.Markers
        );
        Assert.Null(warp.NextMarkerId);
        Assert.True(warp.HasValidMarkerIds);
    }

    [Fact]
    public void A_disabled_clip_with_warp_off_is_told_from_the_first()
    {
        var clip = Small.Tracks[1].AudioClips[1];

        Assert.Equal(1, clip.Id);
        Assert.True(clip.IsDisabled);
        Assert.False(clip.IsLooped);
        Assert.False(clip.Warp.IsWarped);
        Assert.Equal(WarpMode.Beats, clip.Warp.Mode);
        Assert.Equal("C:/Samples/Pad & Strings.wav", clip.SamplePath);
    }

    [Fact]
    public void A_session_clip_is_told_from_the_arrangement_clips_and_has_no_arrangement_beat()
    {
        var clips = Small.Tracks[1].AudioClips;

        Assert.Equal(3, clips.Count);
        Assert.Equal(
            [ClipLocation.Arrangement, ClipLocation.Arrangement, ClipLocation.Session],
            clips.Select(c => c.Location)
        );
        Assert.Equal(2, clips[2].SlotIndex);
        Assert.Equal("Slot Clip", clips[2].Name);
        Assert.Null(clips[2].ArrangementBeat(1));
        Assert.Null(clips[2].ClipBeat(1));
    }

    [Fact]
    public void Midi_clips_keep_their_name_color_place_loop_and_switch()
    {
        var clips = Small.Tracks[3].MidiClips;

        Assert.Equal(2, clips.Count);
        Assert.Equal(
            ("Chords", ClipLocation.Arrangement, 4, 8),
            (clips[0].Name, clips[0].Location, clips[0].Start, clips[0].End)
        );
        Assert.Equal(
            ("Riff", ClipLocation.Session, 0),
            (clips[1].Name, clips[1].Location, clips[1].Start)
        );
        Assert.Equal(0, clips[1].SlotIndex);
        Assert.Empty(Small.Tracks[3].AudioClips);
    }

    [Fact]
    public void A_clip_beat_is_an_arrangement_beat_at_the_clip_start_less_the_loop_start_and_offset()
    {
        var looped = Small.Tracks[1].AudioClips[0];
        var plain = Small.Tracks[1].AudioClips[1];

        // The looped clip starts playing at its loop start plus the start offset, which is its start.
        Assert.Equal(8, looped.ArrangementBeat(3));
        Assert.Equal(10, looped.ArrangementBeat(5));
        Assert.Equal(36, plain.ArrangementBeat(20));
        Assert.Equal(3, looped.ClipBeat(8));
        Assert.Equal(20, plain.ClipBeat(36));
    }

    [Fact]
    public void Parsing_the_bytes_reads_the_same_set()
    {
        var bytes = File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "set-small.als")
        );

        Assert.True(LiveSet.TryParse(bytes, out var set));
        Assert.Equal(Small.Tracks.Count, set.Tracks.Count);
        Assert.Equal(Small.Locators, set.Locators);
        Assert.Equal(Small.TempoChanges, set.TempoChanges);
    }

    [Fact]
    public void A_set_is_read_while_another_program_holds_it_open()
    {
        var path = Path.Combine(Path.GetTempPath(), $"AbleKit.Tests.{Guid.NewGuid():n}.als");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "set-small.als"), path);

        try
        {
            using var held = new FileStream(
                path,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.ReadWrite
            );

            Assert.Equal(5, LiveSet.Read(path).Tracks.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_missing_file_is_not_a_set_to_try_to_read_but_is_to_read()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "AbleKit.Tests",
            Guid.NewGuid().ToString("n"),
            "none.als"
        );

        Assert.False(LiveSet.TryRead(path, out var set));
        Assert.Null(set);
        Assert.Throws<DirectoryNotFoundException>(() => LiveSet.Read(path));
    }

    [Fact]
    public void Bytes_that_are_not_gzip_are_not_a_set()
    {
        Assert.Throws<InvalidDataException>(() => LiveSet.Parse("not gzip"u8));
        Assert.False(LiveSet.TryParse("not gzip"u8, out _));
    }

    [Fact]
    public void Gzip_that_is_not_xml_is_not_a_set()
    {
        var ex = Assert.Throws<InvalidDataException>(() =>
            LiveSet.Parse(Gzip("plain text, not xml"))
        );

        Assert.StartsWith("Not a Live set AbleKit reads:", ex.Message);
    }

    [Fact]
    public void A_set_cut_short_is_not_a_set()
    {
        var bytes = File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "set-small.als")
        );

        Assert.Throws<InvalidDataException>(() => LiveSet.Parse(bytes.AsSpan(0, bytes.Length / 2)));
    }

    [Fact]
    public void A_missing_element_is_named()
    {
        var ex = Assert.Throws<InvalidDataException>(() =>
            LiveSet.Parse(
                Gzip(
                    "<Ableton Creator=\"x\" MinorVersion=\"y\"><LiveSet><Tracks /></LiveSet></Ableton>"
                )
            )
        );

        Assert.Contains("<MainTrack> is missing in <LiveSet>", ex.Message);
    }

    [Fact]
    public void A_clip_without_a_needed_element_names_the_clip_and_the_element()
    {
        var xml = Unzip().Replace("<CurrentEnd Value=\"24\" />", "");
        var ex = Assert.Throws<InvalidDataException>(() => LiveSet.Parse(Gzip(xml)));

        Assert.Contains("<CurrentEnd> is missing in <AudioClip Id=\"0\">", ex.Message);
    }

    [Fact]
    public void An_unknown_version_is_read_all_the_same()
    {
        var xml = Unzip().Replace("12.0_12401", "99.0_99999").Replace("Live 12.4.1", "Live 99.1");

        var set = LiveSet.Parse(Gzip(xml));

        Assert.Equal(("Ableton Live 99.1", "99.0_99999"), (set.Creator, set.MinorVersion));
    }

    [Fact]
    public void Numbers_are_read_with_the_invariant_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");

        try
        {
            Assert.Equal(140.5, LiveSet.Parse(Gzip(Unzip())).TempoChanges[1].Bpm);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Tempo_and_time_signature_fall_back_to_the_manual_value_when_not_automated()
    {
        var xml =
            "<Ableton Creator=\"x\" MinorVersion=\"y\"><LiveSet><Tracks />"
            + "<MainTrack><DeviceChain><Mixer>"
            + "<Tempo><Manual Value=\"98.5\" /><AutomationTarget Id=\"8\" /></Tempo>"
            + "<TimeSignature><Manual Value=\"201\" /><AutomationTarget Id=\"10\" /></TimeSignature>"
            + "</Mixer></DeviceChain></MainTrack></LiveSet></Ableton>";

        var set = LiveSet.Parse(Gzip(xml));

        Assert.Equal(98.5, set.Tempo);
        Assert.Equal(new TimeSignature(4, 4), set.TimeSignature);
        Assert.Empty(set.TempoChanges);
        Assert.Empty(set.TimeSignatureChanges);
        Assert.Empty(set.Locators);
        Assert.Empty(set.Tracks);
    }

    private static string Unzip()
    {
        using var file = File.OpenRead(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "set-small.als")
        );
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);

        return reader.ReadToEnd();
    }

    private static byte[] Gzip(string xml)
    {
        using var memory = new MemoryStream();

        using (var gzip = new GZipStream(memory, CompressionLevel.Fastest))
            gzip.Write(Encoding.UTF8.GetBytes(xml));

        return memory.ToArray();
    }
}
