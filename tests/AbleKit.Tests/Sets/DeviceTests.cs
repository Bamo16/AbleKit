using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>Instruments put on a track from a Live device preset, and finding Live's presets (#9).</summary>
public sealed partial class DeviceTests : IDisposable
{
    [GeneratedRegex("<(?:[\\w.]*Target[s.\\d]*|Pointee) Id=\"(\\d+)\"")]
    private static partial Regex Pointee { get; }

    [GeneratedRegex("""<NextPointeeId Value="(\d+)" />""")]
    private static partial Regex NextPointee { get; }

    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        "AbleKit.Tests",
        Guid.NewGuid().ToString("n")
    );

    public DeviceTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);

        GC.SuppressFinalize(this);
    }

    /// <summary>A preset in the shape Live writes one: a device whose targets all carry id 0.</summary>
    private const string Device = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Ableton MajorVersion="5" MinorVersion="12.0_12402" SchemaChangeCount="1" Creator="Ableton Live 12.4d1" Revision="x">
        	<Drift>
        		<LomId Value="0" />
        		<On>
        			<Manual Value="true" />
        			<AutomationTarget Id="0">
        				<LockEnvelope Value="0" />
        			</AutomationTarget>
        		</On>
        		<Cutoff>
        			<AutomationTarget Id="0">
        				<LockEnvelope Value="0" />
        			</AutomationTarget>
        			<ModulationTarget Id="0">
        				<LockEnvelope Value="0" />
        			</ModulationTarget>
        		</Cutoff>
        		<Pointee Id="0" />
        		<FilePresetRef Id="0" />
        	</Drift>
        </Ableton>
        """;

    private string Preset(string name, string xml)
    {
        var path = Path.Combine(_folder, name);

        using var file = File.Create(path);
        using var zip = new GZipStream(file, CompressionLevel.Fastest);

        zip.Write(Encoding.UTF8.GetBytes(xml.Replace("\r\n", "\n", StringComparison.Ordinal)));

        return path;
    }

    private static List<int> Pointees(string xml) =>
        [.. Pointee.Matches(xml).Select(m => int.Parse(m.Groups[1].Value))];

    private static int Count(string text, string part) =>
        text.Split(part, StringSplitOptions.None).Length - 1;

    private static int Next(string xml) => int.Parse(NextPointee.Match(xml).Groups[1].Value);

    private static LivePreset? Installed(string name) =>
        LivePresets.DefaultInstruments().FirstOrDefault(p => p.Name == name);

    [Fact]
    public void A_device_goes_into_an_empty_chain_with_its_pointee_ids_numbered_from_NextPointeeId()
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Lead");
        var before = editor.ToXml();
        var next = Next(before);

        var place = editor.AddDevice(track, Preset("a.adv", Device));
        var xml = editor.ToXml();

        Assert.Equal(0, place);
        Assert.Contains("<Drift Id=\"0\">", xml, StringComparison.Ordinal);
        Assert.Equal(Count(before, "<Devices />") - 1, Count(xml, "<Devices />"));
        Assert.Contains("<FilePresetRef Id=\"0\" />", xml, StringComparison.Ordinal);
        Assert.Contains("<LomId Value=\"0\" />", xml, StringComparison.Ordinal);

        var all = Pointees(xml);

        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(4, Next(xml) - next);
        Assert.Equal(Enumerable.Range(next, 4), Pointees(xml).Where(p => p >= next).Order());
        Assert.Single(editor.Set.Tracks);
    }

    [Fact]
    public void A_second_device_goes_at_the_end_of_a_chain_that_has_one_and_no_id_repeats()
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Lead");
        var preset = Preset("a.adv", Device);

        Assert.Equal(0, editor.AddDevice(track, preset));
        Assert.Equal(1, editor.AddDevice(track, preset));

        var xml = editor.ToXml();
        var all = Pointees(xml);

        Assert.Contains("<Drift Id=\"0\">", xml, StringComparison.Ordinal);
        Assert.Contains("<Drift Id=\"1\">", xml, StringComparison.Ordinal);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.True(all.Max() < Next(xml));
    }

    [Fact]
    public void A_device_goes_after_the_devices_a_real_track_has_and_the_rest_of_the_set_is_as_it_was()
    {
        var before = SetText.FixtureXml();
        var editor = SetText.Edit(before);
        var ids = Pointees(before);

        // Track 13 is the fixture's MIDI track, which holds one plug-in device.
        var place = editor.AddDevice(13, Preset("a.adv", Device));
        var xml = editor.ToXml();
        var all = Pointees(xml);

        Assert.Equal(1, place);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(ids.Count + 4, all.Count);
        Assert.Equal(ids.Order(), all.Where(p => p < Next(before)).Order());
        Assert.Contains("<Drift Id=\"1\">", xml, StringComparison.Ordinal);
        Assert.True(
            xml.IndexOf("<PluginDevice", StringComparison.Ordinal)
                < xml.IndexOf("<Drift", StringComparison.Ordinal),
            "the new device is after the one already there"
        );

        // The fixture has CRLF line ends, and every line the device added has them too.
        Assert.DoesNotContain(
            "\n",
            xml.Replace("\r\n", "", StringComparison.Ordinal),
            StringComparison.Ordinal
        );

        // Only NextPointeeId changed; everything else is the device added.
        var (removed, _) = LineDiff.Of(before, xml);

        Assert.All(removed, l => Assert.Contains("NextPointeeId", l, StringComparison.Ordinal));
    }

    [Fact]
    public void A_rack_is_refused_by_its_extension_and_by_its_content()
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Lead");
        var before = editor.ToXml();
        var adg = Path.Combine(_folder, "Kit.adg");

        File.Copy(Preset("tmp.adv", Device), adg);

        var byName = Assert.Throws<InvalidDataException>(() => editor.AddDevice(track, adg));
        var rack = Preset(
            "Rack.adv",
            "<?xml version=\"1.0\"?>\n<Ableton>\n\t<GroupDevicePreset>\n\t\t<Device />\n\t</GroupDevicePreset>\n</Ableton>\n"
        );
        var byContent = Assert.Throws<InvalidDataException>(() => editor.AddDevice(track, rack));

        Assert.Contains("rack", byName.Message, StringComparison.Ordinal);
        Assert.Contains("rack", byContent.Message, StringComparison.Ordinal);
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void A_file_that_is_not_a_device_preset_is_refused_with_a_message_that_says_why()
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Lead");
        var before = editor.ToXml();
        var text = Path.Combine(_folder, "notes.adv");
        var empty = Preset("empty.adv", "");
        var other = Preset(
            "other.adv",
            "<?xml version=\"1.0\"?>\n<Ableton>\n\t<A />\n\t<B />\n</Ableton>\n"
        );
        var wrong = Preset("wrong.adv", "<?xml version=\"1.0\"?>\n<Song>\n\t<Drift />\n</Song>\n");

        File.WriteAllText(text, "not a preset");

        Assert.Contains(
            "not a gzip",
            Assert.Throws<InvalidDataException>(() => editor.AddDevice(track, text)).Message,
            StringComparison.Ordinal
        );

        foreach (var bad in new[] { empty, other, wrong })
            Assert.Contains(
                "not a Live device preset",
                Assert.Throws<InvalidDataException>(() => editor.AddDevice(track, bad)).Message,
                StringComparison.Ordinal
            );

        Assert.Throws<FileNotFoundException>(() =>
            editor.AddDevice(track, Path.Combine(_folder, "missing.adv"))
        );
        Assert.Throws<KeyNotFoundException>(() => editor.AddDevice(99, Preset("a.adv", Device)));
        Assert.Equal(before, editor.ToXml());
    }

    [Fact]
    public void Finds_presets_in_a_windows_and_a_macOS_install_and_orders_newest_first()
    {
        var win = Path.Combine(_folder, "Live 11 Suite");
        var lite = Path.Combine(_folder, "Live 12 Lite");
        var mac = Path.Combine(_folder, "Ableton Live 12 Suite.app");

        foreach (
            var (folder, name) in new[]
            {
                (Path.Combine(win, "Resources"), "Operator"),
                (Path.Combine(lite, "Resources"), "Drift"),
                (Path.Combine(mac, "Contents", "App-Resources"), "Wavetable"),
            }
        )
        {
            var presets = Path.Combine(folder, "Core Library", "Defaults", "Instruments");

            Directory.CreateDirectory(presets);
            File.WriteAllText(Path.Combine(presets, name + ".adv"), "x");
            File.WriteAllText(Path.Combine(presets, "skip.txt"), "x");
        }

        var found = LivePresets.DefaultInstruments([win, lite, mac, Path.Combine(_folder, "none")]);

        // Live 12 before Live 11; two installs of one version by name.
        Assert.Equal(["Wavetable", "Drift", "Operator"], found.Select(p => p.Name));
        Assert.Equal(
            ["Ableton Live 12 Suite", "Live 12 Lite", "Live 11 Suite"],
            found.Select(p => p.Install)
        );
        Assert.All(found, p => Assert.True(File.Exists(p.Path)));
    }

    [Fact]
    public void Finds_no_presets_for_an_install_that_has_none()
    {
        Assert.Empty(LivePresets.DefaultInstruments([Path.Combine(_folder, "Live 12 Lite")]));
        Assert.Empty(LivePresets.DefaultInstruments([]));
    }

    [Fact]
    public void An_installed_instrument_goes_on_a_track_and_no_pointee_id_repeats()
    {
        var drift = Installed("Drift");

        Assert.SkipWhen(drift is null, "Live's default instrument presets are not installed here.");

        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Lead");
        var next = Next(editor.ToXml());

        editor.AddDevice(track, drift!.Path);

        var all = Pointees(editor.ToXml());

        Assert.NotEmpty(all);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.Equal(
            Enumerable.Range(next, Next(editor.ToXml()) - next),
            all.Where(p => p >= next).Order()
        );
    }

    [Fact]
    public void Every_installed_instrument_preset_goes_on_a_track_without_repeating_a_pointee_id()
    {
        var installed = LivePresets.DefaultInstruments();

        Assert.SkipWhen(
            installed.Count is 0,
            "Live's default instrument presets are not installed here."
        );

        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Lead");

        foreach (var preset in installed)
            editor.AddDevice(track, preset.Path);

        var all = Pointees(editor.ToXml());

        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.True(all.Max() < Next(editor.ToXml()));
        Assert.Single(editor.Set.Tracks);
    }

    [Fact]
    public void The_readme_example_runs_and_is_the_code_in_the_readme()
    {
        Assert.SkipWhen(
            Installed("Drift") is null,
            "Live's default instrument presets are not installed here."
        );

        var path = Path.Combine(_folder, "Song.als");

        // README example begin
        var drift = LivePresets.DefaultInstruments().First(p => p.Name == "Drift");

        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Lead");
        var clip = editor.AddMidiClip(track, start: 0, end: 4, name: "Four notes").ClipIds[0];

        editor.ReplaceMidiNotes(
            track,
            clip,
            [new(60, 0, 1), new(64, 1, 1), new(67, 2, 1), new(72, 3, 1)]
        );
        editor.AddDevice(track, drift.Path);
        editor.SaveAs(path);
        // README example end

        var set = LiveSet.Read(path);
        var made = Assert.Single(set.Tracks);
        var midi = Assert.Single(made.MidiClips);

        Assert.Equal(("Lead", TrackKind.Midi), (made.Name, made.Kind));
        Assert.Equal(("Four notes", 0d, 4d), (midi.Name, midi.Start, midi.End));
        Assert.Equal(
            [60, 64, 67, 72],
            LiveSetEditor.Open(path).ReadMidiNotes(track, clip).Select(n => n.Pitch)
        );
        Assert.Contains(
            "<Drift Id=\"0\">",
            LiveSetEditor.Open(path).ToXml(),
            StringComparison.Ordinal
        );

        Assert.Equal(
            CreateAndSaveAsTests.Lines(
                CreateAndSaveAsTests.Source("README example begin", "README example end")
            ),
            CreateAndSaveAsTests.Lines(
                CreateAndSaveAsTests.ReadmeBlock("## Give a MIDI track a sound")
            )
        );
    }

    [Fact]
    public void A_device_added_to_a_chain_with_a_gap_takes_an_id_no_device_has()
    {
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Lead");
        var preset = Preset("a.adv", Device);
        editor.AddDevice(track, preset);

        // Live numbers devices once and leaves gaps when one is removed.
        var gapped = SetText.Edit(
            editor.ToXml().Replace("<Drift Id=\"0\">", "<Drift Id=\"1\">", StringComparison.Ordinal)
        );

        Assert.Equal(1, gapped.AddDevice(track, preset));
        Assert.Equal(1, Count(gapped.ToXml(), "<Drift Id=\"1\">"));
        Assert.Contains("<Drift Id=\"2\">", gapped.ToXml(), StringComparison.Ordinal);
    }
}
