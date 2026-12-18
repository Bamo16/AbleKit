using AbleKit.Analysis;

namespace AbleKit.Sets;

/// <summary>
/// What to change in an audio clip. Each property left null leaves the clip's value as it is; the
/// others are written over the clip's own text and nothing else in it is touched. Positions are beats
/// as <see cref="SetAudioClip"/> documents them.
/// </summary>
public sealed record ClipChanges
{
    /// <summary>The clip's name.</summary>
    public string? Name { get; init; }

    /// <summary>Live's color index for the clip.</summary>
    public int? Color { get; init; }

    /// <summary>Where the clip starts; an arrangement clip's <c>Time</c> follows it.</summary>
    public double? Start { get; init; }

    /// <summary>Where the clip ends; not before the start.</summary>
    public double? End { get; init; }

    /// <summary>Where the loop region starts, in clip beats.</summary>
    public double? LoopStart { get; init; }

    /// <summary>Where the loop region ends, in clip beats; not before the loop start.</summary>
    public double? LoopEnd { get; init; }

    /// <summary>How far into the loop region the clip starts playing.</summary>
    public double? StartOffset { get; init; }

    /// <summary>The Loop switch.</summary>
    public bool? IsLooped { get; init; }

    /// <summary>Whether the clip is deactivated.</summary>
    public bool? IsDisabled { get; init; }

    /// <summary>The end marker, in clip beats.</summary>
    public double? OutMarker { get; init; }

    /// <summary>The loop start Live remembers while Loop is off, in clip beats.</summary>
    public double? HiddenLoopStart { get; init; }

    /// <summary>The loop end Live remembers while Loop is off, in clip beats.</summary>
    public double? HiddenLoopEnd { get; init; }

    /// <summary>The fade in's length, in beats; 0 or more.</summary>
    public double? FadeInLength { get; init; }

    /// <summary>The fade out's length, in beats; 0 or more.</summary>
    public double? FadeOutLength { get; init; }

    /// <summary>Whether the clip crossfades in from the clip before it.</summary>
    public bool? CrossfadeIn { get; init; }

    /// <summary>The Warp switch.</summary>
    public bool? IsWarped { get; init; }

    /// <summary>The warp mode.</summary>
    public WarpMode? WarpMode { get; init; }

    /// <summary>
    /// The warp markers to put in place of the clip's, hidden last marker included as <see cref="Warp.Markers"/>
    /// holds it, so a clip's <c>Warp.Markers</c> goes back in unchanged. A marker keeps its id; one
    /// without is numbered from the highest id in use, as the analysis file writer numbers a new one.
    /// At least two, with ids not negative or repeated, seconds not going back and beats going forward.
    /// </summary>
    public IReadOnlyList<WarpMarker>? Markers { get; init; }

    /// <summary>The clip's gain as an amplitude factor, 0 or more.</summary>
    public double? Gain { get; init; }

    /// <summary>Transpose, in semitones, from -48 to 48.</summary>
    public int? PitchCoarse { get; init; }

    /// <summary>Detune, in cents, from -50 to 50.</summary>
    public double? PitchFine { get; init; }
}

/// <summary>
/// What to change in a MIDI clip. Each property left null leaves the clip's value as it is; the notes
/// are never touched. Positions are beats as <see cref="SetMidiClip"/> documents them.
/// </summary>
public sealed record MidiClipChanges
{
    /// <summary>The clip's name.</summary>
    public string? Name { get; init; }

    /// <summary>Live's color index for the clip.</summary>
    public int? Color { get; init; }

    /// <summary>Where the clip starts; an arrangement clip's <c>Time</c> follows it.</summary>
    public double? Start { get; init; }

    /// <summary>Where the clip ends; not before the start.</summary>
    public double? End { get; init; }

    /// <summary>Where the loop region starts, in clip beats.</summary>
    public double? LoopStart { get; init; }

    /// <summary>Where the loop region ends, in clip beats; not before the loop start.</summary>
    public double? LoopEnd { get; init; }

    /// <summary>How far into the loop region the clip starts playing.</summary>
    public double? StartOffset { get; init; }

    /// <summary>The Loop switch.</summary>
    public bool? IsLooped { get; init; }

    /// <summary>Whether the clip is deactivated.</summary>
    public bool? IsDisabled { get; init; }
}

/// <summary>What to change in a track. Each property left null leaves the track's value as it is.</summary>
public sealed record TrackChanges
{
    /// <summary>The name, written to both of the track's name elements.</summary>
    public string? Name { get; init; }

    /// <summary>Live's color index for the track.</summary>
    public int? Color { get; init; }

    /// <summary>Whether the track is on.</summary>
    public bool? IsOn { get; init; }

    /// <summary>The track's delay with its unit.</summary>
    public TrackDelay? Delay { get; init; }
}
