# AbleKit

The words AbleKit uses for what Ableton Live keeps in its files. Where Live has a word for something,
AbleKit uses it.

## Language

### Sets

**Set**:
A Live document (`.als`): its tracks, clips, locators, tempo and time signature.
_Avoid_: Project (the folder a set is saved in), song

**Arrangement clip**:
A clip placed on the arrangement's timeline, with a start and an end in arrangement beats.

**Session clip**:
A clip held in a session slot, with no place on the timeline.

**Arrangement beat**:
A position on the timeline, counted from the start of the arrangement, where bar 1 is beat 0.

**Clip beat**:
A position inside a clip, counted on its own warped grid.

**Loop region**:
The part of a clip between its loop start and loop end. With Loop off, it is the part of the sample the
clip plays.

**Fade**:
The volume ramp at the start or end of an arrangement clip.
_Avoid_: Envelope (Live uses that for automation and modulation)

**Crossfade**:
A fade shared by two clips that touch.

**Leader**:
A warped arrangement clip that the set's tempo follows. While there is one, Live writes the tempo
curve itself.
_Avoid_: Master, follow mode (a clip that follows is the ordinary case)

### Edits

**Overwrite**:
What a clip does to others on its track when it lands on them: the part underneath is trimmed, split
or removed.

**Duplicate**:
To make a second clip or track from an existing one, with ids of its own.
_Avoid_: Copy, clone
