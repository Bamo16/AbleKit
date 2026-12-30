using System.Text.RegularExpressions;
using System.Xml.Linq;
using AbleKit.Analysis;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>
/// Tempo, time signature and mixer automation edits on real sets, in memory (the files are only
/// opened to read, and nothing is saved). The sets are those of the real library (see
/// <see cref="RealLibrary"/>) and Live's own demo songs and templates, which are where volume, pan and
/// send automation has been seen.
/// </summary>
public sealed class TempoAndAutomationRealLibraryTests
{
    [Fact]
    public void Every_list_read_from_a_real_set_writes_back_as_the_same_text()
    {
        var done = new Dictionary<string, int>();
        List<string> wrong = [];

        foreach (var path in AllSets(RealLibrary.ProjectsFolder()))
        {
            try
            {
                foreach (var kind in WriteBack(path))
                    done[kind] = done.GetValueOrDefault(kind) + 1;
            }
            catch (Exception ex)
            {
                wrong.Add($"{Path.GetFileName(path)}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Assert.True(wrong.Count is 0, string.Join(Environment.NewLine, wrong));

        foreach (var kind in new[] { "tempo changes", "time signature changes", "volume", "pan" })
            Assert.True(done.GetValueOrDefault(kind) > 0, $"No set exercised: {kind}");
    }

    [Fact]
    public void Live_demo_sets_write_their_sends_and_curved_automation_back_as_the_same_text()
    {
        var sets = LiveFactorySets();
        Assert.SkipWhen(sets.Count is 0, "Live's demo songs are not installed.");

        var done = new Dictionary<string, int>();

        foreach (var path in sets)
        {
            foreach (var kind in WriteBack(path))
                done[kind] = done.GetValueOrDefault(kind) + 1;
        }

        Assert.True(done.GetValueOrDefault("send") > 0, "No set exercised: send");
        Assert.True(
            done.GetValueOrDefault("automated send") > 0,
            "No set exercised: automated send"
        );
        Assert.True(done.GetValueOrDefault("curved point") > 0, "No set exercised: curved point");
    }

    [Fact]
    public void A_changed_lane_in_a_real_set_reads_back_and_changes_only_the_lines_of_its_events()
    {
        var done = new Dictionary<string, int>();
        List<string> wrong = [];
        var sets = AllSets(RealLibrary.ProjectsFolder()).Concat(LiveFactorySets());

        foreach (var path in sets)
        {
            try
            {
                foreach (var kind in Change(path))
                    done[kind] = done.GetValueOrDefault(kind) + 1;
            }
            catch (Exception ex)
            {
                wrong.Add($"{Path.GetFileName(path)}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Assert.True(wrong.Count is 0, string.Join(Environment.NewLine, wrong));

        foreach (var kind in new[] { "tempo", "time signature", "volume", "pan", "send" })
            Assert.True(done.GetValueOrDefault(kind) > 0, $"No set exercised: {kind}");
    }

    [Fact]
    public void A_real_set_with_curved_tempo_ramps_is_reported_and_refused_unchanged()
    {
        var curved = AllSets(RealLibrary.ProjectsFolder())
            .Select(p => LiveSetEditor.Open(p))
            .Where(e => e.Set.HasCurvedTempo)
            .ToList();
        Assert.SkipWhen(curved.Count is 0, "No set in the library has curved tempo ramps.");

        foreach (var editor in curved)
        {
            var before = editor.ToXml();

            Assert.Throws<InvalidOperationException>(() =>
                editor.ReplaceTempoChanges(editor.Set.TempoChanges)
            );
            Assert.Throws<InvalidOperationException>(() => editor.ReplaceTempoChanges([]));
            Assert.Equal(before, editor.ToXml());
        }
    }

    [Fact]
    public void A_real_set_with_a_Leader_refuses_tempo_edits_and_the_edits_that_would_move_or_remove_it()
    {
        var led = AllSets(RealLibrary.ProjectsFolder())
            .Select(p => LiveSetEditor.Open(p))
            .Where(e => e.Set.TempoLeader is not null)
            .ToList();
        Assert.SkipWhen(led.Count is 0, "No set in the library has a clip that leads the tempo.");

        foreach (var editor in led)
        {
            var before = editor.ToXml();
            var (track, clip) = editor.Set.TempoLeader!.Value;
            var leader = editor
                .Set.Tracks.Single(t => t.Id == track)
                .AudioClips.Single(c => c.Id == clip);
            var others = editor
                .Set.Tracks.Where(t => t.Kind is TrackKind.Audio)
                .SelectMany(t =>
                    t.AudioClips.Where(c => c.Location is ClipLocation.Arrangement)
                        .Select(c => (Track: t.Id, Clip: c))
                )
                .Where(c => !c.Clip.IsTempoLeader)
                .ToList();

            Action[] refused =
            [
                () => editor.SetTempo(121),
                () => editor.ReplaceTempoChanges([]),
                () =>
                    editor.EditClip(
                        track,
                        clip,
                        new() { Start = leader.Start + 4, End = leader.End + 4 }
                    ),
                () => editor.EditClip(track, clip, new() { IsWarped = false }),
                () => editor.EditClip(track, clip, new() { Markers = leader.Warp.Markers }),
                () => editor.MoveClip(track, clip, leader.Start + 16),
                () => editor.MoveClips([new(track, clip, leader.Start + 16)]),
                () => editor.RemoveClip(track, clip),
                () => editor.RemoveTrack(track),
            ];

            foreach (var edit in refused)
            {
                Assert.Throws<InvalidOperationException>(edit);
                Assert.Equal(before, editor.ToXml());
            }

            // Anything that lands on it is refused too; a clip elsewhere on its track moves onto its start.
            var onTrack = others.Where(c => c.Track == track).Select(c => c.Clip).FirstOrDefault();

            if (onTrack is not null)
            {
                Assert.Throws<InvalidOperationException>(() =>
                    editor.MoveClip(track, onTrack.Id, leader.Start)
                );
                Assert.Equal(before, editor.ToXml());
            }

            // A name is not a rewarp.
            editor.EditClip(track, clip, new() { Name = leader.Name + " " });
            Assert.Equal(clip, editor.Set.TempoLeader!.Value.ClipId);
        }
    }

    [Fact]
    public void Volume_pan_and_send_values_in_real_sets_lie_in_the_ranges_the_doc_gives()
    {
        var ranges = new HashSet<(string, string, string)>();
        var seen = new Dictionary<string, (double Low, double High)>();
        var sets = AllSets(RealLibrary.ProjectsFolder()).Concat(LiveFactorySets()).ToList();

        foreach (var path in sets)
        {
            foreach (var control in Controls(LiveSetRealLibraryTests.RawXml(path)))
            {
                var range = control.Element("MidiControllerRange");

                ranges.Add(
                    (
                        control.Name.LocalName,
                        range?.Element("Min")?.Attribute("Value")?.Value ?? "none",
                        range?.Element("Max")?.Attribute("Value")?.Value ?? "none"
                    )
                );
            }

            foreach (var track in LiveSet.Read(path).Tracks)
            {
                Note(seen, "volume", track.Volume);
                Note(seen, "pan", track.Pan);

                foreach (var send in track.Sends)
                    Note(seen, "send", send);
            }
        }

        // The stated ranges: Live writes a rounded -70 dB and +6 dB for the bounds of a fader.
        var allowed = new HashSet<(string, string, string)>
        {
            ("Volume", "0.0003162277571", "1.99526238"),
            ("Volume", "0.00031622799", "1.99526203"),
            ("Pan", "-1", "1"),
            ("Send", "0.0003162277571", "1"),
            ("Send", "0.00031622799", "1"),
        };

        Assert.Empty(ranges.Except(allowed));
        Assert.True(seen["volume"].Low >= 0.0003162277 && seen["volume"].High <= 1.99526239);
        Assert.True(seen["pan"].Low >= -1 && seen["pan"].High <= 1);

        if (seen.TryGetValue("send", out var send1))
            Assert.True(send1.Low >= 0.0003162277 && send1.High <= 1);
    }

    /// <summary>Each track's volume, pan and sends, as the elements Live writes them in.</summary>
    private static IEnumerable<XElement> Controls(string xml) =>
        XDocument
            .Parse(xml)
            .Root!.Element("LiveSet")!
            .Element("Tracks")!
            .Elements()
            .Select(track => track.Element("DeviceChain")!.Element("Mixer")!)
            .SelectMany(mixer =>
                new[] { mixer.Element("Volume")!, mixer.Element("Pan")! }.Concat(
                    mixer
                        .Element("Sends")
                        ?.Elements("TrackSendHolder")
                        .Select(h => h.Element("Send")!)
                        ?? []
                )
            );

    private static void Note(
        Dictionary<string, (double Low, double High)> seen,
        string name,
        MixerControl control
    )
    {
        var values = control.Points.Select(p => p.Value).Append(control.Value).ToList();
        var (low, high) = seen.GetValueOrDefault(name, (double.MaxValue, double.MinValue));

        seen[name] = (Math.Min(low, values.Min()), Math.Max(high, values.Max()));
    }

    /// <summary>Writes every list a set reads back as it is and checks the text did not change.</summary>
    private static IEnumerable<string> WriteBack(string path)
    {
        var editor = LiveSetEditor.Open(path);
        var set = editor.Set;
        var before = editor.ToXml();
        var refused = set.TempoLeader is not null || set.HasCurvedTempo;

        if (refused)
            Assert.Throws<InvalidOperationException>(() =>
                editor.ReplaceTempoChanges(set.TempoChanges)
            );
        else
        {
            editor.ReplaceTempoChanges(set.TempoChanges);

            if (set.TempoChanges.Count > 0)
                yield return "tempo changes";
        }

        editor.ReplaceTimeSignatureChanges(set.TimeSignatureChanges);

        if (set.TimeSignatureChanges.Count > 0)
            yield return "time signature changes";

        foreach (var track in set.Tracks)
        {
            editor.ReplaceVolumeAutomation(track.Id, track.Volume);
            editor.ReplacePanAutomation(track.Id, track.Pan);

            yield return "volume";
            yield return "pan";

            for (var i = 0; i < track.Sends.Count; i++)
            {
                editor.ReplaceSendAutomation(track.Id, i, track.Sends[i]);

                yield return "send";

                if (track.Sends[i].Points.Count > 0)
                    yield return "automated send";

                if (track.Sends[i].Points.Any(p => p.Curve is not null))
                    yield return "curved point";
            }
        }

        Assert.Equal(before, editor.ToXml());
        Assert.False(editor.IsChanged);
    }

    /// <summary>Changes each list a set has and checks it reads back, and that only event and value lines changed.</summary>
    private static IEnumerable<string> Change(string path)
    {
        var editor = LiveSetEditor.Open(path);
        var set = editor.Set;
        var before = editor.ToXml();

        if (set.TempoLeader is null && !set.HasCurvedTempo)
        {
            TempoChange[] tempo =
            [
                new(8, set.Tempo),
                new(16, set.Tempo + 10),
                new(16, 90),
                new(48, 120),
            ];

            editor.ReplaceTempoChanges(tempo);
            Assert.Equal(tempo, editor.Set.TempoChanges);
            Assert.Equal(set.Tempo, editor.Set.Tempo);

            yield return "tempo";
        }

        TimeSignature[] signatures = [new(7, 8, 16), new(4, 4, 32)];

        editor.ReplaceTimeSignatureChanges(signatures);
        Assert.Equal(signatures, editor.Set.TimeSignatureChanges);
        Assert.Equal(set.TimeSignature, editor.Set.TimeSignature);

        yield return "time signature";

        var curve = new AutomationCurve(0.25, 0, 0.75, 1);
        var track = set.Tracks.FirstOrDefault(t => t.Kind is TrackKind.Audio or TrackKind.Midi);

        if (track is null)
            yield break;
        var volume = new MixerControl(0.5, [new(8, 0.5), new(16, 1.5, curve)]);
        var pan = new MixerControl(-0.25, [new(8, 0.75)]);

        editor.ReplaceVolumeAutomation(track.Id, volume);
        editor.ReplacePanAutomation(track.Id, pan);

        var read = editor.Set.Tracks.Single(t => t.Id == track.Id);

        Assert.Equal(volume, read.Volume);
        Assert.Equal(pan, read.Pan);

        yield return "volume";
        yield return "pan";

        if (set.Tracks.FirstOrDefault(t => t.Sends.Count > 0) is { } sending)
        {
            var send = new MixerControl(0.5, [new(4, 1), new(12, 0.25, curve)]);

            editor.ReplaceSendAutomation(sending.Id, 0, send);
            Assert.Equal(send, editor.Set.Tracks.Single(t => t.Id == sending.Id).Sends[0]);

            yield return "send";
        }

        // Everything the edits touched is an event, a manual value or the envelope they made.
        var (removed, added) = LineDiff.Of(before, editor.ToXml());
        // A tempo edit also moves the end of a clip with Warp off, which plays seconds, and cuts one
        // off that would reach into the next.
        var unwarped = set.Tracks.Any(t =>
            t.AudioClips.Any(c => c.Location is ClipLocation.Arrangement && !c.Warp.IsWarped)
        );
        var ends = unwarped
            ? @"|^\s*<CurrentEnd |^\s*<LoopEnd |^\s*<FadeOutLength |^\s*<CrossfadeInState "
            : "";
        var allowed = new Regex(
            @"^\s*<(Float|Enum)Event |^\s*<NextPointeeId |^\s*<Manual |^\s*<Envelopes />|^\s*</?Envelopes>|^\s*</?AutomationEnvelope[ >]|^\s*</?EnvelopeTarget>|^\s*<PointeeId |^\s*</?Automation>|^\s*</?Events>|^\s*<Events />|^\s*</?AutomationTransformViewState>|^\s*<IsTransformPending |^\s*<TimeAndValueTransforms />"
                + ends
        );

        Assert.All(removed.Concat(added), line => Assert.Matches(allowed, line));
    }

    private static List<string> AllSets(string projects) =>
        LiveSetRealLibraryTests.SetsIn(projects);

    /// <summary>Live's own demo songs and templates, where they are installed.</summary>
    private static List<string> LiveFactorySets()
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Ableton"
        );

        return Directory.Exists(root)
            ? [.. Directory.EnumerateFiles(root, "*.als", SearchOption.AllDirectories).Order()]
            : [];
    }
}
