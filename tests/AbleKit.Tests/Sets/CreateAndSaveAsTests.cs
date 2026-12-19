using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AbleKit.Analysis;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>A set made from nothing, and a set saved under a new path (#8).</summary>
public sealed class CreateAndSaveAsTests : IDisposable
{
    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        "AbleKit.Tests",
        Guid.NewGuid().ToString("n")
    );

    public CreateAndSaveAsTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);

        GC.SuppressFinalize(this);
    }

    private string Where(string name) => Path.Combine(_folder, name);

    [Fact]
    public void A_created_set_reads_back_with_no_tracks_120_bpm_and_4_4()
    {
        var set = LiveSet.Parse(LiveSetEditor.Create().ToBytes());

        Assert.Empty(set.Tracks);
        Assert.Equal(120, set.Tempo);
        Assert.Equal(new TimeSignature(4, 4), set.TimeSignature);
        Assert.Empty(set.TempoChanges);
        Assert.Empty(set.Locators);
        Assert.Null(set.TempoLeader);
        Assert.StartsWith("Ableton Live 12", set.Creator, StringComparison.Ordinal);
    }

    [Fact]
    public void A_created_set_opens_in_the_arrangement_view()
    {
        Assert.Contains(
            "<SelectedDocumentViewInMainWindow Value=\"0\" />",
            LiveSetEditor.Create().ToXml(),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Automation_events_never_share_an_id_with_each_other_or_with_a_target()
    {
        var e = LiveSetEditor.Create();
        var track = e.AddTrack(TrackKind.Audio, 0, "Audio", 14);

        e.ReplaceTempoChanges([new(32, 120), new(64, 150), new(96, 150), new(96, 100)]);
        e.ReplaceTimeSignatureChanges([new(3, 4, 16), new(6, 8, 28)]);
        e.ReplaceVolumeAutomation(track, new(1, [new(4, 1), new(8, 0.25), new(8, 1)]));
        e.ReplacePanAutomation(track, new(0, [new(4, 0), new(8, -1)]));

        var xml = e.ToXml();
        var events = Regex
            .Matches(xml, "<(?:Float|Enum|Bool)Event Id=\"(\\d+)\"")
            .Select(m => m.Groups[1].Value)
            .ToList();
        var targets = Regex
            .Matches(xml, "<[\\w.]*Target Id=\"(\\d+)\"")
            .Select(m => m.Groups[1].Value)
            .ToHashSet();
        var next = int.Parse(
            Regex.Match(xml, "<NextPointeeId Value=\"(\\d+)\"").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture
        );

        Assert.Equal(events.Count, events.Distinct().Count());
        Assert.All(events, i => Assert.DoesNotContain(i, targets));
        Assert.All(
            events,
            i =>
                Assert.True(
                    int.Parse(i, System.Globalization.CultureInfo.InvariantCulture) < next,
                    "NextPointeeId is past every event id"
                )
        );
    }

    [Fact]
    public void The_blank_set_holds_no_user_name_path_or_plug_in_reference()
    {
        var xml = LiveSetEditor.Create().ToXml();
        var values = Regex
            .Matches(xml, "(?:Value|Path|Dir|Name)=\"([^\"]*)\"")
            .Select(m => m.Groups[1].Value);

        Assert.DoesNotContain(
            values,
            v => v.Contains('\\') || v.Contains(":/") || v.Contains(":\\")
        );
        Assert.DoesNotContain(Environment.UserName, xml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, xml, StringComparison.OrdinalIgnoreCase);

        foreach (
            var element in new[]
            {
                "PluginDevice",
                "Vst",
                "AuPluginDevice",
                "PluginDesc",
                "FileRef",
                "SampleRef",
                "SearchHint",
                "BrowserContentPath",
                "RelativePath",
                "Path Value",
                "UserName Value=\"[^\"]",
                "<AudioTrack",
                "<MidiTrack",
                "<ReturnTrack ",
                "<GroupTrack ",
            }
        )
            Assert.False(Regex.IsMatch(xml, element), element);
    }

    [Fact]
    public void Each_created_set_is_its_own_and_unchanged_until_edited()
    {
        var one = LiveSetEditor.Create();
        var two = LiveSetEditor.Create();

        one.SetTempo(90);

        Assert.False(two.IsChanged);
        Assert.Equal(120, two.Set.Tempo);
        Assert.Null(one.Path);
    }

    [Fact]
    public void SaveAs_writes_a_new_path_and_the_editor_becomes_its_file()
    {
        var editor = LiveSetEditor.Create();

        editor.AddTrack(TrackKind.Audio, 0, "Drums");

        var path = Where("New.als");

        editor.SaveAs(path);

        Assert.Equal(path, editor.Path);
        Assert.False(editor.IsChanged);
        Assert.Equal("Drums", LiveSet.Read(path).Tracks.Single().Name);
        Assert.False(File.Exists($"{path}.tmp"));

        editor.SetTempo(100);
        Assert.True(editor.Save("Test"));
        Assert.Equal(100, LiveSet.Read(path).Tempo);
    }

    [Fact]
    public void SaveAs_to_an_existing_file_refuses_and_leaves_it_alone()
    {
        var path = Where("Taken.als");

        File.WriteAllText(path, "not a set");

        var editor = LiveSetEditor.Create();
        var refused = Assert.Throws<IOException>(() => editor.SaveAs(path));

        Assert.Contains("already exists", refused.Message, StringComparison.Ordinal);
        Assert.Equal("not a set", File.ReadAllText(path));
        Assert.Null(editor.Path);
        Assert.False(File.Exists($"{path}.tmp"));
    }

    [Fact]
    public void SaveAs_with_replace_swaps_the_file_in_after_backing_the_old_one_up()
    {
        var path = Where("Song.als");

        LiveSetEditor.Create().SaveAs(path);

        var old = File.ReadAllBytes(path);
        var editor = LiveSetEditor.Create();

        editor.SetTempo(140);
        editor.SaveAs(path, replace: true, backupLabel: "Test");

        Assert.Equal(140, LiveSet.Read(path).Tempo);

        var backup = Assert.Single(Directory.GetFiles(Where("Backup")));

        Assert.StartsWith("Song [Test ", Path.GetFileName(backup), StringComparison.Ordinal);
        Assert.Equal(old, File.ReadAllBytes(backup));
    }

    [Fact]
    public void SaveAs_works_for_a_set_opened_from_memory_and_leaves_the_original_alone()
    {
        var original = Where("Original.als");

        LiveSetEditor.Create().SaveAs(original);

        var before = File.ReadAllBytes(original);
        var editor = LiveSetEditor.Parse(before);

        Assert.Null(editor.Path);
        editor.AddTrack(TrackKind.Midi, 0, "Keys");

        var copy = Where("Copy.als");

        editor.SaveAs(copy);

        Assert.Equal(before, File.ReadAllBytes(original));
        Assert.Equal("Keys", LiveSet.Read(copy).Tracks.Single().Name);
    }

    [Fact]
    public void SaveAs_of_an_opened_set_with_no_edits_writes_the_same_bytes()
    {
        var from = Where("From.als");

        LiveSetEditor.Create().SaveAs(from);

        var editor = LiveSetEditor.Open(from);

        editor.SaveAs(Where("To.als"));

        Assert.Equal(File.ReadAllBytes(from), File.ReadAllBytes(Where("To.als")));
        Assert.Equal(Where("To.als"), editor.Path);
    }

    [Fact]
    public void SaveAs_refuses_a_missing_folder_and_a_bad_label_and_writes_nothing()
    {
        var editor = LiveSetEditor.Create();

        Assert.Throws<DirectoryNotFoundException>(() => editor.SaveAs(Where("none/Song.als")));
        Assert.Throws<ArgumentException>(() => editor.SaveAs(" "));
        Assert.Throws<ArgumentException>(() => editor.SaveAs(Where("A.als"), backupLabel: "a/b"));
        Assert.Empty(Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public void The_readme_example_runs_and_is_the_code_in_the_readme()
    {
        var path = Where("Song.als");

        // README example begin
        var editor = LiveSetEditor.Create();
        var track = editor.AddTrack(TrackKind.Midi, 0, "Bass");

        editor.AddMidiClip(track, start: 0, end: 16, name: "Riff");
        editor.SaveAs(path);
        // README example end

        var set = LiveSet.Read(path);
        var made = set.Tracks.Single();

        Assert.Equal(("Bass", TrackKind.Midi), (made.Name, made.Kind));
        Assert.Equal(
            ("Riff", 0d, 16d),
            (
                made.MidiClips.Single().Name,
                made.MidiClips.Single().Start,
                made.MidiClips.Single().End
            )
        );
        Assert.Equal(120, set.Tempo);

        Assert.Equal(
            Lines(Source("README example begin", "README example end")),
            Lines(ReadmeBlock())
        );
    }

    internal static string[] Lines(string text) =>
        text.Split('\n')
            .Select(l => l.Trim())
            .Where(l =>
                l.Length > 0
                && !l.StartsWith("//", StringComparison.Ordinal)
                && !l.StartsWith("using ", StringComparison.Ordinal)
                && !l.StartsWith("var path =", StringComparison.Ordinal)
            )
            .ToArray();

    internal static string Source(string begin, string end, [CallerFilePath] string file = "")
    {
        var text = File.ReadAllText(file);
        var from = text.IndexOf($"// {begin}", StringComparison.Ordinal);
        var to = text.IndexOf($"// {end}", StringComparison.Ordinal);

        return text[(from + begin.Length + 3)..to];
    }

    /// <summary>The README's example under "Make a Live set from nothing", between its two comment markers.</summary>
    internal static string ReadmeBlock(
        string heading = "## Make a Live set from nothing",
        [CallerFilePath] string file = ""
    )
    {
        var readme = File.ReadAllText(
            Path.Combine(Path.GetDirectoryName(file)!, "../../../README.md")
        );
        var at = readme.IndexOf(heading, StringComparison.Ordinal);

        Assert.True(at >= 0, "the README has no such heading");

        var block = Regex.Match(readme[at..], "```csharp\n(.*?)```", RegexOptions.Singleline);

        Assert.True(block.Success, "the README has no example under its heading");

        return block.Groups[1].Value;
    }
}
