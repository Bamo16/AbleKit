# Clip fades in a set

What `FadeInLength`, `FadeOutLength` and `CrossfadeInState` mean in an audio clip of a Live set, as
measured on a real library (44 sets, 865 audio clips; Live backups left out, read only). Used by
`SetAudioClip.FadeInLength`, `FadeOutLength` and `CrossfadeIn`.

## Where they are

In the clip's `<Fades>` element, beside (not inside) the clip's own `<Fade>` switch:

```xml
<Fade Value="false" />
<Fades>
  <FadeInLength Value="0" />
  <FadeOutLength Value="0.939242268148518189" />
  <ClipFadesAreInitialized Value="true" />
  <CrossfadeInState Value="1" />
  <FadeInCurveSkew /> <FadeInCurveSlope /> <FadeOutCurveSkew /> <FadeOutCurveSlope />
  <IsDefaultFadeIn Value="false" />
  <IsDefaultFadeOut Value="false" />
</Fades>
```

`Fade` was false in all 865 clips, including the 435 that have a fade length above 0, so it says
nothing about whether a clip has fades. `IsDefaultFadeIn` and `IsDefaultFadeOut` were false in every
clip, and `ClipFadesAreInitialized` true.

## The length is in beats

- All 435 clips with a fade are warped; the length is in beats of the clip's warped grid, which on an
  arrangement clip are arrangement beats.
- Where a fade fills its whole clip, it equals the clip's length in beats exactly: a 2-beat clip with
  `FadeOutLength` 2, a 13-beat clip with 13.
- As a fraction of the clip's length in beats, the longest fade is 1 or less in 432 of 435 clips. In
  seconds (at the set's tempo) 51 of 435 exceed the clip's length, so seconds cannot be the unit.
- The 3 clips that exceed it in beats (fades 5.75, 1.35 and 1.01 times the clip) were evidently
  shortened after the fade was set; Live does not clamp the stored value.
- **Not measured:** an unwarped clip with a fade (there is none in the library). Its unit is unknown,
  so `FadeInLength` documents only the warped case.

## `CrossfadeInState` is the crossfade into the clip before

Among arrangement clips on the same track:

| `CrossfadeInState` | starts where the previous clip ends | clips |
|---|---|---|
| 1 | yes | 219 |
| 0 | yes | 355 |
| 0 | no | 291 |
| 1 | no | 0 |

It is 1 only on a clip that touches the one before it, and a touching clip can have it off. Only 0 and
1 were seen. AbleKit reads it as a switch (`CrossfadeIn`) and writes 0 or 1; it does not check that
the clip touches another.
