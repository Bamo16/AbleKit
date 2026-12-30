# Changelog

All notable changes to AbleKit are listed here, following
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/). A release's notes are its section of this file.

## [Unreleased]

### Changed

- **Breaking: `LiveSetEditor.DeleteTrack` is now `RemoveTrack`.** Every edit uses `Add`, `Edit`, `Move`,
  `Remove` or `Duplicate`; `RemoveLocator` already did.
- **Breaking: `LiveSetEditor.PointClipAt` is now `ReplaceClipSample`.**
- **Breaking: `LiveSetEditor.MoveTrack` takes a third argument, `groupId`.** Without it, a position inside a group is
  still refused.
- **Breaking: `EditClip` and `EditMidiClip` return a `ClipEditResult`** instead of nothing. A clip given
  a new `Start` or `End` overwrites what it lands on, as [ADR 0002](docs/adr/0002-clips-overwrite-what-they-land-on.md)
  says, and the result lists the clips it trimmed, split or removed.
- **While a clip leads the tempo, `SetTempo` and `ReplaceTempoChanges` throw `InvalidOperationException`**, and so
  does every edit that would stop the tempo curve fitting the Leader: `EditClip` changing its start, end,
  loop, start offset, Loop, disabled, warp switch, mode or markers; `MoveClip`, `MoveClips`, `RemoveClip`
  and `RemoveTrack` of it; `ReplaceClipSample`; and any edit that puts another clip over it
  (`AddAudioClip`, `AddMidiClip`, `DuplicateClip`, `MoveClip(s)`, `EditClip` and `EditMidiClip` with a new
  start or end), since that would overwrite it. A copy made by `DuplicateClip` or `DuplicateTrack` is not a
  Leader. Turning a Leader off is not supported.

### Added

- **Instruments from Live's presets** (#9): `LiveSetEditor.AddDevice(trackId, presetPath)` puts the
  device of a Live device preset (`.adv`) at the end of a track's chain, whole, with every automation and
  modulation target given a fresh pointee id from `NextPointeeId` and the next place in the chain. A rack
  (`.adg` or a preset that holds one), a file that is not gzip, and one that is not a device preset are
  refused with a message that says why. `LivePresets.DefaultInstruments()` finds the default instrument
  presets of the Live installs on the machine (Windows: `%ProgramData%` and `%ProgramFiles%` under
  `Ableton\Live *`; macOS: `/Applications/Ableton Live *.app`). AbleKit ships no presets, and a preset on
  disk does not mean the user's edition of Live includes the device.
- **New sets**: `LiveSetEditor.Create()` starts from a blank set built into the library (Live 12 Lite's
  default set, written by Live 12.1, with its tracks removed: no tracks, 120 BPM, 4/4), and `SaveAs`
  writes any set to a new path, refusing to replace a file unless `replace: true`.
- **Audio clip fields**: `SetAudioClip` reads `OutMarker`, `HiddenLoopStart`, `HiddenLoopEnd`,
  `FadeInLength`, `FadeOutLength` (in beats; see `docs/set-clip-fades.md` for the measurements) and
  `CrossfadeIn`, and `ClipChanges` edits them. `ClipChanges` refuses a negative fade length.
- **`LiveSetEditor.SetArrangementLoop`** turns the arrangement loop on over a stretch and puts the play
  position in it.
- **`LiveSetEditor.SetTimeSignature`** sets the opening time signature, as `SetTempo` sets the tempo.
- **MIDI clips**: `SetMidiClip` also reads color, loop start and end, start offset, Loop and
  disabled, and `LiveSetEditor.EditMidiClip` with `MidiClipChanges` edits name, color, position, loop,
  start offset, Loop and disabled. Its notes are not touched; `ReplaceMidiNotes` changes them.
- **MIDI notes**: `LiveSetEditor.ReadMidiNotes` reads a MIDI clip's notes as `SetNote`s (pitch, start,
  length, velocity, off velocity, muted), and `ReplaceMidiNotes` replaces the whole list, written as Live
  writes it (one key track per pitch, new note ids above every id the clip has used, `IsEnabled="false"`
  for a muted note). Giving back the notes that were read changes nothing. Per-note expression,
  probability and velocity range are out on purpose: replacing the notes of a clip that uses any of
  them throws `InvalidOperationException`, so nothing is lost without a word.
- **Placing clips on the arrangement**: `LiveSetEditor.AddAudioClip` (from a file, with its `.asd`
  warp and clip settings when Live saved a default clip, else unwarped and as long as the file),
  `AddMidiClip` (empty), `DuplicateClip` (onto another track of the same kind if asked), `MoveClip`,
  `MoveClips` (several in one call, so a run of touching clips can move along without overwriting
  each other) and `RemoveClip`. A clip overwrites what it lands on: the part underneath is trimmed,
  split or removed, and what is left plays the same sample positions at the same beats (warped, looped
  and unwarped clips alike). Cut edges get no fade, a crossfade with a clip that is gone or no longer
  touches is switched off, and clip envelopes are dropped when a clip changes track. The clips are
  built from templates written by Live 12.4.17. Session slots are not covered.
  An unwarped clip counts its loop and markers in seconds.
- **Tracks**: `LiveSetEditor.AddTrack` adds an empty audio or MIDI track at a position, with a name and
  color, from a track Live 12.4 wrote. It takes the next track id and numbers its automation and
  modulation targets from `NextPointeeId`, which moves past them; it gets one send for each return
  track and one empty session slot for each scene. `AddTrack` and `MoveTrack` take a `groupId`, so a
  track can be added to, moved into, out of and within a group, nested groups included, and a track
  that enters or leaves a group has its audio output switched to or from the group. `RemoveTrack` and
  `MoveTrack` now work on tracks in a group. The last track of a group is not removed or moved out
  (it throws): an empty group is not something this library has seen Live write. Creating, moving and
  removing a group, and return tracks, stay refused.
- **Tempo and time signature changes**: `LiveSetEditor.ReplaceTempoChanges` and
  `ReplaceTimeSignatureChanges` replace the whole list after the opening value, which stays. The main
  track's manual value is set to agree with the opening event, and a list equal to the set's changes
  nothing. Tempo changes are jumps and straight ramps; `LiveSet.HasCurvedTempo` reports a set with
  curved ramps, and `ReplaceTempoChanges` refuses it rather than flatten them.
- **Volume, pan and sends**: `SetTrack` reads `Volume`, `Pan` and `Sends` as a `MixerControl` (the value at
  the start and the `AutomationPoint`s after it, with their curves), and `ReplaceVolumeAutomation`,
  `ReplacePanAutomation` and `ReplaceSendAutomation` replace a control and its automation. Values are
  checked against the range the control states for itself. The units and ranges are in
  `docs/set-mixer-automation.md`. No real set had volume or pan automation, so those lanes are written like
  the send lanes of Live's own demo songs.
- **The tempo Leader**: `SetAudioClip.IsTempoLeader` and `LiveSet.TempoLeader` report the clip the
  set's tempo follows.
- A tempo edit (`SetTempo`, `ReplaceTempoChanges`) moves the end of each arrangement clip with Warp off, as
  Live does, and cuts one off at the next clip where it would reach into it. Both return the clips they
  cut off (`ClipTrim`: track, clip, old and new end) instead of nothing.
- With Loop off, `EditClip` and `EditMidiClip` move the loop end with a new start or end that changes the
  length, and a moved or duplicated clip with Warp off keeps its seconds at the tempo it lands in.
- `ReplaceClipSample` writes the path from the set's folder to the new sample, not the old sample's folders.
- `DuplicateTrack(withClips: false)` drops the clips in the take lanes too.
- A new track never takes the id of one this editor removed, or one a routing still names.
- The README section "What AbleKit does with sets, and what it doesn't".

## [0.1.0-preview.6] - 2026-12-17

### Added

- **`LiveSet`: read what is inside a Live set (`.als`).** `LiveSet.Read`, `TryRead`, `Parse` and
  `TryParse` give the writing program and file version, the opening tempo and time signature with
  their changes along the arrangement, the locators, and the tracks (audio, MIDI, group, return) with
  name, color, group, on/off and track delay. Audio clips, arrangement and session, carry their loop,
  start offset, gain, pitch, sample path and a `Warp` with its `WarpMarker`s, ids included; MIDI
  clips carry name and position. `SetAudioClip.ArrangementBeat` and `ClipBeat` convert between a beat
  in a clip and an arrangement beat. The ids of tracks, clips, warp markers and locators are kept.
  This is a partial view: devices, notes, scenes and the rest of the format are left out, and a set is
  never written from the model.
- The set is opened shared, so a set open in Live reads too.
- **`LiveSetEditor`: edit a Live set by changing only the text each edit targets.** Open a set
  (`Open`, `Parse`), edit by the ids `LiveSet` exposes, then `ToBytes` or `Save`. Every other
  character of the decompressed XML stays as Live wrote it, and with no edit the XML and bytes come
  back identical. Edits: a clip's warp markers, warp switch and mode, position, loop, gain, pitch, name,
  color and sample (`EditClip`, `PointClipAt`); a track's delay, switch, name and color, and moving,
  deleting and duplicating it (`EditTrack`, `MoveTrack`, `DeleteTrack`, `DuplicateTrack`);
  locators (`AddLocator`, `EditLocator`, `RemoveLocator`); and the opening tempo (`SetTempo`).
  Moving, deleting or duplicating a group track, a track in a group or a return track is refused.
  `Save` backs the set up into its `Backup` folder first, as `LiveSets.Relink` does, and refuses a
  file that changed since it was opened. Checked by hand in Live on one set: an edited set (a track
  delay changed, tracks duplicated) opened as expected, and saving it changed nothing.

## [0.1.0-preview.5] - 2026-12-14

### Changed

- **Breaking: `WarpMarker` gained an `Id`, so two markers at the same position with different ids
  are no longer equal.** Record equality, `==` and `Equals` now compare the id along with
  `Seconds` and `Beat`. Where you compared markers by position, for example a marker read from a
  file against one you built, use the new `WarpMarker.SamePositionAs`. `new WarpMarker(seconds, beat)`
  still compiles and has a null `Id`, and `Deconstruct` now returns three values.
- **Breaking: `Warp` equality now compares `NextMarkerId` too, so a warp read from a file no longer
  equals one you built with the same markers.** Compare with `warp with { NextMarkerId = null }`
  where only the markers matter.
- Writing a file keeps each warp marker's `Id` instead of renumbering the list 0, 1, 2…, as Live
  does when it saves. A marker without an id is numbered from Live's next id, and the list's next id
  is written back as Live had it.
- `AnalysisFile.ToBytes` and `Write` refuse marker ids that are negative or repeated, with an
  `InvalidOperationException`. Check first with `Warp.HasValidMarkerIds`.
- Writing a file keeps the overview levels' ids and `ExtraLength` as Live wrote them, so every file
  Live wrote now writes back byte for byte. Before, an overview Live had drawn again (levels
  numbered from 4, say) was renumbered from 0, and an MP3's nonzero `ExtraLength` was written as 0.
  The overview's ids and `ExtraLength` now take part in `SampleOverview` and `AudioAnalysis` equality.

### Added

- `WarpMarker.Id`: Live's id for a marker, kept when the marker is moved; a marker added later gets a
  higher id.
- `WarpMarker.SamePositionAs`: whether two markers are at the same seconds and beat, whatever their ids.
- `Warp.NextMarkerId`: Live's counter for the next marker id, which never goes down, so after
  deletions it can sit above the highest id plus one. It is read from a file and written back, and
  raised only when a marker's id passes it.
- `Warp.HasValidMarkerIds`.
- `SampleOverview.FirstLevelId`: Live's id for the finest overview level, the others following it.
  0 for a new overview; a negative one is refused when writing.
- `AudioAnalysis.ExtraLength`: a count Live records for some MP3s, kept as read.
