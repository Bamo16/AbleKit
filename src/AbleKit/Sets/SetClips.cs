using AbleKit.Analysis;

namespace AbleKit.Sets;

/// <summary>Where a clip is kept in its track.</summary>
public enum ClipLocation
{
    /// <summary>On the arrangement's timeline, where <see cref="SetAudioClip.Start"/> and <see cref="SetAudioClip.End"/> are arrangement beats.</summary>
    Arrangement,

    /// <summary>In a session slot, where the clip has no place on the arrangement's timeline.</summary>
    Session,
}

/// <summary>
/// An audio clip of a set. Beats are Live's grid beats: in the arrangement, from the start of the
/// arrangement (bar 1 is beat 0); inside a clip, from the start of the warped sample.
/// </summary>
public sealed record SetAudioClip
{
    /// <summary>
    /// Live's id for the clip, unique in its track and kept when the clip is moved; a clip is found by
    /// its track's <see cref="SetTrack.Id"/> and this.
    /// </summary>
    public required int Id { get; init; }

    /// <summary>Whether the clip is on the arrangement or in a session slot.</summary>
    public ClipLocation Location { get; init; }

    /// <summary>The session slot's index, counted from the top scene; null for an arrangement clip.</summary>
    public int? SlotIndex { get; init; }

    /// <summary>The clip's name.</summary>
    public required string Name { get; init; }

    /// <summary>Live's color index for the clip.</summary>
    public required int Color { get; init; }

    /// <summary>
    /// Where the clip starts, in arrangement beats. For a session clip, where its playing starts
    /// inside the clip, as Live keeps it.
    /// </summary>
    public required double Start { get; init; }

    /// <summary>Where the clip ends, in arrangement beats; see <see cref="Start"/>.</summary>
    public required double End { get; init; }

    /// <summary>
    /// The start of the clip's loop region, in clip beats. With Loop off, the region is the clip's
    /// start and end in the sample.
    /// </summary>
    public required double LoopStart { get; init; }

    /// <summary>The end of the clip's loop region, in clip beats.</summary>
    public required double LoopEnd { get; init; }

    /// <summary>
    /// How far into the loop region the clip starts playing, in beats: Live's Start offset, which is
    /// only ever other than 0 with Loop on.
    /// </summary>
    public required double StartOffset { get; init; }

    /// <summary>
    /// The end marker, in clip beats. With Loop off, <see cref="LoopEnd"/> is the end Live uses; this is
    /// where the end marker was left. 0 when the clip is built by hand and not read from a set.
    /// </summary>
    public double OutMarker { get; init; }

    /// <summary>The loop start Live remembers while Loop is off, in clip beats.</summary>
    public double HiddenLoopStart { get; init; }

    /// <summary>The loop end Live remembers while Loop is off, in clip beats.</summary>
    public double HiddenLoopEnd { get; init; }

    /// <summary>
    /// The length of the clip's fade in, in beats from where the clip starts; 0 for none. Measured on
    /// warped clips only (see docs/set-clip-fades.md): Live does not hold it to the clip's length, so a clip
    /// shortened after its fade was set can hold a fade longer than itself.
    /// </summary>
    public double FadeInLength { get; init; }

    /// <summary>The length of the clip's fade out, in beats back from where the clip ends; see <see cref="FadeInLength"/>.</summary>
    public double FadeOutLength { get; init; }

    /// <summary>
    /// Whether the clip crossfades in from the clip before it (Live's <c>CrossfadeInState</c>). Live
    /// writes it only on a clip that starts where another on its track ends, and a touching clip can
    /// have it off.
    /// </summary>
    public bool CrossfadeIn { get; init; }

    /// <summary>Whether the clip's Loop switch is on.</summary>
    public required bool IsLooped { get; init; }

    /// <summary>Whether the clip is deactivated, and plays nothing.</summary>
    public required bool IsDisabled { get; init; }

    /// <summary>
    /// Whether the set's tempo follows this clip (Live's <c>IsSongTempoLeader</c>): the Leader. See
    /// <see cref="LiveSet.TempoLeader"/>.
    /// </summary>
    public bool IsTempoLeader { get; init; }

    /// <summary>
    /// The clip's warp: the switch, the mode with its settings, and the markers, the last of them the
    /// hidden one Live keeps 1/32 beat past the last visible marker, as in an analysis file. The marker
    /// ids are the ones the set holds. <see cref="Warp.NextMarkerId"/> is null: a set does not store it.
    /// </summary>
    public required Warp Warp { get; init; }

    /// <summary>The clip's gain as an amplitude factor, 1 for 0 dB.</summary>
    public required double Gain { get; init; }

    /// <summary>The clip's gain in decibels; negative infinity when the gain is 0.</summary>
    public double GainDecibels => 20 * Math.Log10(Gain);

    /// <summary>The clip's Transpose, in semitones.</summary>
    public required int PitchCoarse { get; init; }

    /// <summary>The clip's Detune, in cents.</summary>
    public required double PitchFine { get; init; }

    /// <summary>
    /// The sample's full path as the set records it, with the slashes Live wrote (forward on Windows
    /// too); empty when the set holds only a relative path.
    /// </summary>
    public required string SamplePath { get; init; }

    /// <summary>
    /// The arrangement beat that plays <paramref name="clipBeat"/>, a beat in the clip: the clip's
    /// start, plus the beat, less where the loop region starts and the start offset. Right for the
    /// first pass through the loop region, before a looped clip wraps; null for a session clip.
    /// </summary>
    public double? ArrangementBeat(double clipBeat) =>
        Location is ClipLocation.Arrangement ? Start + clipBeat - LoopStart - StartOffset : null;

    /// <summary>The inverse of <see cref="ArrangementBeat"/>: the clip beat that plays at <paramref name="arrangementBeat"/>.</summary>
    public double? ClipBeat(double arrangementBeat) =>
        Location is ClipLocation.Arrangement
            ? arrangementBeat - Start + LoopStart + StartOffset
            : null;
}

/// <summary>A MIDI clip of a set; the notes are not read.</summary>
public sealed record SetMidiClip
{
    /// <summary>Live's id for the clip, unique in its track and kept when the clip is moved.</summary>
    public required int Id { get; init; }

    /// <summary>Whether the clip is on the arrangement or in a session slot.</summary>
    public ClipLocation Location { get; init; }

    /// <summary>The session slot's index, counted from the top scene; null for an arrangement clip.</summary>
    public int? SlotIndex { get; init; }

    /// <summary>The clip's name.</summary>
    public required string Name { get; init; }

    /// <summary>Live's color index for the clip.</summary>
    public int Color { get; init; }

    /// <summary>Where the clip starts, in arrangement beats; see <see cref="SetAudioClip.Start"/>.</summary>
    public required double Start { get; init; }

    /// <summary>Where the clip ends, in arrangement beats.</summary>
    public required double End { get; init; }

    /// <summary>The start of the clip's loop region, in clip beats; see <see cref="SetAudioClip.LoopStart"/>.</summary>
    public double LoopStart { get; init; }

    /// <summary>The end of the clip's loop region, in clip beats.</summary>
    public double LoopEnd { get; init; }

    /// <summary>How far into the loop region the clip starts playing, in beats.</summary>
    public double StartOffset { get; init; }

    /// <summary>Whether the clip's Loop switch is on.</summary>
    public bool IsLooped { get; init; }

    /// <summary>Whether the clip is deactivated, and plays nothing.</summary>
    public bool IsDisabled { get; init; }
}
