# Volume, pan and send automation in a set

What the values of a track's volume, pan and sends mean, and how their automation is written, as
measured on two sets of files (read only): Bamo's library (44 sets, 154 tracks, Live backups left out)
and the 26 `.als` files Live installs (demo songs, templates and lesson sets: 238 tracks, 217 sends).
Used by `SetTrack.Volume`, `Pan` and `Sends`, and by `LiveSetEditor.ReplaceVolumeAutomation`,
`ReplacePanAutomation` and `ReplaceSendAutomation`. The tests that check these figures against real
sets are `TempoAndAutomationRealLibraryTests.Volume_pan_and_send_values_in_real_sets_lie_in_the_ranges_the_doc_gives`
and the write-back tests beside it.

## Where they are

In the track's `<DeviceChain>/<Mixer>`, each control with a `<Manual>` value, a stated
`<MidiControllerRange>`, and an `<AutomationTarget Id>`:

```xml
<Volume>
  <LomId Value="0" />
  <Manual Value="1" />
  <MidiControllerRange> <Min Value="0.0003162277571" /> <Max Value="1.99526238" /> </MidiControllerRange>
  <AutomationTarget Id="22447" />
  <ModulationTarget Id="22448" />
</Volume>
<Pan> ... <Min Value="-1" /> <Max Value="1" /> ... </Pan>
<Sends>
  <TrackSendHolder Id="0">
    <Send>
      <Manual Value="0.0003162277571" />
      <MidiControllerRange> <Min Value="0.0003162277571" /> <Max Value="1" /> </MidiControllerRange>
      <AutomationTarget Id="85158" />
      ...
    </Send>
    <EnabledByUser Value="true" />
  </TrackSendHolder>
</Sends>
```

Its automation is an `<AutomationEnvelope>` in the track's own `<AutomationEnvelopes>/<Envelopes>`
whose `<EnvelopeTarget>/<PointeeId>` is the control's `AutomationTarget Id`. A send is the
`TrackSendHolder` at the position of its return track, so `Sends[0]` is the send to the first return track
(that order is assumed from Live's UI, not proved from the files; 11 of the 26 Live sets have return
tracks and 11 have sends).

## The units

| control | unit | range the control states | bounds |
|---|---|---|---|
| Volume | linear gain factor, 1 = 0 dB | 0.0003162277571 to 1.99526238 | -70 dB to +6 dB |
| Pan | -1 left to 1 right, 0 centre | -1 to 1 | |
| Send | linear gain factor, 1 = 0 dB | 0.0003162277571 to 1 | -70 dB (the bottom of the knob, shown as -inf) to 0 dB |

- Volume's range was stated by 318 of 318 volume controls (301 as `0.0003162277571` to `1.99526238`, 17 as
  `0.00031622799` to `1.99526203`, the same bounds a few digits shorter). 10^(-70/20) = 0.00031623 and
  10^(6/20) = 1.99526, so the value is an amplitude factor.
- Pan: 318 of 318 state -1 to 1. `SplitStereoPanL` and `R` (Live's split-stereo mode) state the same
  range and are not read.
- Send: 217 of 217 state a minimum of `0.0003162277571` (210) or `0.00031622799` (7) and a maximum of 1.
  A send never goes above 0 dB, unlike volume.
- The Manual value of every automated control was equal to its automation's opening event (18 of 18
  send envelopes).

The editor checks a new value against the control's own stated range, with a millionth of slack for the
rounded bounds, and falls back to 0 to 2 (volume, send) or -1 to 1 (pan) when a control states none. It
refuses a value outside it rather than let Live clamp it.

## How the automation is written

- Events are `<FloatEvent Id Time Value>`; `Time` is in arrangement beats, and the first event is stamped
  `-63072000`, far before the arrangement, with the value the control starts at. `SetTrack.Volume.Value`
  is that value (or `Manual` when the control has no envelope), and `Points` are the events after it
  (the first one on a beat above 0).
- A straight line runs between two events; two on one beat are a step (Live writes a hold of the old value
  and then the jump). After the last event the value stays.
- 4 events of 650 in send automation (and many in plug-in parameters) carry `CurveControl1X`, `1Y`, `2X`,
  `2Y`: the control points of a cubic Bezier curve, each between 0 and 1, for the segment that starts at
  that event. They are read into `AutomationPoint.Curve` and written back as they were; that they bend the
  segment from this event to the next is inferred from where Live writes them, not proved in Live: of
  4613 curved events in 72 sets, none is the last of its envelope or followed by one of the same value,
  and 1202 follow one of the same value. Tempo is different: a curved tempo ramp makes `ReplaceTempoChanges` refuse the set
  (`LiveSet.HasCurvedTempo`), because a list of straight changes would flatten it. In Bamo's library
  3 sets have one.
- Event ids (`Id`) are unique in a set apart from repeats of a few (15 ids that repeat among 1883 events
  in Bamo's library). A replacement keeps the ids of the events it rewrites, in order, and gives new
  ones above the highest in the set.

## Not measured

- **No set has volume or pan automation.** Neither library has one (0 of 154 and 0 of 238 tracks), so
  the shape of a volume or pan lane is taken from the send lanes, which sit in the same place and use the
  same events; the ranges come from the controls themselves. Try one in Live before relying on it.
- **A send's automation was seen only on MIDI tracks** of Live's `Chuck Sutton - Patience` demo song.
- **A group's, return's or main track's sends** (return tracks have none in these sets) were not seen.
- Whether Live accepts a send value written with no envelope (only `Manual` changed) is the same as
  setting it in the mixer, and it was not run in Live.
