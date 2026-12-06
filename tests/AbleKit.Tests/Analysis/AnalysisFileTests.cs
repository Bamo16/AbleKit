using System.Buffers.Binary;
using AbleKit.Analysis;

namespace AbleKit.Tests.Analysis;

public sealed class AnalysisFileTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "AbleKit.Tests",
        Guid.NewGuid().ToString("n")
    );

    public AnalysisFileTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void A_file_Live_wrote_is_read()
    {
        var analysis = AnalysisFile.Read(ClickTrack.Fixture("sidecar-clicks.asd"));

        Assert.Equal(new DefaultClip(0, 32), analysis.DefaultClip);
    }

    [Fact]
    public void Trying_a_file_Live_wrote_reads_it()
    {
        Assert.True(
            AnalysisFile.TryRead(ClickTrack.Fixture("sidecar-clicks.asd"), out var analysis)
        );
        Assert.Equal(new DefaultClip(0, 32), analysis.DefaultClip);
    }

    [Fact]
    public void Trying_a_path_with_no_file_reads_nothing()
    {
        Assert.False(AnalysisFile.TryRead(Path.Combine(_root, "none.wav.asd"), out _));
    }

    [Fact]
    public void Trying_a_path_with_no_folder_reads_nothing_too()
    {
        Assert.False(AnalysisFile.TryRead(Path.Combine(_root, "gone", "none.wav.asd"), out _));
    }

    [Fact]
    public void Reading_a_path_with_no_file_throws_that_it_is_not_found()
    {
        Assert.Throws<FileNotFoundException>(() =>
            AnalysisFile.Read(Path.Combine(_root, "none.wav.asd"))
        );
    }

    [Fact]
    public void A_file_held_open_by_another_program_throws_rather_than_reading_as_absent()
    {
        var path = Copy("sidecar-clicks.asd");
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.Throws<IOException>(() => AnalysisFile.TryRead(path, out _));
    }

    [Fact]
    public void A_file_cut_short_is_invalid_and_says_what_it_did_not_find()
    {
        var path = Path.Combine(_root, "short.wav.asd");
        File.WriteAllBytes(
            path,
            File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd"))[..30000]
        );

        var invalid = Assert.Throws<InvalidDataException>(() => AnalysisFile.TryRead(path, out _));
        Assert.Contains("OverView", invalid.Message);
    }

    [Fact]
    public void A_file_that_is_not_an_analysis_file_is_invalid()
    {
        var path = Path.Combine(_root, "notes.wav.asd");
        File.WriteAllText(path, "not an analysis file");

        var invalid = Assert.Throws<InvalidDataException>(() => AnalysisFile.Read(path));
        Assert.Contains("SampleData", invalid.Message);
    }

    [Fact]
    public void A_head_that_does_not_lead_to_the_clip_is_invalid()
    {
        var asd = File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd"));
        asd[2]++;

        var invalid = Assert.Throws<InvalidDataException>(() => AnalysisFile.Parse(asd));
        Assert.Contains("head", invalid.Message);
        Assert.False(AnalysisFile.TryParse(asd, out _));
    }

    [Fact]
    public void The_file_written_is_the_model_as_bytes()
    {
        var analysis = Clicks();
        var path = Path.Combine(_root, "Break (copy).wav.asd");

        analysis.Write(path);

        Assert.Equal(analysis.ToBytes(), File.ReadAllBytes(path));
    }

    [Fact]
    public void An_existing_file_is_replaced_and_nothing_is_left_beside_it()
    {
        var path = Path.Combine(_root, "clicks.wav.asd");
        File.WriteAllBytes(path, [1, 2, 3]);

        Clicks().Write(path);

        Assert.Equal(Clicks().ToBytes(), AnalysisFile.Read(path).ToBytes());
        Assert.Equal(["clicks.wav.asd"], Directory.GetFiles(_root).Select(Path.GetFileName));
    }

    [Fact]
    public void A_folder_that_is_not_there_throws_without_writing()
    {
        var path = Path.Combine(_root, "missing", "clicks.wav.asd");

        Assert.Throws<DirectoryNotFoundException>(() => Clicks().Write(path));
        Assert.False(Directory.Exists(Path.Combine(_root, "missing")));
    }

    [Theory]
    [InlineData("sidecar-clicks.asd")]
    [InlineData("sidecar-clicks-unsaved.asd")]
    [InlineData("sidecar-mono.asd")]
    [InlineData("sidecar-tail-tempo.asd")]
    public void A_file_Live_wrote_writes_back_as_Live_wrote_it(string fixture)
    {
        var asd = File.ReadAllBytes(ClickTrack.Fixture(fixture));

        Assert.Equal(asd, RoundTrip.Rewrite(asd));
    }

    [Fact]
    public void An_overview_Live_drew_again_keeps_its_level_ids()
    {
        // Live redraws an overview with ids carrying on from the levels it replaced: 4, 5, 6… next 4 + count.
        var asd = File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd"));
        Assert.True(AnalysisFileParser.TryScan(asd, out var scan));

        var levels = scan.Layout.Ids["OverView.OverViewLevels"];
        var live = asd.ToArray();

        for (var i = 0; i < levels.Elements.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(live.AsSpan(levels.Elements[i]), 4 + i);

        BinaryPrimitives.WriteInt32LittleEndian(
            live.AsSpan(levels.Next),
            4 + levels.Elements.Length
        );

        Assert.Equal(4, AnalysisFile.Parse(live).Audio.Overview.FirstLevelId);
        Assert.Equal(live, RoundTrip.Rewrite(live));
    }

    [Fact]
    public void An_extra_length_Live_recorded_survives_a_read_and_write()
    {
        // Live records one for some MP3s, 0 for every other file.
        var asd = File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd"));
        Assert.True(AnalysisFileParser.TryScan(asd, out var scan));

        var live = asd.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(
            live.AsSpan(scan.Layout.Values["ExtraLength.Value"]),
            524
        );

        Assert.Equal(524, AnalysisFile.Parse(live).Audio.ExtraLength);
        Assert.Equal(live, RoundTrip.Rewrite(live));
    }

    [Fact]
    public void A_negative_first_level_id_is_refused()
    {
        var analysis = Clicks() with
        {
            Audio = Clicks().Audio with
            {
                Overview = Clicks().Audio.Overview with { FirstLevelId = -1 },
            },
        };

        Assert.Throws<InvalidOperationException>(analysis.ToBytes);
    }

    [Fact]
    public void A_file_from_an_earlier_Live_12_differs_only_in_the_order_its_schema_lists_types()
    {
        // DBraun's file: the same type definitions, listed in another build's order.
        var asd = File.ReadAllBytes(ClickTrack.Fixture("sidecar-loop-on.asd"));
        var written = RoundTrip.Rewrite(asd);
        var (start, end) = RoundTrip.Schema(asd);

        Assert.Equal(asd.Length, written.Length);
        Assert.Equal(asd[..start], written[..start]);
        Assert.Equal(asd[end..], written[end..]);
        Assert.Equal(RoundTrip.Types(asd), RoundTrip.Types(written));
    }

    [Fact]
    public void A_changed_setting_is_the_only_thing_that_changes()
    {
        var asd = File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd"));
        Assert.True(AnalysisFile.TryParse(asd, out var analysis));
        Assert.True(AnalysisFileParser.TryScan(asd, out var scan));

        var raised = analysis with { Clip = analysis.Clip with { PitchCoarse = 1 } };
        var written = raised.ToBytes();

        var pitch = scan.Layout.Values["PitchCoarse.Value"];
        var changed = Enumerable.Range(0, asd.Length).Where(i => asd[i] != written[i]).ToList();

        Assert.Equal(asd.Length, written.Length);
        Assert.All(changed, i => Assert.InRange(i, pitch, pitch + sizeof(float) - 1));
        Assert.True(AnalysisFile.TryParse(written, out var reread));
        Assert.Equal(1, reread.Clip.PitchCoarse);
    }

    [Fact]
    public void A_moved_marker_reads_back_where_it_was_put()
    {
        Assert.True(
            AnalysisFile.TryParse(
                File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd")),
                out var analysis
            )
        );
        var markers = analysis.Warp.Markers;

        var moved = analysis with
        {
            Warp = analysis.Warp with
            {
                Markers = [markers[0] with { Beat = -4 }, .. markers.Skip(1)],
            },
        };

        Assert.True(AnalysisFile.TryParse(moved.ToBytes(), out var reread));
        Assert.Equal(moved.Warp.Markers, reread.Warp.Markers);
    }

    [Fact]
    public void A_file_with_no_markers_reads_back_with_none()
    {
        Assert.True(
            AnalysisFile.TryParse(
                File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd")),
                out var analysis
            )
        );

        var cleared = analysis with
        {
            IsDefaultClipSaved = false,
            Warp = analysis.Warp with { Markers = [] },
        };

        Assert.True(AnalysisFile.TryParse(cleared.ToBytes(), out var reread));
        Assert.Empty(reread.Warp.Markers);
    }

    [Fact]
    public void A_marker_before_the_one_ahead_of_it_is_refused()
    {
        Assert.True(
            AnalysisFile.TryParse(
                File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd")),
                out var analysis
            )
        );
        var markers = analysis.Warp.Markers;

        var crossed = analysis with
        {
            Warp = analysis.Warp with
            {
                Markers = [markers[0] with { Beat = 40 }, .. markers.Skip(1)],
            },
        };

        Assert.Throws<InvalidOperationException>(crossed.ToBytes);
    }

    [Fact]
    public void An_overview_Live_could_not_have_drawn_is_refused()
    {
        Assert.True(
            AnalysisFile.TryParse(
                File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd")),
                out var analysis
            )
        );
        var overview = analysis.Audio.Overview;

        var truncated = analysis with
        {
            Audio = analysis.Audio with
            {
                Overview = overview with { Levels = [.. overview.Levels.SkipLast(1)] },
            },
        };

        Assert.Throws<InvalidOperationException>(truncated.ToBytes);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public void A_saved_clip_with_fewer_than_two_markers_is_refused_with_Warp_on_or_off(
        bool warped,
        int markers
    )
    {
        var clicks = Clicks();
        var invalid = clicks with
        {
            IsDefaultClipSaved = true,
            Warp = clicks.Warp with
            {
                IsWarped = warped,
                Markers = [.. clicks.Warp.Markers.Take(markers)],
            },
        };
        var path = Path.Combine(_root, "refused.asd");

        Assert.Throws<InvalidOperationException>(() => invalid.Write(path));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void A_saved_clip_with_Warp_off_keeps_its_markers()
    {
        var clicks = Clicks();
        var unwarped = clicks with
        {
            IsDefaultClipSaved = true,
            Warp = clicks.Warp with { IsWarped = false },
        };
        var path = Path.Combine(_root, "unwarped.asd");

        unwarped.Write(path);

        var written = AnalysisFile.Read(path);
        Assert.False(written.Warp.IsWarped);
        Assert.Equal(clicks.Warp.Markers, written.Warp.Markers);
    }

    [Fact]
    public void A_saved_clip_with_Warp_off_written_with_Warp_Off_round_trips()
    {
        var clicks = Clicks();
        var unwarped = clicks with { IsDefaultClipSaved = true, Warp = Warp.Off(22.0687449, 174) };
        var path = Path.Combine(_root, "warp-off.asd");

        unwarped.Write(path);

        var written = AnalysisFile.Read(path);
        Assert.False(written.Warp.IsWarped);
        Assert.True(written.Warp.MarkersGenerated);
        Assert.Equal(
            unwarped.Warp.Markers.Select(marker => (marker.Seconds, marker.Beat)),
            written.Warp.Markers.Select(marker => (marker.Seconds, marker.Beat))
        );
        Assert.Equal(
            unwarped.Warp,
            written.Warp with
            {
                Markers = unwarped.Warp.Markers,
                NextMarkerId = null,
            }
        );
    }

    [Fact]
    public void A_clip_that_is_not_saved_is_written_without_markers()
    {
        var clicks = Clicks();
        var unsaved = clicks with
        {
            IsDefaultClipSaved = false,
            Warp = clicks.Warp with { IsWarped = true, Markers = [] },
        };
        var path = Path.Combine(_root, "unsaved.asd");

        unsaved.Write(path);

        var written = AnalysisFile.Read(path);
        Assert.False(written.IsDefaultClipSaved);
        Assert.Empty(written.Warp.Markers);
    }

    private static AnalysisFile Clicks() =>
        AnalysisFile.Parse(File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd")));

    [Fact]
    public void Every_clip_setting_changed_from_its_default_reads_back_as_set()
    {
        Assert.True(
            AnalysisFile.TryParse(
                File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd")),
                out var analysis
            )
        );
        var clip = new Clip
        {
            LoopStart = 1.5,
            LoopEnd = 9.25,
            SampleOffset = 0.5,
            HiddenLoopStart = 2,
            HiddenLoopEnd = 8,
            OutMarker = 9.25,
            LoopOn = false,
            Sync = false,
            HiQ = false,
            Fade = true,
            SampleVolume = 0.25f,
            VelocityAmount = 0.5f,
            PitchCoarse = -7,
            PitchFine = 33.5f,
            Color = ClipColor.At(3, 9),
            LaunchMode = 2,
            LaunchQuantization = 5,
        };

        Assert.True(
            AnalysisFile.TryParse((analysis with { Clip = clip }).ToBytes(), out var reread)
        );
        Assert.Equal(clip, reread.Clip);
    }

    [Fact]
    public void Every_warp_setting_changed_from_its_default_reads_back_as_set()
    {
        Assert.True(
            AnalysisFile.TryParse(
                File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd")),
                out var analysis
            )
        );
        var warp = analysis.Warp with
        {
            Mode = WarpMode.Texture,
            TransientResolution = 3,
            TransientLoopMode = 1,
            TransientEnvelope = 40,
            GranularityTones = 12.5f,
            GranularityTexture = 80,
            FluctuationTexture = 55,
            ComplexProFormants = 70,
            ComplexProEnvelope = 64,
        };

        Assert.True(
            AnalysisFile.TryParse((analysis with { Warp = warp }).ToBytes(), out var reread)
        );
        Assert.Equal(warp with { Markers = [] }, reread.Warp with { Markers = [] });
        Assert.Equal(warp.Markers, reread.Warp.Markers);
    }

    [Fact]
    public void Marker_ids_Live_gave_survive_a_read_and_write_byte_for_byte()
    {
        // Ids as Live leaves them after markers are moved and added: not 0, 1, 2…
        var asd = File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd"));
        Assert.True(AnalysisFileParser.TryScan(asd, out var scan));

        var list = scan.Layout.Ids["WarpMarkers"];
        var live = asd.ToArray();

        for (var i = 0; i < list.Elements.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(live.AsSpan(list.Elements[i]), 36 + i * 7);

        BinaryPrimitives.WriteInt32LittleEndian(
            live.AsSpan(list.Next),
            36 + list.Elements.Length * 7 - 6
        );

        Assert.Equal(
            Enumerable.Range(0, list.Elements.Length).Select(i => (int?)(36 + i * 7)),
            AnalysisFile.Parse(live).Warp.Markers.Select(marker => marker.Id)
        );
        Assert.Equal(live, RoundTrip.Rewrite(live));
    }

    [Fact]
    public void A_warp_copied_to_another_file_keeps_its_marker_ids()
    {
        var markers = Enumerable
            .Range(0, 4)
            .Select(i => new WarpMarker(i, i * 2, 100 + i * 3))
            .ToArray();
        var written = (Clicks() with { Warp = Clicks().Warp with { Markers = markers } }).ToBytes();

        Assert.Equal(markers, AnalysisFile.Parse(written).Warp.Markers);
        Assert.True(AnalysisFileParser.TryScan(written, out var scan));
        Assert.Equal(
            110,
            BinaryPrimitives.ReadInt32LittleEndian(
                written.AsSpan(scan.Layout.Ids["WarpMarkers"].Next)
            )
        );
    }

    [Fact]
    public void A_fresh_warp_numbers_its_markers_from_zero()
    {
        var markers = Enumerable.Range(0, 5).Select(i => new WarpMarker(i, i * 2)).ToArray();
        var written = (
            Clicks() with
            {
                Warp = Clicks().Warp with { Markers = markers, NextMarkerId = null },
            }
        ).ToBytes();

        Assert.Equal(
            [0, 1, 2, 3, 4],
            AnalysisFile.Parse(written).Warp.Markers.Select(marker => marker.Id!.Value)
        );
        Assert.True(AnalysisFileParser.TryScan(written, out var scan));
        Assert.Equal(
            5,
            BinaryPrimitives.ReadInt32LittleEndian(
                written.AsSpan(scan.Layout.Ids["WarpMarkers"].Next)
            )
        );
    }

    [Fact]
    public void Markers_without_an_id_are_numbered_above_the_highest_given()
    {
        WarpMarker[] markers = [new(0, 0), new(1, 2, 40), new(2, 4), new(3, 6, 12), new(4, 8)];
        var written = (Clicks() with { Warp = Clicks().Warp with { Markers = markers } }).ToBytes();
        var reread = AnalysisFile.Parse(written).Warp.Markers;

        Assert.Equal([41, 40, 42, 12, 43], reread.Select(marker => marker.Id!.Value));
        Assert.True(AnalysisFileParser.TryScan(written, out var scan));
        Assert.Equal(
            44,
            BinaryPrimitives.ReadInt32LittleEndian(
                written.AsSpan(scan.Layout.Ids["WarpMarkers"].Next)
            )
        );
    }

    [Fact]
    public void A_next_marker_id_above_the_highest_survives_a_read_and_write()
    {
        // Live's counter after markers were deleted: well above the highest id plus one.
        var asd = File.ReadAllBytes(ClickTrack.Fixture("sidecar-clicks.asd"));
        Assert.True(AnalysisFileParser.TryScan(asd, out var scan));

        var list = scan.Layout.Ids["WarpMarkers"];
        var live = asd.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(live.AsSpan(list.Next), 500);

        Assert.Equal(500, AnalysisFile.Parse(live).Warp.NextMarkerId);
        Assert.Equal(live, RoundTrip.Rewrite(live));
    }

    [Fact]
    public void A_new_marker_is_numbered_from_Lives_next_id_and_the_counter_moves_on()
    {
        var clicks = Clicks();
        var warp = clicks.Warp with
        {
            Markers = [new(0, 0, 3), new(1, 2, 8), new(2, 4, 5), new(3, 6)],
            NextMarkerId = 500,
        };
        var written = (clicks with { Warp = warp }).ToBytes();

        Assert.Equal(500, AnalysisFile.Parse(written).Warp.Markers[3].Id);
        Assert.True(AnalysisFileParser.TryScan(written, out var scan));
        Assert.Equal(
            501,
            BinaryPrimitives.ReadInt32LittleEndian(
                written.AsSpan(scan.Layout.Ids["WarpMarkers"].Next)
            )
        );
    }

    [Fact]
    public void A_next_marker_id_below_the_highest_id_is_raised_never_written_below_it()
    {
        var warp = Clicks().Warp with { Markers = [new(0, 0, 7), new(1, 2, 20)], NextMarkerId = 3 };
        var written = (Clicks() with { Warp = warp }).ToBytes();

        Assert.True(AnalysisFileParser.TryScan(written, out var scan));
        Assert.Equal(
            21,
            BinaryPrimitives.ReadInt32LittleEndian(
                written.AsSpan(scan.Layout.Ids["WarpMarkers"].Next)
            )
        );
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(-1, 3)]
    public void Repeated_or_negative_marker_ids_are_refused_and_can_be_checked_first(int a, int b)
    {
        var warp = Clicks().Warp with { Markers = [new(0, 0, a), new(1, 2, b)] };

        Assert.False(warp.HasValidMarkerIds);
        Assert.Throws<InvalidOperationException>(() => (Clicks() with { Warp = warp }).ToBytes());
    }

    [Fact]
    public void Distinct_marker_ids_in_any_order_are_valid()
    {
        Assert.True(
            (
                Clicks().Warp with
                {
                    Markers = [new(0, 0, 9), new(1, 2, 4), new(2, 4)],
                }
            ).HasValidMarkerIds
        );
    }

    private string Copy(string fixture)
    {
        var path = Path.Combine(_root, fixture);
        File.Copy(ClickTrack.Fixture(fixture), path);

        return path;
    }
}
