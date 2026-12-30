#:project ../../src/AbleKit/AbleKit.csproj

// Builds the check sets of issue #11 into one folder: A (from nothing), B (a Live template with
// returns and devices) and C (a copy of one of Bamo's sets with groups). It also keeps a copy of
// each as written (_as-written) for the comparison after Live has saved them.
//
//   dotnet run tools/live-check/build.cs -- <output folder> <folder with the source samples>
//
// `--s-only` builds only the crash hunt sets (`--only=S5-travel,S6-tempo-meter` for some of them, which
// leaves their README and sample as they are); `--d` builds only set D, the edits the reviews changed.
//
// The output folder must already hold: A\Samples (If Only 40s.flac, Silence 2s.flac, the Dirt Man
// Instrumental flac with its .asd) and "Outside samples" (Outside If Only 24s.flac, Outside If Only 24s
// (replacement).flac, the Dirt Man Vocal flac with its .asd). The script never writes to a real set.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AbleKit.Analysis;
using AbleKit.Sets;

var root = Path.GetFullPath(args[0]);
var coreLibrary = @"C:\ProgramData\Ableton\Live 12 Lite\Resources\Core Library";
var gucci =
    @"P:\RYAN\Ableton\Projects\Internet Gucci (S3RL x Kreayshawn) Project\Internet Gucci (S3RL x Kreayshawn).als";
var template = Path.Combine(coreLibrary, "Templates", "Quick Start Beat.als");
var epiano = Path.Combine(
    coreLibrary,
    "Devices",
    "Instruments",
    "Simpler",
    "Piano & Keys",
    "E-Piano Cheap.adv"
);
var reverb = Path.Combine(
    coreLibrary,
    "Devices",
    "Audio Effects",
    "Reverb",
    "Room",
    "Ambience.adv"
);
var drift = LivePresets.DefaultInstruments().First(p => p.Name == "Drift").Path;
var asWritten = Path.Combine(root, "_as-written");

Directory.CreateDirectory(asWritten);

(string File, int Rate, long Frames) Audio(string path)
{
    var psi = new ProcessStartInfo("ffprobe")
    {
        RedirectStandardOutput = true,
        ArgumentList =
        {
            "-v",
            "error",
            "-select_streams",
            "a:0",
            "-show_entries",
            "stream=sample_rate,duration_ts",
            "-of",
            "csv=p=0",
            path,
        },
    };
    using var p = Process.Start(psi)!;
    var parts = p.StandardOutput.ReadToEnd().Trim().Split(',');
    p.WaitForExit();
    return (
        path,
        int.Parse(parts[0], CultureInfo.InvariantCulture),
        long.Parse(parts[1], CultureInfo.InvariantCulture)
    );
}

// The clips of the A family play at -6 dB (gain 0.5), so that nothing clips the main.
int AddQuiet(LiveSetEditor e, int track, (string File, int Rate, long Frames) a, double start)
{
    var id = AddClip(e, track, a, start);
    e.EditClip(track, id, new() { Gain = 0.5 });
    return id;
}

int AddClip(LiveSetEditor e, int track, (string File, int Rate, long Frames) a, double start) =>
    e.AddAudioClip(track, a.File, start, a.Rate, a.Frames).ClipIds[0];

// The set is saved once under a scratch name beside its final one so that clips added to it get
// the paths relative to the project folder that Live writes; the scratch file is removed.
void Finish(LiveSetEditor e, string folder, string name, string scratch)
{
    var final = Path.Combine(folder, name + ".als");

    if (File.Exists(final))
        File.Delete(final);

    e.SaveAs(final);
    File.Delete(scratch);
    File.Copy(final, Path.Combine(asWritten, name + ".als"), overwrite: true);

    var folderBackup = Path.Combine(folder, "Backup");

    if (Directory.Exists(folderBackup))
        Directory.Delete(folderBackup, recursive: true);
}

LiveSetEditor Start(LiveSetEditor e, string folder)
{
    var scratch = Path.Combine(folder, "_build.als");

    if (File.Exists(scratch))
        File.Delete(scratch);

    e.SaveAs(scratch);

    return e;
}

var inside = Path.Combine(root, "A", "Samples");
var outside = Path.Combine(root, "Outside samples");
var ifOnly = Audio(Path.Combine(inside, "If Only 40s.flac"));
var silence = Audio(Path.Combine(inside, "Silence 2s.flac"));
var dirtMan = Audio(Path.Combine(inside, "Carter Vail - Dirt Man (Instrumental - Full).flac"));
var outsideIfOnly = Audio(Path.Combine(outside, "Outside If Only 24s.flac"));
var replacement = Audio(Path.Combine(outside, "Outside If Only 24s (replacement).flac"));
var vocal = Audio(Path.Combine(outside, "Carter Vail - Dirt Man (Vocal - Full).flac"));

if (args.Contains("--d"))
{
    BuildD();
    return;
}

if (args.Contains("--s-only"))
{
    BuildStressSets();
    return;
}

// ---------------------------------------------------------------- Set A and its splits
// A is everything. A1 keeps the audio and cut edits, A2 the tempo, time signature and mixer
// automation, A3 the MIDI and devices, so that a crash in A can be put on one of three.
// R0 to R2 (bisection of the crash in A) pass a loop: the arrangement loop is on over it and play
// starts at its first beat, with two locators that say when to press play and when to stop. `only`
// keeps the tracks as they are but puts clips and automation on one track (3 or 6) alone.
void BuildA(
    string name,
    bool audio,
    bool midi,
    bool automation,
    (double Start, double Length)? loop = null,
    int? only = null,
    double? tempo = null
)
{
    // Levels: every real clip plays at -6 dB, and the two copies of the trio (tracks 2 and 3) at
    // gain 0, so one song is audible at a time and the main stays under 0 dBFS. The clips still
    // load, decode and play, so the code path is the same as at full gain.
    var scale = tempo is { } bpm ? bpm / 120 : 1;

    var trio = audio && only is null;
    var warpedTrack = audio && only is null or 3;
    var outsideTrack = audio && only is null or 6;
    var folder = Path.Combine(root, "A");
    var e = Start(LiveSetEditor.Create(), folder);
    var scratch = Path.Combine(folder, "_build.als");

    var t0 = e.AddTrack(TrackKind.Audio, 0, "1 Original uncut", 14);
    var t1 = e.AddTrack(TrackKind.Audio, 1, "2 Cut at start", 22);
    var t2 = e.AddTrack(TrackKind.Audio, 2, "3 Split in middle", 25);
    var t3 = e.AddTrack(TrackKind.Audio, 3, "4 Warped asd, fades", 8);
    var t4 = e.AddTrack(TrackKind.Midi, 4, "5 Chord Drift Reverb", 13);
    var t5 = e.AddTrack(TrackKind.Midi, 5, "6 Simpler", 19);
    var t6 = e.AddTrack(TrackKind.Audio, 6, "7 Outside, replaced", 5);

    if (trio)
    {
        // The unwarped trio: one clip, uncut; a copy with its first 2 s covered; a copy cut in the middle.
        var original = AddQuiet(e, t0, ifOnly, 0);
        var copy1 = e.DuplicateClip(t0, original, 0, t1).ClipIds[0];
        var copy2 = e.DuplicateClip(t0, original, 0, t2).ClipIds[0];
        e.EditClip(t1, copy1, new() { Gain = 0 });
        e.EditClip(t2, copy2, new() { Gain = 0 });

        Console.WriteLine($"A original {Describe(e, t0)}");
        AddQuiet(e, t1, silence, 0);
        AddQuiet(e, t2, silence, 16);
        Console.WriteLine($"A cut start {Describe(e, t1)}");
        Console.WriteLine($"A split {Describe(e, t2)}");
    }

    if (warpedTrack)
    {
        // The warped clip from its .asd, then a second one touching it with a crossfade, then a third.
        var warped = AddQuiet(e, t3, dirtMan, 96);
        var first = e.Set.Tracks.First(t => t.Id == t3).AudioClips.Single();
        Console.WriteLine(
            $"A warped (asd) start={first.Start} end={first.End} loop={first.LoopStart}-{first.LoopEnd} looped={first.IsLooped} out={first.OutMarker} warp={first.Warp.IsWarped} markers={first.Warp.Markers.Count}"
        );
        e.EditClip(
            t3,
            warped,
            new()
            {
                End = 112,
                FadeInLength = 2,
                FadeOutLength = 4,
            }
        );
        var second = AddQuiet(e, t3, dirtMan, 112);
        e.EditClip(
            t3,
            second,
            new()
            {
                End = 128,
                FadeInLength = 4,
                CrossfadeIn = true,
                FadeOutLength = 0,
            }
        );
        var third = AddQuiet(e, t3, dirtMan, 128);
        e.EditClip(
            t3,
            third,
            new()
            {
                End = 144,
                IsLooped = false,
                OutMarker = first.LoopStart + 16,
                HiddenLoopStart = first.LoopStart + 4,
                HiddenLoopEnd = first.LoopStart + 12,
                FadeOutLength = 2,
            }
        );
    }

    if (midi)
    {
        // MIDI.
        var chord = e.AddMidiClip(t4, 152, 156, "Chord").ClipIds[0];
        e.ReplaceMidiNotes(
            t4,
            chord,
            [
                new(60, 0, 2, 127),
                new(64, 0, 2, 80),
                new(67, 0, 2, 30),
                new(72, 2, 1, 100, IsMuted: true),
                new(48, -1, 1, 100),
                new(55, 5, 1, 100),
            ]
        );
        e.AddDevice(t4, drift);
        e.AddDevice(t4, reverb);

        var keys = e.AddMidiClip(t5, 160, 164, "Keys").ClipIds[0];
        e.ReplaceMidiNotes(t5, keys, [new(60, 0, 1), new(64, 1, 1), new(67, 2, 1), new(72, 3, 1)]);
        e.AddDevice(t5, epiano);
    }

    if (outsideTrack)
    {
        // A sample outside the project folder, then swapped for another.
        var outClip = AddQuiet(e, t6, outsideIfOnly, 168);
        e.ReplaceClipSample(t6, outClip, replacement.File, replacement.Rate, replacement.Frames);
        e.EditClip(t6, outClip, new() { Name = "Replaced sample" });
    }

    if (!audio && automation)
    {
        AddQuiet(e, t3, silence, 96);
        AddQuiet(e, t6, silence, 168);
    }

    if (automation && only is null or 3)
    {
        // Mixer automation: volume with a ramp, a step and a curve.
        e.ReplaceVolumeAutomation(
            t3,
            new(
                1,
                [
                    new(100, 1),
                    new(108, 0.25),
                    new(116, 0.25),
                    new(116, 1),
                    new(140, 0.1, new AutomationCurve(0.2, 0.9, 0.8, 0.1)),
                ]
            )
        );
    }

    if (automation && only is null or 6)
    {
        // Pan with a ramp and a step.
        e.ReplacePanAutomation(t6, new(-1, [new(176, -1), new(192, 1), new(200, 1), new(200, 0)]));
    }

    if (automation && only is null)
    {
        // Tempo: hold 120, ramp to 150, hold, jump to 100. Time signature: 3/4, then 6/8.
        e.ReplaceTempoChanges([
            new(232, 120 * scale),
            new(264, 150 * scale),
            new(296, 150 * scale),
            new(296, 100 * scale),
        ]);
        e.ReplaceTimeSignatureChanges([new(3, 4, 304), new(6, 8, 316)]);
    }

    if (trio)
    {
        e.AddLocator(0, "A1 tracks 1-3 play one song, no echo");
        e.AddLocator(4, "A2 track 2 (gain 0, silent) starts");
        e.AddLocator(16, "A3 track 3 (gain 0) silent until 20");
        e.AddLocator(20, "A4 track 3 (gain 0) back");
    }

    if (trio)
    {
        e.AddLocator(96, "A5 track 4 fades in");
        e.AddLocator(112, "A7 crossfade into clip 2");
        e.AddLocator(128, "A9 clip 3: Loop off, hidden loop 8-16");
    }

    if (midi)
    {
        e.AddLocator(152, "A10 chord C3 E3 G3, C3 loudest");
        e.AddLocator(160, "A11 Simpler plays C3 E3 G3 C4");
    }

    if (audio && automation && only is null)
    {
        e.AddLocator(168, "A12 track 7 other sample; pan sweeps");
    }

    if (automation && only is null)
    {
        e.AddLocator(100, "A6 track 4 volume falls to 108");
        e.AddLocator(116, "A8 track 4 volume steps up");
        e.AddLocator(232, "A13 tempo 120 rises to 150 at 264");
        e.AddLocator(296, "A14 tempo drops to 100");
        e.AddLocator(304, "A15 3/4, then 6/8 at 316");
    }

    if (tempo is { } t)
        e.SetTempo(t);

    if (loop is { } l)
    {
        e.AddLocator(l.Start, "START: press play, let it loop for 1 minute");
        e.AddLocator(l.Start + l.Length, "STOP: press Space after 1 minute");
        e.SetArrangementLoop(l.Start, l.Length);
    }

    Finish(e, folder, name, scratch);
}

BuildA("A", audio: true, midi: true, automation: true);
BuildA("A1", audio: true, midi: false, automation: false);
BuildA("A2", audio: false, midi: false, automation: true);
BuildA("A3", audio: false, midi: true, automation: false);

// The bisection series: R0 is A with a loop over bars 45-53 (the pan sweep and jump of track 7) and
// play starting at bar 45; R1 is track 7 alone (its real clip and pan automation); R2 is track 4
// alone (its warped, faded clips and volume automation) looped over bars 25-37. All at tempo 120.
BuildA("R0", audio: true, midi: true, automation: true, loop: (176, 32));
BuildA("R1", audio: true, midi: false, automation: true, loop: (176, 32), only: 6);
BuildA("R2", audio: true, midi: false, automation: true, loop: (96, 48), only: 3);

// R3 to R5 pair A's parts, over bars 37-53 (beats 144-208: the MIDI clips at bars 39-43, track 7 and
// its pan step at bar 51) at tempo 240, so a pass is 16 s. R3 = A2 + A3 (automation, MIDI, devices; no
// real audio), R4 = A1 + A3 (real audio, MIDI, devices; no automation), R5 = A1 + A2 (real audio,
// automation; no MIDI). Where automation is present the tempo points are doubled (240, 300, 300,
// 200) so the first one agrees with the set tempo; they and the time signatures lie after the loop.
BuildA("R3", audio: false, midi: true, automation: true, loop: (144, 64), tempo: 240);
BuildA("R4", audio: true, midi: true, automation: false, loop: (144, 64), tempo: 240);
BuildA("R5", audio: true, midi: false, automation: true, loop: (144, 64), tempo: 240);

// ---------------------------------------------------------------- Set B
{
    var folder = Path.Combine(root, "B");
    var e = Start(LiveSetEditor.Parse(File.ReadAllBytes(template)), folder);
    var scratch = Path.Combine(folder, "_build.als");
    var count = e.Set.Tracks.Count(t => t.Kind != TrackKind.Return);

    e.SetTimeSignature(3, 4);

    var audioA = e.AddTrack(TrackKind.Audio, count, "5 Added audio", 17);
    var audioB = e.AddTrack(TrackKind.Audio, count + 1, "6 Duplicate here", 30);
    var midi = e.AddTrack(TrackKind.Midi, count + 2, "7 Added MIDI", 4);

    var clip = AddClip(e, audioA, vocal, 0);
    var live = e.Set.Tracks.First(t => t.Id == audioA).AudioClips.Single();
    Console.WriteLine(
        $"B vocal asd start={live.Start} end={live.End} warped={live.Warp.IsWarped} loop={live.LoopStart}-{live.LoopEnd}"
    );
    e.EditClip(audioA, clip, new() { End = 32 });
    e.DuplicateClip(audioA, clip, 0, audioB);

    var notes = e.AddMidiClip(midi, 0, 8, "Notes").ClipIds[0];
    e.ReplaceMidiNotes(midi, notes, [new(60, 0, 2), new(67, 2, 2), new(64, 4, 2), new(72, 6, 2)]);
    e.AddDevice(midi, epiano);

    // Send A (the first return) on the added audio track: ramp up, a step down, a curve.
    e.ReplaceSendAutomation(
        audioA,
        0,
        new(
            0.0003162277571,
            [
                new(8, 0.0003162277571),
                new(16, 1),
                new(24, 1),
                new(24, 0.25),
                new(32, 0.5, new AutomationCurve(0.2, 0.9, 0.8, 0.1)),
            ]
        )
    );
    e.ReplaceVolumeAutomation(audioB, new(1, [new(8, 1), new(16, 0.3), new(24, 0.3), new(24, 1)]));
    e.ReplacePanAutomation(audioB, new(0, [new(8, 0), new(16, -1), new(24, -1), new(24, 1)]));

    e.AddLocator(0, "B1 track 5 vocal, warped by its .asd");
    e.AddLocator(8, "B2 track 5 send A starts rising");
    e.AddLocator(16, "B3 send A full; track 6 pan left");
    e.AddLocator(24, "B4 send A steps down; track 6 jumps");
    e.AddLocator(32, "B5 track 5 clip ends");

    Finish(e, folder, "B", scratch);
}

// ---------------------------------------------------------------- Set C
{
    var folder = Path.Combine(root, "C");
    var e = Start(LiveSetEditor.Parse(File.ReadAllBytes(gucci)), folder);
    var scratch = Path.Combine(folder, "_build.als");

    // Ids in Internet Gucci: groups 30 (S3RL: INST 23, VOX 29) and 31 (KREAY: VOX 24, ONEBIGROOM 27).
    int Index(int id) => e.Set.Tracks.ToList().FindIndex(t => t.Id == id);
    int LastIndexOf(int group) =>
        e.Set.Tracks.ToList().FindLastIndex(t => t.Id == group || t.GroupId == group);

    e.RemoveTrack(27);

    var newAudio = e.AddTrack(TrackKind.Audio, Index(30) + 1, "NEW audio", 17, groupId: 30);
    var newMidi = e.AddTrack(TrackKind.Midi, LastIndexOf(31) + 1, "NEW MIDI", 4, groupId: 31);

    AddClip(e, newAudio, outsideIfOnly, 0);

    var notes = e.AddMidiClip(newMidi, 0, 4, "Notes").ClipIds[0];
    e.ReplaceMidiNotes(
        newMidi,
        notes,
        [new(60, 0, 1), new(67, 1, 1), new(64, 2, 1), new(72, 3, 1)]
    );
    e.AddDevice(newMidi, drift);

    // VOX 29 leaves S3RL and goes to the start of KREAY; INST 23 leaves S3RL for the end of the set.
    e.MoveTrack(29, Index(31), 31);
    e.MoveTrack(23, e.Set.Tracks.Count - 1);
    // Within KREAY: VOX 24 moves to the front, ahead of VOX 29.
    e.MoveTrack(24, Index(31) + 1, 31);

    foreach (var t in e.Set.Tracks)
        Console.WriteLine($"C {t.Id} {t.Kind} '{t.Name}' group={t.GroupId}");

    e.AddLocator(0, "C1 NEW audio plays through S3RL");
    e.AddLocator(8, "C2 NEW MIDI through KREAY");

    Finish(e, folder, "C", scratch);
}

// ---------------------------------------------------------------- Stress sets S1-S4
// A2 crashes Live's UI thread, rarely, with automation lanes showing. Each S set amplifies one suspect
// (same-time tempo steps, meter changes, same-time mixer steps) and S4 is the control (the same density
// as ramps only), so the set that holds the trigger crashes fast. All of them: silence clips only, an
// 8 bar arrangement loop from bar 1, loop on, automation mode on with the automated parameter's lane
// showing on every automated track and on Main.
//
// Lane indices (SelectedEnvelope) are inferred from Live's own saves: an audio track's list is Track
// Activator 0, Volume 1, Pan 2 (a guess from one save); the main track's default, 4, is Song Tempo;
// Time Signature (5) is a guess. The mode flag and the lane shape are as Live wrote them.
// S5 to S7 each amplify what A2 has and S1 to S4 lack (a structural diff, 2026-12-23):
// S5 the playhead travelling (loop off, automation 240 bars long, locators; A2 crashed around bars
// 42-51, S1-S4 never left bars 1-8), S6 tempo and time signature automation in one set in A2's shapes
// (ramp, hold, same-time drop) with both lanes on Main, S7 curved segments and A2's two MIDI tracks.
// `--s-only` after the output folder builds only the S sets (the other sets stay as they are).
void BuildStressSets()
{
    var wanted = args.FirstOrDefault(a => a.StartsWith("--only=", StringComparison.Ordinal))
        ?[7..].Split(',');
    var sFolder = Path.Combine(root, "S");
    Directory.CreateDirectory(Path.Combine(sFolder, "Samples"));

    if (wanted is null || !File.Exists(Path.Combine(sFolder, "Samples", "Silence 2s.flac")))
        File.Copy(
            silence.File,
            Path.Combine(sFolder, "Samples", "Silence 2s.flac"),
            overwrite: true
        );

    var sSilence = Audio(Path.Combine(sFolder, "Samples", "Silence 2s.flac"));

    void BuildS(
        string name,
        int tracks,
        Func<IEnumerable<TempoChange>>? tempo,
        Func<IReadOnlyList<AbleKit.Analysis.TimeSignature>>? meter,
        Func<(MixerControl Volume, MixerControl Pan)>? mixer,
        int[] mainLanes,
        double? loop = 32,
        bool travel = false,
        int midiTracks = 0
    )
    {
        if (wanted is not null && !wanted.Contains(name))
            return;

        var e = Start(LiveSetEditor.Create(), sFolder);
        var scratch = Path.Combine(sFolder, "_build.als");

        for (var i = 0; i < tracks; i++)
        {
            var t = e.AddTrack(TrackKind.Audio, i, $"{i + 1} Silence", 14);
            AddQuiet(e, t, sSilence, 0);

            // Where A2's own clips sit.
            if (travel)
            {
                AddQuiet(e, t, sSilence, 96);
                AddQuiet(e, t, sSilence, 168);
            }

            if (mixer is not null)
            {
                var (v, p) = mixer();
                e.ReplaceVolumeAutomation(t, v);
                e.ReplacePanAutomation(t, p);
            }
        }

        // Empty, between the audio tracks as A2 has them.
        for (var i = 0; i < midiTracks; i++)
            e.AddTrack(TrackKind.Midi, 4 + i, $"MIDI {i + 1}", 13);

        if (travel)
        {
            e.SetTempo(240);

            for (var beat = 64; beat < 960; beat += 64)
                e.AddLocator(beat, $"bar {beat / 4 + 1}");
        }

        if (tempo is not null)
            e.ReplaceTempoChanges(tempo().ToList());

        if (meter is not null)
            e.ReplaceTimeSignatureChanges(meter());

        if (loop is { } length)
            e.SetArrangementLoop(0, length);

        var final = Path.Combine(sFolder, name + ".als");

        if (File.Exists(final))
            File.Delete(final);

        e.SaveAs(final);
        File.Delete(scratch);
        ShowLanes(final, mixer is not null ? [1, 2] : [], mainLanes);
        File.Copy(final, Path.Combine(asWritten, name + ".als"), overwrite: true);

        var backup = Path.Combine(sFolder, "Backup");

        if (Directory.Exists(backup))
            Directory.Delete(backup, recursive: true);
    }

    // Puts Live in automation mode, gives each audio track a lane per entry of trackLanes and the main
    // track one per entry of mainLanes. Tracks with no entries keep Live's default lane.
    void ShowLanes(string path, int[] trackLanes, int[] mainLanes)
    {
        string text;

        using (
            var gz = new System.IO.Compression.GZipStream(
                File.OpenRead(path),
                System.IO.Compression.CompressionMode.Decompress
            )
        )
        using (var r = new StreamReader(gz))
            text = r.ReadToEnd();

        string Lanes(int[] envs) =>
            string.Concat(
                envs.Select(
                    (env, i) =>
                        $"<AutomationLane Id=\"{i}\"><SelectedDevice Value=\"1\" /><SelectedEnvelope Value=\"{env}\" /><IsContentSelectedInDocument Value=\"false\" /><LaneHeight Value=\"68\" /></AutomationLane>"
                )
            );

        var lane = new Regex(
            "(<AutomationLanes>\\s*<AutomationLanes>)\\s*<AutomationLane Id=\"0\">.*?</AutomationLane>",
            RegexOptions.Singleline
        );
        var starts = Regex
            .Matches(text, "<(?:AudioTrack|MainTrack) ")
            .Select(m => m.Index)
            .Append(text.Length)
            .ToList();
        var parts = new List<string> { text[..starts[0]] };

        for (var i = 0; i < starts.Count - 1; i++)
        {
            var chunk = text[starts[i]..starts[i + 1]];
            var envs = chunk.StartsWith("<MainTrack") ? mainLanes : trackLanes;

            parts.Add(
                envs.Length == 0
                    ? chunk
                    : lane.Replace(chunk, m => m.Groups[1].Value + Lanes(envs), 1)
            );
        }

        text = string.Concat(parts)
            .Replace("<AutomationMode Value=\"false\" />", "<AutomationMode Value=\"true\" />");

        using var o = new System.IO.Compression.GZipStream(
            File.Create(path),
            System.IO.Compression.CompressionLevel.Optimal
        );
        o.Write(new UTF8Encoding(false).GetBytes(text));
    }

    // A same-time step: two events at one beat, the old value and then the new, every bar.
    IEnumerable<TempoChange> TempoSteps()
    {
        var current = 100.0;

        for (var bar = 1; bar <= 15; bar++)
        {
            yield return new(bar * 4, current);
            current = current == 100 ? 150 : 100;
            yield return new(bar * 4, current);
        }
    }

    // Two events a bar, as many as the steps, each at a time of its own.
    IEnumerable<TempoChange> TempoRamps()
    {
        for (var i = 1; i <= 30; i++)
            yield return new(i * 2, i % 2 == 0 ? 100 : 150);
    }

    // A change every 2 bars, cycling 4/4, 3/4, 6/8, 7/8 (the opening 4/4 holds the first 2 bars).
    IReadOnlyList<AbleKit.Analysis.TimeSignature> Meters()
    {
        (int N, int D, double Bar)[] cycle = [(4, 4, 4), (3, 4, 3), (6, 8, 3), (7, 8, 3.5)];
        var list = new List<AbleKit.Analysis.TimeSignature>();
        var beat = 8.0;

        for (var i = 1; i < 16; i++)
        {
            var (n, d, bar) = cycle[i % 4];
            list.Add(new(n, d, beat));
            beat += 2 * bar;
        }

        return list;
    }

    // A same-time step on every beat.
    (MixerControl, MixerControl) MixerSteps()
    {
        var volume = new List<AutomationPoint>();
        var pan = new List<AutomationPoint>();

        for (var b = 1; b <= 31; b++)
        {
            var even = b % 2 == 0;
            volume.Add(new(b, even ? 0.25 : 0.5));
            volume.Add(new(b, even ? 0.5 : 0.25));
            pan.Add(new(b, even ? 0.5 : -0.5));
            pan.Add(new(b, even ? -0.5 : 0.5));
        }

        return (new(0.5, volume), new(0, pan));
    }

    // The steps' density (two events a beat), each event at a time of its own.
    (MixerControl, MixerControl) MixerRamps()
    {
        var volume = new List<AutomationPoint>();
        var pan = new List<AutomationPoint>();

        for (var i = 1; i <= 62; i++)
        {
            volume.Add(new(i * 0.5, i % 2 == 0 ? 0.5 : 0.25));
            pan.Add(new(i * 0.5, i % 2 == 0 ? -0.5 : 0.5));
        }

        return (new(0.5, volume), new(0, pan));
    }

    // S3's same-time steps, one a bar, for 240 bars.
    (MixerControl, MixerControl) LongSteps()
    {
        var volume = new List<AutomationPoint>();
        var pan = new List<AutomationPoint>();

        for (var bar = 1; bar < 240; bar++)
        {
            var (from, to) = bar % 2 == 0 ? (0.25, 0.5) : (0.5, 0.25);
            volume.Add(new(bar * 4, from));
            volume.Add(new(bar * 4, to));
            pan.Add(new(bar * 4, bar % 2 == 0 ? 0.5 : -0.5));
            pan.Add(new(bar * 4, bar % 2 == 0 ? -0.5 : 0.5));
        }

        return (new(0.5, volume), new(0, pan));
    }

    // A2's tempo shape once every 4 bars: hold 120, ramp to 150, hold, drop to 100 at one time.
    IEnumerable<TempoChange> A2Tempo()
    {
        for (var start = 0; start < 32; start += 16)
        {
            yield return new(start + 2, 120);
            yield return new(start + 6, 150);
            yield return new(start + 10, 150);
            yield return new(start + 10, 100);
            yield return new(start + 14, 120);
        }
    }

    // A2's meters inside the 8 bar loop: 4/4, two bars of 3/4, two of 6/8, 4/4.
    IReadOnlyList<AbleKit.Analysis.TimeSignature> A2Meters() =>
        [new(3, 4, 16), new(6, 8, 22), new(4, 4, 28)];

    // Every segment curved (A2's volume has one curve), every half beat.
    (MixerControl, MixerControl) Curves()
    {
        var (volume, pan) = MixerRamps();
        var curve = new AutomationCurve(0.2, 0.9, 0.8, 0.1);

        return (
            new(volume.Value, volume.Points.Select(p => p with { Curve = curve }).ToList()),
            new(pan.Value, pan.Points.Select(p => p with { Curve = curve }).ToList())
        );
    }

    BuildS("S1-tempo", 1, TempoSteps, null, null, [4]);
    BuildS("S2-meter", 1, null, Meters, null, [5]);
    BuildS("S3-steps", 8, null, null, MixerSteps, [4]);
    BuildS("S4-ramps", 8, TempoRamps, null, MixerRamps, [4]);
    BuildS("S5-travel", 8, null, null, LongSteps, [4], loop: null, travel: true);
    BuildS("S6-tempo-meter", 1, A2Tempo, A2Meters, null, [4, 5]);
    BuildS("S7-curves-midi", 6, null, null, Curves, [4], midiTracks: 2);

    if (wanted is not null)
        return;

    File.WriteAllText(
        Path.Combine(sFolder, "README.md"),
        """
        # AbleKit #11: crash hunt, S5 to S7 (Live 12.4.17 Lite)

        All silent (silence clips only). Run them in this order; each takes 3 minutes at most.

        - `S5-travel`: the playhead travels (loop off, 240 bars, tempo 240). Have Follow on and zoom so
          about 16 bars are on screen, so the view keeps moving.
        - `S7-curves-midi`: curved automation segments, and two empty MIDI tracks.
        - `S6-tempo-meter`: tempo and time signature automation in one set; both lanes on Main.

        For each set:
        1. Start Live fresh, then File > Open Live Set.
        2. Press Space. Show the automation lanes (`A` toggles them) if they are not showing.
        3. About every 20 s, alt-tab away and back. Now and then click a lane chooser or a lane's
           expand arrow (on Main too).
        4. Stop at 3 minutes. Don't save. Close Live.

        Note for each: crash or not, the time to the crash, the bar the playhead was at, and what you
        had just done.
        """
    );
}

BuildStressSets();

// ---------------------------------------------------------------- Set D
// One track per edit the two reviews changed, each in a stretch of its own with a locator, a clip to
// compare with where that helps, and every track at -6 dB. It is built in a folder below D and written
// to D\D.als with SaveAs, so the sample paths in it are the rewritten ones.
void BuildD()
{
    var folder = Path.Combine(root, "D");
    var samples = Path.Combine(folder, "Samples");
    var other = Path.Combine(folder, "Other folder");
    var work = Path.Combine(folder, "_work");
    var final = Path.Combine(folder, "D.als");

    if (File.Exists(final) || Directory.Exists(Path.Combine(folder, "D Project")))
        throw new IOException($"{folder} already holds a set D: move it away first.");

    foreach (var d in new[] { samples, other, work })
        Directory.CreateDirectory(d);

    // Short pieces of the drum loop, so that a whole file shows as one clip.
    (string File, int Rate, long Frames) Cut(
        string to,
        double from,
        double seconds,
        string? filter = null
    )
    {
        var psi = new ProcessStartInfo("ffmpeg")
        {
            ArgumentList =
            {
                "-v",
                "error",
                "-y",
                "-ss",
                from.ToString(CultureInfo.InvariantCulture),
                "-t",
                seconds.ToString(CultureInfo.InvariantCulture),
                "-i",
                ifOnly.File,
            },
        };

        if (filter is not null)
        {
            psi.ArgumentList.Add("-af");
            psi.ArgumentList.Add(filter);
        }

        psi.ArgumentList.Add(to);

        using var p = Process.Start(psi)!;
        p.WaitForExit();

        return p.ExitCode == 0 ? Audio(to) : throw new IOException($"ffmpeg could not write {to}");
    }

    var hit = Cut(Path.Combine(samples, "New clip 1s.flac"), 8, 1);
    var two = Cut(Path.Combine(samples, "Loop 2s.flac"), 10, 2);
    var four = Cut(Path.Combine(samples, "Loop 4s.flac"), 12, 4);
    var reversed = Cut(Path.Combine(other, "Reversed 2s.flac"), 10, 2, "areverse");

    var song = Path.Combine(samples, Path.GetFileName(dirtMan.File));
    File.Copy(dirtMan.File, song, overwrite: true);
    File.Copy(dirtMan.File + ".asd", song + ".asd", overwrite: true);
    var warped = Audio(song);

    var scratch = Path.Combine(work, "_build.als");
    var e = LiveSetEditor.Create();
    e.SaveAs(scratch);

    int Track(int index, TrackKind kind, string name, int color)
    {
        var id = e.AddTrack(kind, index, name, color);
        e.ReplaceVolumeAutomation(id, new(0.5, []));
        return id;
    }

    var t1 = Track(0, TrackKind.Audio, "Matches the full one from beat 3", 14);
    var t2 = Track(1, TrackKind.Audio, "1 bar left, then a new clip", 22);
    var t3 = Track(2, TrackKind.Audio, "3 bars of wave, no blank end", 25);
    var t4 = Track(3, TrackKind.Audio, "Moved: longer, same whole wave", 8);
    var t5 = Track(4, TrackKind.Audio, "3 clips touch, no overlap", 17);
    var t6 = Track(5, TrackKind.Audio, "Ramp: one clip, whole wave", 30);
    var t7 = Track(6, TrackKind.Audio, "Reversed wave, not missing", 5);
    var t8 = Track(7, TrackKind.Midi, "3 devices: Drift, 2 Reverbs", 13);

    SetAudioClip Clip(int track, int id) =>
        e.Set.Tracks.First(t => t.Id == track).AudioClips.First(c => c.Id == id);

    // A piece of the song from 32 beats into it, plus `from`.
    (int Id, double At) Song(int track, double start, double length, string name)
    {
        var id = AddClip(e, track, warped, start);
        var at = Clip(track, id).LoopStart + 32;
        e.EditClip(
            track,
            id,
            new()
            {
                Name = name,
                End = start + length,
                IsLooped = false,
                LoopStart = at,
                LoopEnd = at + length,
                StartOffset = 0,
                OutMarker = at + length,
                FadeInLength = 0,
                FadeOutLength = 0,
            }
        );
        return (id, at);
    }

    void Named(int track, (string File, int Rate, long Frames) a, double start, string name)
    {
        var id = AddClip(e, track, a, start);
        e.EditClip(track, id, new() { Name = name });
    }

    // 1: looped, starting a bar before its loop; a clip lands on its first two beats.
    foreach (var (start, name) in new[] { (0d, "cut"), (8d, "full") })
    {
        var (id, at) = Song(t1, start, 8, name);
        e.EditClip(
            t1,
            id,
            new()
            {
                IsLooped = true,
                LoopStart = at + 4,
                LoopEnd = at + 8,
                StartOffset = -4,
                OutMarker = at + 8,
            }
        );
    }

    Named(t1, hit, 0, "new");

    // 2: Loop off, cut at its end by a clip landing on its second bar.
    Song(t2, 16, 8, "was 2 bars");
    Named(t2, two, 20, "new");
    Song(t2, 24, 8, "full");

    // 3: Loop off, resized from 2 bars to 3.
    Song(t3, 32, 8, "2 bars");
    var (resized, _) = Song(t3, 40, 8, "resized to 3");
    e.EditClip(t3, resized, new() { End = 52 });

    // 4 to 6: unwarped clips, laid out at 120 BPM.
    Named(t4, two, 52, "at 120");
    var moved = AddClip(e, t4, two, 40);
    e.EditClip(t4, moved, new() { Name = "moved to 180" });

    foreach (var (start, name) in new[] { (72d, "a"), (76d, "b"), (80d, "c") })
        Named(t5, two, start, name);

    Named(t6, four, 96, "under the ramp");

    var trimmed = e.ReplaceTempoChanges([
        new(56, 120),
        new(56, 180),
        new(92, 180),
        new(92, 120),
        new(96, 120),
        new(112, 200),
    ]);

    foreach (var cut in trimmed)
        Console.WriteLine(
            $"D trimmed: track {cut.TrackId} clip {cut.ClipId} {cut.OldEnd} -> {cut.NewEnd}"
        );

    e.MoveClips([new(t4, moved, 60)]);

    // 7: the sample swapped for one in another folder.
    var swapped = AddClip(e, t7, two, 112);
    e.ReplaceClipSample(t7, swapped, reversed.File, reversed.Rate, reversed.Frames);
    e.EditClip(t7, swapped, new() { Name = "replaced" });

    // 8: a chain whose device ids have a gap, as after a device is deleted in Live, then one more.
    var notes = e.AddMidiClip(t8, 124, 132, "Notes").ClipIds[0];
    e.ReplaceMidiNotes(
        t8,
        notes,
        [new(60, 0, 2, 60), new(64, 2, 2, 60), new(67, 4, 2, 60), new(72, 6, 2, 60)]
    );
    e.AddDevice(t8, drift);
    e.AddDevice(t8, reverb);
    e.AddDevice(t8, reverb);

    foreach (
        var (beat, name) in new[]
        {
            (0d, "1 cut at start"),
            (16d, "2 cut at end"),
            (32d, "3 resized"),
            (52d, "4 moved"),
            (72d, "5 tempo up"),
            (96d, "6 ramp"),
            (112d, "7 replaced"),
            (124d, "8 devices"),
        }
    )
        e.AddLocator(beat, name);

    e.SaveAs(scratch, replace: true);

    // Takes the middle device (id 1) out of the text, then adds another through the editor.
    string text;

    using (
        var gz = new System.IO.Compression.GZipStream(
            File.OpenRead(scratch),
            System.IO.Compression.CompressionMode.Decompress
        )
    )
    using (var r = new StreamReader(gz))
        text = r.ReadToEnd();

    var middle = new Regex(
        "^([ \t]+)<Reverb Id=\"1\"[^\n]*\n.*?^\\1</Reverb>\r?\n",
        RegexOptions.Singleline | RegexOptions.Multiline
    );

    if (middle.Count(text) != 1)
        throw new InvalidDataException("The middle device was not found.");

    using (
        var o = new System.IO.Compression.GZipStream(
            File.Create(scratch),
            System.IO.Compression.CompressionLevel.Optimal
        )
    )
        o.Write(new UTF8Encoding(false).GetBytes(middle.Replace(text, "", 1)));

    var again = LiveSetEditor.Open(scratch);
    again.AddDevice(t8, reverb);
    again.SaveAs(final);
    Directory.Delete(work, recursive: true);
    File.Copy(final, Path.Combine(asWritten, "D.als"), overwrite: true);

    var ramp = again.Set.Tracks.First(t => t.Id == t6).AudioClips.Single();
    Console.WriteLine($"D ramp clip ends at beat {ramp.End}");

    File.WriteAllText(
        Path.Combine(folder, "README.md"),
        """
        # AbleKit set D: open `D.als` in Live 12 Lite, Arrangement view (one locator per edit, under a minute)
        No dialog and no missing or offline sample should appear; every track should match its name.
        1: "cut" starts at beat 3 and from there looks like "full" from its beat 3. 2: "was 2 bars" is 1 bar, then "new".
        3: "resized to 3" shows wave through all 3 bars. 4: "moved to 180" is 1.5 bars, with the same whole wave as "at 120".
        5: clips a and b are 1 bar (cut), c is 1.5 bars; they touch, none overlap. 6: the clip shows its whole wave, no blank, and ends just after 27.2.
        7: "replaced" has a reversed wave (from `Other folder`). 8: the track has Drift, Reverb, Reverb; the notes play.
        Then File > Save (Live makes its own `D Project` copy) and tell the coordinator, so an agent can compare the two.
        """
    );
}

// ---------------------------------------------------------------- Checks
var pointee = new Regex("<(?:[\\w.]*Target[s.\\d]*|Pointee) Id=\"(\\d+)\"");

foreach (
    var name in new[]
    {
        "A",
        "A1",
        "A2",
        "A3",
        "R0",
        "R1",
        "R2",
        "R3",
        "R4",
        "R5",
        "B",
        "C",
        "S1-tempo",
        "S2-meter",
        "S3-steps",
        "S4-ramps",
        "S5-travel",
        "S6-tempo-meter",
        "S7-curves-midi",
    }
)
{
    var path = Path.Combine(
        root,
        name[0] is 'A' or 'R' ? "A"
            : name[0] is 'S' ? "S"
            : name,
        name + ".als"
    );
    var set = LiveSet.Read(path);
    var xml = LiveSetEditor.Open(path).ToXml();
    var ids = pointee.Matches(xml).Select(m => m.Groups[1].Value).ToList();
    var dup = ids.GroupBy(i => i).Count(g => g.Count() > 1);

    Console.WriteLine(
        $"{name}: reads back, {set.Tracks.Count} tracks, {set.Locators.Count} locators, {ids.Count} pointees, {dup} repeated, {set.Creator}"
    );
}

string Describe(LiveSetEditor e, int track) =>
    string.Join(
        " | ",
        e.Set.Tracks.First(t => t.Id == track)
            .AudioClips.Select(c =>
                $"{c.Name} {c.Start}-{c.End} loop {c.LoopStart}-{c.LoopEnd} off {c.StartOffset} out {c.OutMarker} warp={c.Warp.IsWarped}"
            )
    );
