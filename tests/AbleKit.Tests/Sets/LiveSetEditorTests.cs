using System.IO.Compression;
using System.Text;
using AbleKit.Analysis;
using AbleKit.Sets;
using Microsoft.Extensions.Time.Testing;

namespace AbleKit.Tests.Sets;

/// <summary>Editing <c>set-small.als</c>: each edit changes only the lines it names, and the set reads back with the new value.</summary>
public sealed class LiveSetEditorTests : IDisposable
{
    private static readonly string FixturePath = Path.Combine(
        AppContext.BaseDirectory,
        "Fixtures",
        "set-small.als"
    );

    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        "AbleKit.Tests",
        Guid.NewGuid().ToString("n")
    );

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void With_no_edits_the_xml_and_the_bytes_are_as_they_were()
    {
        var editor = LiveSetEditor.Open(FixturePath);

        Assert.Equal(Unzip(File.ReadAllBytes(FixturePath)), editor.ToXml());
        Assert.Equal(File.ReadAllBytes(FixturePath), editor.ToBytes());
        Assert.False(editor.IsChanged);
    }

    [Fact]
    public void Edits_that_write_what_is_already_there_change_nothing()
    {
        var editor = Fixture();
        var before = editor.ToXml();

        editor.EditClip(
            11,
            0,
            new()
            {
                Name = "Loop & Chop",
                Start = 8,
                IsLooped = true,
                Gain = 0.5,
            }
        );
        editor.EditTrack(
            11,
            new() { Name = "Drums & Bass", Delay = new(-18, DelayUnit.Milliseconds) }
        );
        editor.EditLocator(1, beat: 16.5);

        Assert.Equal(before, editor.ToXml());
        Assert.False(editor.IsChanged);
    }

    [Fact]
    public void A_clips_name_and_color_change_two_lines()
    {
        var (removed, added, set) = Edit(e =>
            e.EditClip(11, 0, new() { Name = "New \"Name\" <1>", Color = 20 })
        );

        Assert.Equal(["<Name Value=\"Loop &amp; Chop\" />", "<Color Value=\"14\" />"], removed);
        Assert.Equal(
            ["<Name Value=\"New &quot;Name&quot; &lt;1>\" />", "<Color Value=\"20\" />"],
            added
        );
        Assert.Equal(
            ("New \"Name\" <1>", 20),
            (set.Tracks[1].AudioClips[0].Name, set.Tracks[1].AudioClips[0].Color)
        );
    }

    [Fact]
    public void A_clips_start_and_end_change_its_time_too()
    {
        var (removed, added, set) = Edit(e => e.EditClip(11, 0, new() { Start = 9.5, End = 30 }));

        Assert.Equal(
            [
                "<AudioClip Id=\"0\" Time=\"8\">",
                "<CurrentStart Value=\"8\" />",
                "<CurrentEnd Value=\"24\" />",
            ],
            removed
        );
        Assert.Equal(
            [
                "<AudioClip Id=\"0\" Time=\"9.5\">",
                "<CurrentStart Value=\"9.5\" />",
                "<CurrentEnd Value=\"30\" />",
            ],
            added
        );
        Assert.Equal(
            (9.5, 30),
            (set.Tracks[1].AudioClips[0].Start, set.Tracks[1].AudioClips[0].End)
        );
    }

    [Fact]
    public void A_clips_loop_changes_four_lines()
    {
        var (removed, added, set) = Edit(e =>
            e.EditClip(
                11,
                0,
                new()
                {
                    LoopStart = 1,
                    LoopEnd = 7.25,
                    StartOffset = 0.5,
                    IsLooped = false,
                }
            )
        );

        Assert.Equal(
            [
                "<LoopStart Value=\"2\" />",
                "<LoopEnd Value=\"6\" />",
                "<StartRelative Value=\"1\" />",
                "<LoopOn Value=\"true\" />",
            ],
            removed
        );
        Assert.Equal(
            [
                "<LoopStart Value=\"1\" />",
                "<LoopEnd Value=\"7.25\" />",
                "<StartRelative Value=\"0.5\" />",
                "<LoopOn Value=\"false\" />",
            ],
            added
        );

        var clip = set.Tracks[1].AudioClips[0];

        Assert.Equal(
            (1, 7.25, 0.5, false),
            (clip.LoopStart, clip.LoopEnd, clip.StartOffset, clip.IsLooped)
        );
    }

    [Fact]
    public void A_clips_switches_gain_and_pitch_change_one_line_each()
    {
        var (removed, added, set) = Edit(e =>
            e.EditClip(
                11,
                1,
                new()
                {
                    IsDisabled = false,
                    IsWarped = true,
                    WarpMode = WarpMode.Tones,
                    Gain = 1.25,
                    PitchCoarse = 7,
                    PitchFine = -12.5,
                }
            )
        );

        Assert.Equal(
            [
                "<Disabled Value=\"true\" />",
                "<IsWarped Value=\"false\" />",
                "<WarpMode Value=\"0\" />",
                "<PitchCoarse Value=\"0\" />",
                "<PitchFine Value=\"0\" />",
                "<SampleVolume Value=\"1\" />",
            ],
            removed
        );
        Assert.Equal(
            [
                "<Disabled Value=\"false\" />",
                "<IsWarped Value=\"true\" />",
                "<WarpMode Value=\"1\" />",
                "<PitchCoarse Value=\"7\" />",
                "<PitchFine Value=\"-12.5\" />",
                "<SampleVolume Value=\"1.25\" />",
            ],
            added
        );

        var clip = set.Tracks[1].AudioClips[1];

        Assert.Equal(
            (false, true, WarpMode.Tones, 1.25, 7, -12.5),
            (
                clip.IsDisabled,
                clip.Warp.IsWarped,
                clip.Warp.Mode,
                clip.Gain,
                clip.PitchCoarse,
                clip.PitchFine
            )
        );
    }

    [Fact]
    public void Warp_markers_are_replaced_keeping_their_ids_and_numbering_the_new_ones()
    {
        WarpMarker[] markers =
        [
            new(0, 2, 4),
            new(1.5, 4.5),
            new(2, 6, 7),
            new(2.015625, 6.03125, 1),
        ];

        var (removed, added, set) = Edit(e => e.EditClip(11, 0, new() { Markers = markers }));

        Assert.Empty(removed);
        Assert.Equal(["<WarpMarker Id=\"8\" SecTime=\"1.5\" BeatTime=\"4.5\" />"], added);
        Assert.Equal(
            [new WarpMarker(0, 2, 4), new(1.5, 4.5, 8), new(2, 6, 7), new(2.015625, 6.03125, 1)],
            set.Tracks[1].AudioClips[0].Warp.Markers
        );
    }

    [Fact]
    public void Markers_replace_the_whole_list_so_only_marker_lines_change()
    {
        var (removed, added, _) = Edit(e =>
            e.EditClip(11, 1, new() { Markers = [new(8, 16, 0), new(8.5, 17, 1)] })
        );

        Assert.Equal(
            ["<WarpMarker Id=\"1\" SecTime=\"8.015625\" BeatTime=\"16.03125\" />"],
            removed
        );
        Assert.Equal(["<WarpMarker Id=\"1\" SecTime=\"8.5\" BeatTime=\"17\" />"], added);
    }

    [Fact]
    public void A_clip_is_pointed_at_another_file_by_its_path_size_crc_and_length()
    {
        var audio = Path.Combine(_folder, "New Sample.wav");
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(audio, "123456789"u8.ToArray());
        File.SetLastWriteTimeUtc(audio, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));

        // A copy of the set beside the sample: there is no relative path from one drive to another.
        var path = Path.Combine(_folder, "set.als");
        File.Copy(FixturePath, path);

        var editor = LiveSetEditor.Open(path);
        var before = editor.ToXml();

        editor.ReplaceClipSample(11, 0, audio, 48000, 96000);

        var lines = LineDiff.Of(before, editor.ToXml());
        List<string> removed = [.. lines.Removed.Select(l => l.Trim())];
        List<string> added = [.. lines.Added.Select(l => l.Trim())];
        var set = editor.Set;

        var full = audio.Replace('\\', '/');
        Assert.Equal(
            [
                "<RelativePathType Value=\"3\" />",
                "<RelativePath Value=\"Samples/Break.wav\" />",
                "<Path Value=\"C:/Samples/Break.wav\" />",
                "<OriginalFileSize Value=\"1000\" />",
                "<OriginalCrc Value=\"1234\" />",
                "<LastModDate Value=\"1700000000\" />",
                "<SourceContext>",
                "<SourceContext Id=\"0\">",
                "<OriginalFileRef>",
                "<FileRef Id=\"0\">",
                "<Path Value=\"C:/Samples/Break.wav\" />",
                "</FileRef>",
                "</OriginalFileRef>",
                "<BrowserContentPath Value=\"userfolder:C:/Samples#Break.wav\" />",
                "</SourceContext>",
                "</SourceContext>",
                "<DefaultDuration Value=\"441000\" />",
                "<DefaultSampleRate Value=\"44100\" />",
            ],
            removed
        );
        Assert.Equal(
            [
                "<RelativePathType Value=\"1\" />",
                "<RelativePath Value=\"New Sample.wav\" />",
                $"<Path Value=\"{full}\" />",
                "<OriginalFileSize Value=\"9\" />",
                // CRC-16/BUYPASS of "123456789" is Live's checksum of a file this short; the check value is 0xFEE8.
                "<OriginalCrc Value=\"65256\" />",
                $"<LastModDate Value=\"{new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero).ToUnixTimeSeconds()}\" />",
                "<SourceContext />",
                "<DefaultDuration Value=\"96000\" />",
                "<DefaultSampleRate Value=\"48000\" />",
            ],
            added
        );
        Assert.Equal(full, set.Tracks[1].AudioClips[0].SamplePath);
    }

    [Fact]
    public void A_tracks_name_goes_to_both_name_elements_and_its_other_properties_to_one_line_each()
    {
        var (removed, added, set) = Edit(e =>
            e.EditTrack(
                12,
                new()
                {
                    Name = "Pad",
                    Color = 1,
                    IsOn = true,
                    Delay = new(-5.5, DelayUnit.Milliseconds),
                }
            )
        );

        Assert.Equal(
            [
                "<Value Value=\"441\" />",
                "<IsValueSampleBased Value=\"true\" />",
                "<EffectiveName Value=\"Late\" />",
                "<UserName Value=\"Late\" />",
                "<Color Value=\"6\" />",
                "<Manual Value=\"false\" />",
            ],
            removed
        );
        Assert.Equal(
            [
                "<Value Value=\"-5.5\" />",
                "<IsValueSampleBased Value=\"false\" />",
                "<EffectiveName Value=\"Pad\" />",
                "<UserName Value=\"Pad\" />",
                "<Color Value=\"1\" />",
                "<Manual Value=\"true\" />",
            ],
            added
        );

        var track = set.Tracks[2];

        Assert.Equal(
            ("Pad", 1, true, new TrackDelay(-5.5, DelayUnit.Milliseconds)),
            (track.Name, track.Color, track.IsOn, track.Delay)
        );
    }

    [Fact]
    public void A_delay_in_samples_is_written_with_its_unit()
    {
        var (_, added, set) = Edit(e =>
            e.EditTrack(11, new() { Delay = new(64, DelayUnit.Samples) })
        );

        Assert.Equal(["<Value Value=\"64\" />", "<IsValueSampleBased Value=\"true\" />"], added);
        Assert.Equal(new TrackDelay(64, DelayUnit.Samples), set.Tracks[1].Delay);
    }

    [Fact]
    public void A_track_moves_with_all_its_lines_and_the_highlight_follows_its_track()
    {
        var editor = Fixture();
        var before = editor.ToXml();

        editor.MoveTrack(13, 0);

        Assert.Equal([13, 10, 11, 12, 14], editor.Set.Tracks.Select(t => t.Id));
        Assert.Equal(
            Lines(before).Order(),
            Lines(editor.ToXml())
                .Where(l => !l.StartsWith("<HighlightedTrackIndex"))
                .Concat(["<HighlightedTrackIndex Value=\"2\" />"])
                .Order()
        );
        Assert.Contains("<HighlightedTrackIndex Value=\"3\" />", Lines(editor.ToXml()));

        editor.MoveTrack(13, 3);

        Assert.Equal([10, 11, 12, 13, 14], editor.Set.Tracks.Select(t => t.Id));
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void A_track_is_deleted_with_its_block()
    {
        var (removed, added, set) = Edit(e => e.RemoveTrack(13));

        Assert.Contains("<MidiTrack Id=\"13\" SelectedToolPanel=\"3\">", removed);
        Assert.Contains("<MidiClip Id=\"0\" Time=\"4\">", removed);
        Assert.Empty(added);
        Assert.Equal([10, 11, 12, 14], set.Tracks.Select(t => t.Id));
    }

    [Fact]
    public void Deleting_a_track_above_the_highlight_moves_it_up()
    {
        var editor = Fixture();
        editor.MoveTrack(13, 0);
        editor.RemoveTrack(13);

        Assert.Contains("<HighlightedTrackIndex Value=\"2\" />", Lines(editor.ToXml()));
        Assert.Equal([10, 11, 12, 14], editor.Set.Tracks.Select(t => t.Id));
    }

    [Fact]
    public void A_duplicate_has_a_new_track_id_fresh_pointee_ids_and_its_clips()
    {
        var editor = Fixture();
        var before = editor.ToXml();

        var id = editor.DuplicateTrack(11, withClips: true);

        Assert.Equal(15, id);
        Assert.Equal([10, 11, 15, 12, 13, 14], editor.Set.Tracks.Select(t => t.Id));

        var copy = editor.Set.Tracks[2];

        Assert.Equal(editor.Set.Tracks[1] with { Id = 15 }, copy, new TrackComparer());

        var (removed, added) = LineDiff.Of(before, editor.ToXml());

        Assert.Equal(
            ["<NextPointeeId Value=\"500\" />", "<HighlightedTrackIndex Value=\"2\" />"],
            removed.Select(l => l.Trim())
        );

        var addedLines = added.Select(l => l.Trim()).ToList();

        Assert.Contains("<NextPointeeId Value=\"507\" />", addedLines);
        Assert.Contains("<HighlightedTrackIndex Value=\"3\" />", addedLines);
        Assert.Contains("<AudioTrack Id=\"15\" SelectedToolPanel=\"3\">", addedLines);

        // Four targets in the track block and three in its clips take the fresh ids 500 to 506, in the
        // order they come; the envelope that pointed at the volume target points at the copy's.
        Assert.Contains("<PointeeId Value=\"502\" />", addedLines);

        var pointees = System
            .Text.RegularExpressions.Regex.Matches(
                editor.ToXml(),
                "<(?:\\w*Target|Pointee) Id=\"(\\d+)\""
            )
            .Select(m => int.Parse(m.Groups[1].Value))
            .ToList();

        Assert.Equal(pointees.Count, pointees.Distinct().Count());
        Assert.All(pointees, id => Assert.True(id < 507));
    }

    [Fact]
    public void A_duplicate_without_clips_holds_none_and_can_be_named()
    {
        var editor = Fixture();
        var id = editor.DuplicateTrack(11, withClips: false, "Drums 2");
        var copy = editor.Set.Tracks.Single(t => t.Id == id);

        Assert.Equal("Drums 2", copy.Name);
        Assert.Empty(copy.AudioClips);
        Assert.Equal(3, editor.Set.Tracks[1].AudioClips.Count);

        var midi = Fixture();
        var midiId = midi.DuplicateTrack(13, withClips: false);

        Assert.Empty(midi.Set.Tracks.Single(t => t.Id == midiId).MidiClips);
        Assert.Equal(2, midi.Set.Tracks.Single(t => t.Id == 13).MidiClips.Count);
    }

    [Fact]
    public void A_duplicate_without_clips_holds_none_in_its_take_lanes_either()
    {
        // A take lane as Live writes one, on the MIDI track, with a clip in it.
        const string Lanes = """
            <TakeLanes>
            <TakeLane Id="0">
            <ClipAutomation>
            <Events>
            <MidiClip Id="9" Time="0" />
            </Events>
            </ClipAutomation>
            </TakeLane>
            </TakeLanes>
            """;
        var xml = SetText.FixtureXml();
        var track = xml.IndexOf("<MidiTrack Id=\"13\"", StringComparison.Ordinal);
        var chain = xml.IndexOf("<DeviceChain>", track, StringComparison.Ordinal);
        var editor = SetText.Edit(
            xml.Insert(chain, $"<TakeLanes>\n{Lanes.Replace("\r\n", "\n")}\n</TakeLanes>\n")
        );

        editor.DuplicateTrack(13, withClips: false);

        Assert.Equal(1, editor.ToXml().Split("<MidiClip Id=\"9\"").Length - 1);
    }

    [Fact]
    public void Locators_are_added_moved_renamed_and_removed()
    {
        var editor = Fixture();
        var before = editor.ToXml();

        var id = editor.AddLocator(48, "Bridge & Out");

        Assert.Equal(3, id);
        Assert.Equal(new SetLocator(3, 48, "Bridge & Out"), editor.Set.Locators[^1]);
        Assert.Equal(7, LineDiff.Of(before, editor.ToXml()).Added.Count);

        editor.EditLocator(3, beat: 50.5);
        editor.EditLocator(3, name: "Out");
        editor.EditLocator(0, beat: 4);

        Assert.Equal(
            [
                new SetLocator(0, 4, "Intro"),
                new(1, 16.5, "Verse & Hook"),
                new(2, 64, ""),
                new(3, 50.5, "Out"),
            ],
            editor.Set.Locators
        );

        editor.RemoveLocator(3);
        editor.EditLocator(0, beat: 0);

        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void A_locator_goes_into_a_set_that_has_none()
    {
        var bare = Unzip(File.ReadAllBytes(FixturePath));
        var from = bare.IndexOf(
            "<Locators>",
            bare.IndexOf("<Locators>", StringComparison.Ordinal) + 1,
            StringComparison.Ordinal
        );
        var to = bare.IndexOf("</Locators>", from, StringComparison.Ordinal) + "</Locators>".Length;
        var editor = LiveSetEditor.Parse(Gzip(bare[..from] + "<Locators />" + bare[to..]));

        Assert.Empty(editor.Set.Locators);

        editor.AddLocator(8, "Start");

        Assert.Equal([new SetLocator(0, 8, "Start")], editor.Set.Locators);
    }

    [Fact]
    public void The_opening_tempo_is_written_to_the_manual_value_and_the_opening_event()
    {
        var (removed, added, set) = Edit(e => e.SetTempo(131.25));

        Assert.Equal(
            [
                "<FloatEvent Id=\"3\" Time=\"-63072000\" Value=\"120\" />",
                "<Manual Value=\"100\" />",
            ],
            removed
        );
        Assert.Equal(
            [
                "<FloatEvent Id=\"3\" Time=\"-63072000\" Value=\"131.25\" />",
                "<Manual Value=\"131.25\" />",
            ],
            added
        );
        Assert.Equal(131.25, set.Tempo);
        Assert.Equal([new TempoChange(32, 120), new TempoChange(32, 140.5)], set.TempoChanges);
    }

    [Fact]
    public void The_arrangement_loop_and_play_position_are_written_to_the_transport()
    {
        var editor = LiveSetEditor.Create();

        editor.SetArrangementLoop(176, 32, 184);

        var lines = Lines(editor.ToXml());

        Assert.Contains("<LoopOn Value=\"true\" />", lines);
        Assert.Contains("<LoopStart Value=\"176\" />", lines);
        Assert.Contains("<LoopLength Value=\"32\" />", lines);
        Assert.Contains("<CurrentTime Value=\"184\" />", lines);

        editor.SetArrangementLoop(8, 16);

        Assert.Contains("<CurrentTime Value=\"8\" />", Lines(editor.ToXml()));
        Assert.Throws<ArgumentException>(() => editor.SetArrangementLoop(0, 0));
        Assert.Throws<ArgumentException>(() => editor.SetArrangementLoop(-1, 4));
        Assert.Throws<ArgumentException>(() => editor.SetArrangementLoop(0, 4, double.NaN));
    }

    [Fact]
    public void The_markers_fades_and_crossfade_of_a_clip_change_one_line_each()
    {
        var (removed, added, set) = Edit(e =>
            e.EditClip(
                11,
                0,
                new()
                {
                    OutMarker = 7,
                    HiddenLoopStart = 1,
                    HiddenLoopEnd = 5,
                    FadeInLength = 0.5,
                    FadeOutLength = 2,
                    CrossfadeIn = true,
                }
            )
        );

        Assert.Equal(
            [
                "<OutMarker Value=\"6\" />",
                "<HiddenLoopStart Value=\"2\" />",
                "<HiddenLoopEnd Value=\"6\" />",
                "<FadeInLength Value=\"0.25\" />",
                "<FadeOutLength Value=\"1\" />",
                "<CrossfadeInState Value=\"0\" />",
            ],
            removed
        );
        Assert.Equal(
            [
                "<OutMarker Value=\"7\" />",
                "<HiddenLoopStart Value=\"1\" />",
                "<HiddenLoopEnd Value=\"5\" />",
                "<FadeInLength Value=\"0.5\" />",
                "<FadeOutLength Value=\"2\" />",
                "<CrossfadeInState Value=\"1\" />",
            ],
            added
        );

        var clip = set.Tracks[1].AudioClips[0];

        Assert.Equal(
            (7, 1, 5, 0.5, 2, true),
            (
                clip.OutMarker,
                clip.HiddenLoopStart,
                clip.HiddenLoopEnd,
                clip.FadeInLength,
                clip.FadeOutLength,
                clip.CrossfadeIn
            )
        );
    }

    [Fact]
    public void Fades_and_crossfade_read_from_the_set()
    {
        var clips = Fixture().Set.Tracks[1].AudioClips;

        Assert.Equal(
            [(6.0, 2.0, 6.0, 0.25, 1.0, false), (24, 16, 24, 0, 0, true), (4, 0, 4, 0, 0, false)],
            clips.Select(c =>
                (
                    c.OutMarker,
                    c.HiddenLoopStart,
                    c.HiddenLoopEnd,
                    c.FadeInLength,
                    c.FadeOutLength,
                    c.CrossfadeIn
                )
            )
        );
    }

    [Fact]
    public void A_midi_clips_name_color_position_loop_and_disabled_change_their_own_lines()
    {
        var (removed, added, set) = Edit(e =>
            e.EditMidiClip(
                13,
                0,
                new()
                {
                    Name = "Pads & <1>",
                    Color = 3,
                    Start = 5,
                    End = 10,
                    LoopStart = 1,
                    LoopEnd = 6,
                    StartOffset = 0.5,
                    IsLooped = false,
                    IsDisabled = true,
                }
            )
        );

        Assert.Equal(
            [
                "<MidiClip Id=\"0\" Time=\"4\">",
                "<CurrentStart Value=\"4\" />",
                "<CurrentEnd Value=\"8\" />",
                "<LoopStart Value=\"0\" />",
                "<LoopEnd Value=\"4\" />",
                "<StartRelative Value=\"0\" />",
                "<LoopOn Value=\"true\" />",
                "<Name Value=\"Chords\" />",
                "<Color Value=\"7\" />",
                "<Disabled Value=\"false\" />",
            ],
            removed
        );
        Assert.Equal(10, added.Count);
        Assert.Contains("<Name Value=\"Pads &amp; &lt;1>\" />", added);

        Assert.Equal(
            ("Pads & <1>", 3, 5, 10, 1, 6, 0.5, false, true),
            (
                set.Tracks[3].MidiClips[0].Name,
                set.Tracks[3].MidiClips[0].Color,
                set.Tracks[3].MidiClips[0].Start,
                set.Tracks[3].MidiClips[0].End,
                set.Tracks[3].MidiClips[0].LoopStart,
                set.Tracks[3].MidiClips[0].LoopEnd,
                set.Tracks[3].MidiClips[0].StartOffset,
                set.Tracks[3].MidiClips[0].IsLooped,
                set.Tracks[3].MidiClips[0].IsDisabled
            )
        );
        Assert.Equal(
            ("Riff", 0),
            (set.Tracks[3].MidiClips[1].Name, set.Tracks[3].MidiClips[1].Start)
        );
    }

    [Fact]
    public void The_opening_time_signature_is_written_to_the_manual_value_and_the_opening_event()
    {
        var (removed, added, set) = Edit(e => e.SetTimeSignature(7, 8));

        Assert.Equal(
            ["<EnumEvent Id=\"0\" Time=\"-63072000\" Value=\"200\" />", "<Manual Value=\"201\" />"],
            removed
        );
        Assert.Equal(
            ["<EnumEvent Id=\"0\" Time=\"-63072000\" Value=\"303\" />", "<Manual Value=\"303\" />"],
            added
        );
        Assert.Equal(new TimeSignature(7, 8), set.TimeSignature);
        Assert.Equal(Fixture().Set.TimeSignatureChanges, set.TimeSignatureChanges);
    }

    [Fact]
    public void Refused_edits_change_nothing()
    {
        var editor = Fixture();
        var before = editor.ToXml();

        Assert.Throws<KeyNotFoundException>(() => editor.EditClip(99, 0, new() { Name = "x" }));
        Assert.Throws<KeyNotFoundException>(() => editor.EditClip(11, 99, new() { Name = "x" }));
        Assert.Throws<KeyNotFoundException>(() => editor.EditClip(13, 0, new() { Name = "x" }));
        Assert.Throws<KeyNotFoundException>(() => editor.EditTrack(99, new() { Color = 1 }));
        Assert.Throws<KeyNotFoundException>(() => editor.EditLocator(99, beat: 1));
        Assert.Throws<KeyNotFoundException>(() => editor.RemoveLocator(99));
        Assert.Throws<KeyNotFoundException>(() => editor.RemoveTrack(99));
        Assert.Throws<KeyNotFoundException>(() => editor.DuplicateTrack(99, true));
        Assert.Throws<KeyNotFoundException>(() => editor.MoveTrack(99, 0));

        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Start = 30, End = 20 })
        );
        Assert.Throws<ArgumentException>(() => editor.EditClip(11, 0, new() { End = 7 }));
        Assert.Throws<ArgumentException>(() => editor.EditClip(11, 0, new() { LoopStart = 7 }));
        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Name = "x", Start = double.NaN })
        );
        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Name = "x", Gain = -1 })
        );
        Assert.Throws<ArgumentException>(() => editor.EditClip(11, 0, new() { PitchCoarse = 49 }));
        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { WarpMode = (WarpMode)42 })
        );
        Assert.Throws<ArgumentException>(() => editor.EditClip(11, 0, new() { Name = "a\nb" }));

        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Markers = [new(0, 0, 1)] })
        );
        Assert.Throws<ArgumentException>(() => editor.EditClip(11, 0, new() { Markers = [] }));
        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Name = "x", Markers = [new(0, 0, 3), new(1, 1, 3)] })
        );
        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Markers = [new(0, 0, -1), new(1, 1, 3)] })
        );
        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Markers = [new(0, 0), new(1, 0)] })
        );
        Assert.Throws<ArgumentException>(() =>
            editor.EditClip(11, 0, new() { Markers = [new(1, 0), new(0, 1)] })
        );
        Assert.Throws<ArgumentException>(() =>
            editor.EditTrack(
                11,
                new() { Name = "x", Delay = new(double.PositiveInfinity, DelayUnit.Samples) }
            )
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetTempo(10));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetTimeSignature(0, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.SetTimeSignature(4, 3));
        Assert.Throws<ArgumentException>(() => editor.EditClip(11, 0, new() { FadeInLength = -1 }));
        Assert.Throws<ArgumentException>(() =>
            editor.EditMidiClip(13, 0, new() { Start = 9, End = 8 })
        );
        Assert.Throws<KeyNotFoundException>(() => editor.EditMidiClip(13, 5, new()));
        Assert.Throws<ArgumentException>(() => editor.AddLocator(double.NaN, "x"));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            editor.ReplaceClipSample(11, 0, FixturePath, 0, 1)
        );
        Assert.Throws<FileNotFoundException>(() =>
            editor.ReplaceClipSample(11, 0, Path.Combine(_folder, "missing.wav"), 44100, 1)
        );

        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void Group_and_return_tracks_are_out_of_scope_for_moving_and_deleting()
    {
        var editor = Fixture();
        var before = editor.ToXml();

        Assert.Throws<InvalidOperationException>(() => editor.RemoveTrack(10));
        Assert.Throws<InvalidOperationException>(() => editor.RemoveTrack(14));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(10, 3));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(14, 0));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(13, 2));
        Assert.Throws<InvalidOperationException>(() => editor.MoveTrack(13, 4));
        Assert.Throws<InvalidOperationException>(() => editor.DuplicateTrack(10, true));
        Assert.Throws<InvalidOperationException>(() => editor.DuplicateTrack(14, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.MoveTrack(13, 5));

        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void Saving_backs_the_set_up_first_and_writes_the_edit()
    {
        var (path, original) = Copy();
        var editor = LiveSetEditor.Open(
            path,
            new FakeTimeProvider(new(2026, 9, 27, 10, 15, 0, TimeSpan.Zero))
        );

        editor.EditTrack(11, new() { Color = 9 });

        Assert.True(editor.Save("Tool"));

        var backup = Directory.GetFiles(Path.Combine(_folder, "Backup")).Single();

        Assert.EndsWith("set-small [Tool 2026-09-27 101500].als", backup);
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.Equal(9, LiveSet.Read(path).Tracks[1].Color);
        Assert.False(editor.IsChanged);
        Assert.False(editor.Save("Tool"));
        Assert.False(File.Exists($"{path}.tmp"));
    }

    [Fact]
    public void Saving_refuses_a_file_that_changed_since_it_was_opened()
    {
        var (path, original) = Copy();
        var editor = LiveSetEditor.Open(path);

        editor.EditTrack(11, new() { Color = 9 });
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        File.WriteAllBytes(path, Gzip(Unzip(original).Replace("Group A", "Group B")));

        var ex = Assert.Throws<IOException>(() => editor.Save("Tool"));

        Assert.Contains("changed since it was opened", ex.Message);
        Assert.Contains("Group B", Unzip(File.ReadAllBytes(path)));
        Assert.False(Directory.Exists(Path.Combine(_folder, "Backup")));
    }

    [Fact]
    public void Saving_needs_a_path_and_a_label_that_fits_a_file_name()
    {
        var bytes = LiveSetEditor.Parse(File.ReadAllBytes(FixturePath));

        bytes.EditTrack(11, new() { Color = 9 });

        Assert.Throws<InvalidOperationException>(() => bytes.Save("Tool"));
        Assert.Equal(9, LiveSet.Parse(bytes.ToBytes()).Tracks[1].Color);

        var (path, _) = Copy();
        var editor = LiveSetEditor.Open(path);

        editor.EditTrack(11, new() { Color = 9 });

        Assert.Throws<ArgumentException>(() => editor.Save("a/b"));
        Assert.Throws<ArgumentException>(() => editor.Save(" "));
    }

    [Fact]
    public void Bytes_that_are_not_a_set_are_refused()
    {
        Assert.Throws<InvalidDataException>(() => LiveSetEditor.Parse("not gzip"u8));
        Assert.Throws<InvalidDataException>(() => LiveSetEditor.Parse(Gzip("<a><b></a>")));
    }

    private (string Path, byte[] Bytes) Copy()
    {
        Directory.CreateDirectory(_folder);

        var path = Path.Combine(_folder, "set-small.als");
        File.Copy(FixturePath, path);

        return (path, File.ReadAllBytes(path));
    }

    /// <summary>Edits a fresh editor and returns the lines removed and added, trimmed, and the set as it then reads.</summary>
    private static (List<string> Removed, List<string> Added, LiveSet Set) Edit(
        Action<LiveSetEditor> edit
    )
    {
        var editor = Fixture();
        var before = editor.ToXml();

        edit(editor);

        var (removed, added) = LineDiff.Of(before, editor.ToXml());

        return ([.. removed.Select(l => l.Trim())], [.. added.Select(l => l.Trim())], editor.Set);
    }

    private static LiveSetEditor Fixture() => LiveSetEditor.Open(FixturePath);

    private static List<string> Lines(string xml) => [.. xml.Split('\n').Select(l => l.Trim())];

    private static string Unzip(byte[] gz)
    {
        using var gzip = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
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

    /// <summary>Compares tracks by the parts of a duplicate that are alike: everything but the lists' identity.</summary>
    private sealed class TrackComparer : IEqualityComparer<SetTrack>
    {
        public bool Equals(SetTrack? x, SetTrack? y) =>
            x is not null
            && y is not null
            && (x.Id, x.Kind, x.Name, x.Color, x.GroupId, x.IsOn, x.Delay)
                == (y.Id, y.Kind, y.Name, y.Color, y.GroupId, y.IsOn, y.Delay)
            && x.AudioClips.Select(c => c.Warp.Markers.Count)
                .SequenceEqual(y.AudioClips.Select(c => c.Warp.Markers.Count))
            && x.AudioClips.Select(c => c.Name).SequenceEqual(y.AudioClips.Select(c => c.Name));

        public int GetHashCode(SetTrack obj) => obj.Id;
    }
}
