# Changelog

All notable changes to AbleKit are listed here, following
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/). A release's notes are its section of this file.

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
