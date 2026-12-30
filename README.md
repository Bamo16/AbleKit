# AbleKit

**Read and write Ableton Live's files from .NET.** AbleKit is a C# library for what Ableton Live 12
keeps about the files in your library:

- **the analysis file** (`.asd`) beside each sample: its warp markers, warp mode, time signature,
  default clip, transients and waveform overview, which it can also write;
- **the tags** in each folder's `Ableton Folder Info` XMP store, which it can also write;
- **the tags** in Live's own file index, the database behind the browser, and every tag Live
  knows;
- **the samples your Live sets use**: which sets use a file, and pointing them at it when it moves;
- **what is inside a Live set**: tempo and time signature, locators, tracks, and audio and MIDI clips
  with their warps, read; and edited by changing only the text an edit targets. This part of the
  format is covered on purpose and no further;
  [AbleSharp](https://github.com/theokyr/AbleSharp) is another C# library for sets.

AbleKit is about the files in your library. It reads and edits the parts of a set that those files
meet, not devices or notes, and it never saves a set by writing out a model of it.

> [!CAUTION]
> **Unofficial.** Not made, endorsed or supported by Ableton. The formats are undocumented and were
> worked out from real files, so a Live update may break this library. Use at your own risk, and
> back up your library before writing tags or analysis files.

The `.asd` layout is written up in full in
[**The Ableton Live 12 analysis file**](docs/analysis-file-format.md), which, as far as I know, is
the only public description of the Live 12 format.

## Install

```
dotnet add package AbleKit --prerelease
```

.NET 10. Versions below 1.0 may change the API between releases. Analysis files are in the
`AbleKit.Analysis` namespace, tags in `AbleKit.Tags`, sets in `AbleKit.Sets`.

## Read an analysis file

```csharp
using AbleKit.Analysis;

if (AnalysisFile.TryRead(@"C:\Samples\Break.wav.asd", out var analysis))
{
    // Null until Save Default Clip is pressed, which is also when Live writes the markers.
    var clip = analysis.DefaultClip;

    if (clip != null)
        Console.WriteLine($"clip: beat {clip.Start} to {clip.End}");

    foreach (var marker in analysis.Warp.Markers)
        Console.WriteLine($"{marker.Seconds:F3} s is beat {marker.Beat}");

    // The warp holds markers, not a tempo: between two markers, the tempo is beats over seconds.
    // With fewer than two markers there is none, and TempoAt returns null.
    var tempo = analysis.Warp.TempoAt(0);

    if (tempo != null)
        Console.WriteLine($"{tempo:F2} BPM at the start");
}
```

An `AnalysisFile` holds everything in the file, in three parts named after what Live shows:

- **`Clip`**: the clip's start and end, its loop, gain, transpose and detune, HiQ, Fade, color and
  launch settings;
- **`Warp`**: the warp markers, the warp mode and every mode's settings, and the time signature;
- **`Audio`**: what Live measured in the audio: the waveform overview, the transients, and the file's
  size.

`TryRead` returns false when there is no file. Live writes one only once a sample has been opened,
so for many samples there is none. A file that is there but cannot be read throws:

| exception | means |
|---|---|
| `IOException` | another program has the file locked; trying again may help |
| `UnauthorizedAccessException` | reading the file is not permitted |
| `InvalidDataException` | the file is not one this library reads, cut short or laid out differently; the message says where reading gave up |

`AnalysisFile.Read` does the same, but throws a `FileNotFoundException` when there is no file.
`Parse` and `TryParse` read bytes already in memory.

## Change and write one

Change anything with `with`, then write the result to any path:

```csharp
var clip = analysis.Clip with { PitchCoarse = analysis.Clip.PitchCoarse + 1 };
var raised = analysis with { Clip = clip };

raised.Write(@"C:\Samples\Break (up 1).wav.asd");
```

- **Live pairs an analysis file with the audio file named the same**, minus `.asd`. Where you write
  it, and why, is up to you.
- **Writing a file back gives the bytes Live wrote**, byte for byte, checked against about two
  thousand real files. List entries carry internal ids that record a file's editing history, and
  the model keeps them: the overview's in `SampleOverview.FirstLevelId`, which a new overview
  starts at 0, and each warp marker's in its own `Id`, so the
  order you placed markers in survives, and a marker made here without one is numbered after the
  highest. Live's next-id counter, which can sit above the highest marker id when markers were
  deleted, is read into `Warp.NextMarkerId` and written back, raised only when a marker's id passes it.
- **It refuses what Live could not have written**, such as markers out of order, a saved clip with
  fewer than two markers (Live crashes on one even with Warp off: `Warp.Off` builds the pair Live
  writes) or an overview of the wrong size, with an `InvalidOperationException`, rather than leave Live to make sense of it.
- **It writes through a temporary file moved into place**, so Live never reads half a file. A file
  it cannot write throws an `IOException`, or an `UnauthorizedAccessException` where writing is not
  permitted, and nothing is written.
- `ToBytes()` gives the bytes without writing them.

## Write one for audio Live has not analyzed

Live only analyzes a sample once you open it, and only warps it once you save its default clip.
`AudioAnalysis.FromSamples` builds what Live would have measured, from samples you decode yourself
(ffmpeg's `-f f32le`, NAudio, …): the waveform overview, drawn bit for bit as Live draws it, and the
transients you give it. The library does not detect transients.

```csharp
var audio = AudioAnalysis.FromSamples(
    samples,
    channelCount: 2,
    transients: [new Transient(Position: 11025, Energy: 0.8f), /* … */],
    fileSize: new FileInfo(@"C:\Samples\Song (Vocal).flac").Length
);

AnalysisFile stem;

if (AnalysisFile.TryRead(@"C:\Samples\Song (Instrumental).flac.asd", out var sibling))
{
    // Warped like another stem of the same song that you have warped and saved…
    stem = sibling with { Audio = audio };
}
else
{
    // …or from nothing: Live's default clip and warp, set as you like.
    stem = new AnalysisFile { Audio = audio };
}

stem.Write(@"C:\Samples\Song (Vocal).flac.asd");
```

Replacing `Audio` drops everything the sibling measured in its own audio, its transient edits
included, and keeps its clip and warp. Live accepts these files and leaves them as written, as far as
it has been tried: with the full analysis of a sibling stem, with a stand-in for the part of the
analysis nobody understands, and with no transients at all.

See [Writing one](docs/analysis-file-format.md#writing-one) for what was tested.

## Read tags

```csharp
using AbleKit.Tags;

var folder = @"C:\Samples\Drums";

// The XMP store in the folder: the files directly in it, with the keywords you have hidden.
var fromXmp = new FolderInfoReader().Read(folder);

// Live's index: every file under the folder, at any depth. Read-only.
var fromIndex = new FileIndexReader(FileIndexReader.DefaultFolder).Read(folder);

if (fromIndex.TryGet(@"C:\Samples\Drums\Kick.wav", out var tags))
    Console.WriteLine(string.Join(", ", tags.Keywords)); // Drums|Kick, Key|C♯, …
```

A folder with no store, or one Live's index does not cover, reads as empty. A store or index that
cannot be read throws an `IOException`, or an `UnauthorizedAccessException` where reading is not
permitted. One Live was writing at that moment throws a
`TagStoreChangedException`, which is an `IOException`; reading again fixes it.

Keywords are raw, as Live writes them: `Category|Value`, or deeper for Live's nested tags
(`Drums|Cymbal|Crash`). `Collections` holds the browser's colored Collections the file is in,
numbered 1 to 7 from the top of Live's list; their names are yours and live elsewhere. When the two sources disagree, the index is what Live's browser shows; the
XMP can lag behind it, sometimes indefinitely.

## Write tags

Live treats any spelling it has not seen as a new tag: `Key|C#` is not Live's `Key|C♯`, and stays in
the browser until removed by hand. Check keywords against what Live knows before writing them:

```csharp
var known = new FileIndexReader(FileIndexReader.DefaultFolder).ReadKnownKeywords();
var newTags = keywords.Where(keyword => !known.Contains(keyword)).ToList();
// Ask before writing these. KeyTags.Tonics and KeyTags.Modes hold Live's own key spellings.
```

`ReadKnownKeywords` knows every keyword on a file Live has indexed, built-in and your own. A tag you
made but put on no file is missing from it.

```csharp
var kick = new TagAssignment
{
    RelativePath = "Kick.wav",
    Keywords = ["Drums|Kick", "Key|C♯", "Key|Minor"],
};

try
{
    var applied = new FolderInfoWriter().Apply(folder, [kick]);
    Console.WriteLine($"Files tagged: {applied}");
}
catch (TagStoreChangedException)
{
    Console.WriteLine("Live changed the store while it was being written; nothing was written. Try again.");
}
```

What the writer does:

- **It replaces a file's keywords** with the ones given. It does not add to them. Read the entry
  first and merge if you want to keep what is there.
- **Collections work the same way**: `Collections = [2, 5]` puts the file in exactly those, and
  `[]` takes it out of all of them. Leave `Keywords` or `Collections` null to keep what the file
  has. A number outside 1 to 7 throws an `ArgumentException`, and nothing is written.
- **It leaves every other entry alone**, in its place, and never touches hidden keywords.
- **It writes all or nothing.** A keyword that is not `Category|Value` throws an `ArgumentException`
  and nothing is written; `FolderInfoWriter.IsWellFormed` checks one first. Any well-formed keyword
  is written, including one Live does not know yet.
- **It refuses to overwrite a store Live changed** after it was read, throwing a
  `TagStoreChangedException`, and writes through a temporary file swapped into place. That narrows the race with Live; it cannot close it.
- **It writes bytes Live's way**: no BOM, LF line endings, three-space indents, and a new store
  under the file name Live itself uses.
- `Rename` moves entries to new file names, keeping their keywords, and returns how many it moved.

It keeps no backup and has no dry run. For bulk tagging from a command line, with a dry run by
default and optional backups, see [LiveTagger](https://github.com/17cupsofcoffee/LiveTagger).

## Follow a sample into your sets

Renaming or moving a sample leaves every set that uses it showing the file as missing. `LiveSets`
finds those sets and points them at the new path:

```csharp
using AbleKit.Sets;

var sets = new LiveSets(@"C:\Music\Ableton\Projects");

// Which sets use this file, by full path. Live's own backups are left out.
var users = sets.Using([@"C:\Samples\Break.wav"]);

// After moving the file: rewrite each set that used it, keeping a backup first.
var result = sets.Relink(
    [new SampleMove(@"C:\Samples\Break.wav", @"C:\Samples\Drums\Break.wav")],
    backupLabel: "MyTool"
);
```

What the relink does:

- **It changes only the sample's paths**: the file name in the relative path and the whole full path,
  in every reference to it. Nothing else in the set changes.
- **It copies each set to its project's `Backup` folder first**, as
  `Song [MyTool 2026-10-01 093000].als`, beside Live's own backups.
- **It writes the new set beside the old one and swaps it in**, so a failure leaves the set as it was.
  A set it could not rewrite is listed in `result.Failed`, to relink by hand.
- **Close the set in Live first.** Live does not lock a set it has open, and writes its own copy back
  on the next save, undoing the relink.

## Read a Live set

`LiveSet` reads what is inside a set (`.als`): its tempo and time signature, locators, tracks and the
clips in them.

```csharp
using AbleKit.Sets;

var set = LiveSet.Read(@"C:\Music\Ableton\Projects\Song Project\Song.als");

Console.WriteLine($"{set.Creator}: {set.Tempo} BPM, {set.TimeSignature.Numerator}/{set.TimeSignature.Denominator}");

foreach (var locator in set.Locators)
    Console.WriteLine($"beat {locator.Beat}: {locator.Name}");

foreach (var track in set.Tracks)
{
    foreach (var clip in track.AudioClips.Where(c => c.Location == ClipLocation.Arrangement))
    {
        // Beat 16 of the clip's warp, as a beat on the arrangement (bar 1 is beat 0).
        var beat = clip.ArrangementBeat(clipBeat: 16);
        Console.WriteLine($"{track.Name}: {clip.Name} plays its beat 16 at {beat}, from {clip.SamplePath}");
    }
}
```

It reads **part of the format, on purpose**, and will not grow to all of it:

- **What it reads, and what it leaves out:** see [what AbleKit does with sets](#what-ablekit-does-with-sets-and-what-it-doesnt).
- **Ids are kept**: the track, clip, warp marker and locator ids Live writes, so a change to the file
  can find what it targets. A clip id is unique within its track.
- **It is a view, not the file.** A set is Live's own file and this model covers part of it:
  a set written by serializing the model would lose what the model
  leaves out, so changes go through [`LiveSetEditor`](#edit-a-live-set), which edits the text.
- **Units:** arrangement positions are beats from the start of the arrangement, with bar 1 at beat 0.
  `ArrangementBeat` and `ClipBeat` convert between a beat in a clip and one on the arrangement:
  clip start, plus the clip beat, less the loop start and the start offset. That is right for the
  first pass through a looped clip, and `null` for a session clip. Numbers in the file are read with
  the invariant culture.
- **Sets Live has open** are read as saved; the file is opened shared and only read.
- An unknown Live version is read all the same. A set that is not gzip XML, or lacks an element the
  reader needs, throws `InvalidDataException` saying which; `TryRead` and `TryParse` return false
  for a missing file or unrecognized bytes.

## Edit a Live set

`LiveSetEditor` changes a set by **editing its text**, not by writing a model out. Each edit replaces
only the characters it targets, and every other character of the decompressed XML stays as Live wrote
it; with no edit made, the XML and the file's bytes come back identical. Edits are made by the ids
`LiveSet` exposes.

```csharp
using AbleKit.Analysis;
using AbleKit.Sets;

// Close the set in Live first.
var editor = LiveSetEditor.Open(@"C:\Music\Ableton\Projects\Song Project\Song.als");
var track = editor.Set.Tracks[1];
var clip = track.AudioClips[0];

var cut = editor.SetTempo(128); // unwarped clips it had to cut off at the next clip
editor.EditClip(track.Id, clip.Id, new() { Name = "Verse", Gain = 0.8, Markers = clip.Warp.Markers });
editor.EditTrack(track.Id, new() { Delay = new(-18, DelayUnit.Milliseconds) });
editor.AddLocator(64, "Chorus");

var copy = editor.DuplicateTrack(track.Id, withClips: false);

editor.Save(backupLabel: "MyTool"); // copies the set into its Backup folder first
```

What can be edited, and what cannot, is in [what AbleKit does with sets](#what-ablekit-does-with-sets-and-what-it-doesnt). Every edit changes only its own text.

Refused before anything changes: an unknown id (`KeyNotFoundException`); a marker list with fewer than
two markers, negative or repeated ids or markers that go back, an end before a start, numbers Live
could not hold (`ArgumentException`); and moving, deleting or duplicating a group track, a track
inside a group, or a return track (`InvalidOperationException`).

`Save` copies the set into its project's `Backup` folder as `Song [MyTool 2026-10-01 093000].als`,
writes the edited set beside it and swaps it in, so a failure leaves the set as it was. It refuses,
writing nothing, when the file changed since it was opened, and when the edited text no longer reads
as a set. **Close the set in Live first:** Live does not lock a set it has open and overwrites it on
its next save, undoing the edits. `ToBytes` gives the gzip bytes instead, and works on a set opened
from memory.

**Not proved:** the edits are checked against sets Live wrote, in memory, but that Live opens an edited
set without complaint is not something a test can show. Keep the backup, and open the result in Live
before relying on it. Deleting a track leaves any routing that named it as it was.

## Make a Live set from nothing

`LiveSetEditor.Create()` starts from a blank set built into the library: no tracks beyond the main
track, eight empty scenes, 120 BPM, 4/4. It is **the default set that Live 12 Lite 12.4.17 installs**
(`Resources\Builtin\Templates\DefaultLiveSet.als`), a set Live wrote (Live 12.1, file format
`12.0_12117`), with its four tracks and two return tracks removed. It holds no user name, path or
plug-in reference. Live 12.4 opens it as it opens any older set. The tracks and clips AbleKit adds
come from sets written by Live 12.4, so a created set mixes the two; that Live opens a set built
this way is checked by opening it, not by a test.

```csharp
using AbleKit.Sets;

var path = @"C:\Music\Ableton\Projects\Song Project\Song.als";

var editor = LiveSetEditor.Create();
var track = editor.AddTrack(TrackKind.Midi, 0, "Bass");

editor.AddMidiClip(track, start: 0, end: 16, name: "Riff");
editor.SaveAs(path);
```

`SaveAs` writes the set, edits included, to a new path, so any set can be a template: open it, change
it, `SaveAs` a new name. It throws `IOException` and writes nothing when a file is already there, unless
you pass `replace: true`, which copies the old file into its `Backup` folder first. The folder must
exist. Afterwards the editor belongs to the new file, and `Save` writes there; the set it was opened
from is untouched. A set from `Create` or `Parse` has no file until `SaveAs`. Saved into another
folder, the samples' relative paths are written again from there.

## Give a MIDI track a sound

A new MIDI track plays nothing until it has an instrument. A Live device preset (`.adv`, a gzipped XML
file) holds a whole device, so `AddDevice` puts one on a track as it is, with fresh pointee ids and the
next place in the chain; none of the device's settings are modeled. **AbleKit ships no presets.**
`LivePresets.DefaultInstruments()` finds the ones Live installed (on Windows, under
`%ProgramData%\Ableton\Live *` and `%ProgramFiles%\Ableton\Live *`; on macOS, under
`/Applications/Ableton Live *.app`), newest install first. **A preset on disk does not mean your
edition of Live includes the device**, so check in Live before you rely on one. Racks (`.adg`), drum kits among them, and any file that is not a device preset are
refused with a message.

```csharp
using AbleKit.Sets;

var path = @"C:\Music\Ableton\Projects\Song Project\Song.als";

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
```

## What AbleKit does with sets, and what it doesn't

Where a thing is not edited, the last column says why: **out on
purpose**, with the reason, or **not yet**, which is listed in
[#12 (set features not planned yet)](https://github.com/Bamo16/AbleKit/issues/12).

| Thing | Read | Edited | Not edited, because |
|---|---|---|---|
| Program and file version that wrote the set | yes | no | out on purpose: Live's own stamp |
| Opening tempo | yes | `SetTempo` | |
| Ends of arrangement clips with Warp off, after a tempo edit | yes | moved with the tempo, as Live does; one that would reach into the next clip is cut off there, and `SetTempo` and `ReplaceTempoChanges` return those (`ClipTrim`) | a set with curved tempo ramps: not yet |
| Tempo changes along the arrangement (jumps and straight ramps) | yes | `ReplaceTempoChanges`, the whole list | curved ramps: a set that has them is reported (`HasCurvedTempo`) and refused, never flattened |
| The clip the tempo follows (the Leader) | yes (`LiveSet.TempoLeader`) | no | while there is one, tempo edits and moving, rewarping, overwriting or removing it are refused; turning it off is not planned yet |
| Opening time signature | yes | `SetTimeSignature` | |
| Time signature changes along the arrangement | yes | `ReplaceTimeSignatureChanges`, the whole list | |
| Track volume, pan and sends, with their automation ([units and ranges](docs/set-mixer-automation.md)) | yes | `ReplaceVolumeAutomation`, `ReplacePanAutomation`, `ReplaceSendAutomation` | main track's volume and pan: not yet |
| A new set from nothing (blank: no tracks, 120 BPM, 4/4) | n/a | `LiveSetEditor.Create` | |
| Saving a set under a new path | n/a | `SaveAs`, which refuses to replace a file unless told to | |
| Arrangement loop and play position | no | `SetArrangementLoop` | |
| Locators | yes | `AddLocator`, `EditLocator`, `RemoveLocator` | |
| Audio, MIDI tracks: name, color, on/off, delay | yes | `EditTrack` | |
| Audio, MIDI tracks: add (empty, named, colored, in a group or not), move, remove, duplicate (with or without clips) | yes | `AddTrack`, `MoveTrack`, `RemoveTrack`, `DuplicateTrack` | |
| Tracks inside a group, nested groups included: add, move in, out and within, remove, duplicate | yes | `AddTrack`, `MoveTrack`, `RemoveTrack`, `DuplicateTrack` | the last track of a group is not removed or moved out |
| Group tracks: add, move, remove, duplicate | yes | no | not yet |
| Return tracks: add, move, remove | yes | no | out on purpose: every track's sends depend on them |
| Audio clip: name, color, start, end, loop, start offset, Loop, disabled | yes | `EditClip` | |
| Audio clip: end marker and the loop Live remembers while Loop is off (`OutMarker`, `HiddenLoopStart`, `HiddenLoopEnd`) | yes | `EditClip` | |
| Audio clip: fade in and out lengths (in beats, [measured](docs/set-clip-fades.md)), crossfade in | yes | `EditClip` | |
| Audio clip: warp switch, mode, markers | yes | `EditClip` | |
| Audio clip: the mode's settings (transient, granular, complex), clip time signature | yes | no | not yet |
| Audio clip: gain, transpose, detune | yes | `EditClip` | |
| Audio clip: sample path | yes | `ReplaceClipSample` | |
| Audio clip: fade curve shapes, clip envelopes | no | no | not yet |
| Adding an audio clip from a file, an empty MIDI clip; duplicating, moving, removing; overwriting, trimming and splitting what a clip lands on | n/a | `AddAudioClip`, `AddMidiClip`, `DuplicateClip`, `MoveClip`, `MoveClips`, `RemoveClip`, and `EditClip` or `EditMidiClip` with a new start or end | arrangement only; see [ADR 0002](docs/adr/0002-clips-overwrite-what-they-land-on.md) |
| Session clips and slots | yes | position and fields as an arrangement clip | adding and removing: not yet |
| MIDI clip: name, color, position, loop, start offset, Loop, disabled | yes | `EditMidiClip` | |
| MIDI notes: pitch, start, length, velocity, off velocity, muted | `ReadMidiNotes` | `ReplaceMidiNotes`, the whole list | |
| MIDI notes: per-note expression, probability, velocity range | no | no | out on purpose: replacing the notes of a clip that uses any of them is refused |
| Devices: add one from a device preset (`.adv`), such as an instrument; find Live's default instrument presets | no | `AddDevice`, `LivePresets.DefaultInstruments` | AbleKit ships no presets; the device goes in whole, at the end of the chain |
| Racks (`.adg`, drum kits among them), reading, moving, removing or changing devices and their settings | no | no | out on purpose: no model of them is kept; a device travels whole when a track is duplicated; a rack is refused ([#12 (set features not planned yet)](https://github.com/Bamo16/AbleKit/issues/12) lists what is not planned) |
| Take lanes and grooves | no | no | out on purpose |
| Scenes, automation other than the main track's tempo and time signature and tracks' volume, pan and sends, other mixer values | no | no | not yet |
| `MemorizedFirstClipName` | no | no | out on purpose: in real sets it often differs from the first clip's name, so Live does not keep the two in step |
| Sample references in many sets at once | yes (`LiveSets.Using`) | `LiveSets.Relink`, which changes only the sample's paths | |

Every edit changes only its own text (see
[ADR 0001](docs/adr/0001-edit-the-set-text-never-write-out-a-model.md)); a set is never written out
from the model.

## Compared with other projects

| | AbleKit | [AbleSharp](https://github.com/theokyr/AbleSharp) | [LiveTagger](https://github.com/17cupsofcoffee/LiveTagger) | [AbletonParsing](https://github.com/DBraun/AbletonParsing) | [ableton-asd-parser](https://github.com/Verbalize-public/ableton-asd-parser) |
|---|---|---|---|---|---|
| Language | C# library | C# library | Rust command line | Python | Python |
| Live sets (`.als`) | reads and edits tracks, clips and warps (part of the format), finds and relinks samples | reads, writes | | | |
| Live 12 `.asd` | reads, writes | | | Live 9 and 10 | reads |
| Every clip and warp setting | reads, writes | | | | |
| XMP tags | reads, writes | | reads, writes | | |
| Hidden keywords | reads | | | | |
| Live's file index | reads | | | | |
| License | MIT | MIT | MIT | MIT | none |

## Tested on

Windows, Live 12.3 to 12.4, against one library of about 950 samples. Tag stores are per folder and
paths use Windows separators; macOS is untested. Reports from other setups are welcome.

## Running the tests

`dotnet test --solution AbleKit.slnx` runs everything that needs no Ableton library: the formats
against committed fixtures, which Live wrote. The rest checks a real library and skips unless two
environment variables point at one:

| variable | holds |
|---|---|
| `ABLEKIT_SAMPLE_FOLDERS` | folders Live has analyzed and tagged, separated by `;` |
| `ABLEKIT_PROJECTS_FOLDER` | a folder of Live sets; they are only opened to read, edited in memory, and relinked as copies |

## Maintenance

Built for my own use. Issues are welcome; fixes are best-effort. A pull request with a fixture that
reproduces the problem is the fastest route.

## License

[MIT](LICENSE). The test fixture `sidecar-loop-on.asd` is from
[DBraun/AbletonParsing](https://github.com/DBraun/AbletonParsing), MIT, with its license beside it.
