namespace AbleKit.Sets;

/// <summary>What a track of a set holds and how it is used.</summary>
public enum TrackKind
{
    /// <summary>An audio track, which holds audio clips.</summary>
    Audio,

    /// <summary>A MIDI track, which holds MIDI clips.</summary>
    Midi,

    /// <summary>A group track, which folds the tracks whose <see cref="SetTrack.GroupId"/> is its id.</summary>
    Group,

    /// <summary>A return track, which the other tracks send to.</summary>
    Return,
}

/// <summary>The unit of a <see cref="TrackDelay"/>.</summary>
public enum DelayUnit
{
    /// <summary>Milliseconds, Live's default.</summary>
    Milliseconds,

    /// <summary>Samples.</summary>
    Samples,
}

/// <summary>A track's delay, which Live shows in the track's mixer and shifts the track's sound by.</summary>
/// <param name="Value">The delay; negative plays the track early.</param>
/// <param name="Unit">What <paramref name="Value"/> counts.</param>
public readonly record struct TrackDelay(double Value, DelayUnit Unit);

/// <summary>
/// A track of a set, with the clips Live keeps in it. The main track is not one of these: its tempo
/// and time signature are on <see cref="LiveSet"/>.
/// </summary>
public sealed record SetTrack
{
    /// <summary>
    /// Live's id for the track, unique in the set and kept when the track is moved or renamed; it is
    /// what a group's members point at with <see cref="GroupId"/>.
    /// </summary>
    public required int Id { get; init; }

    /// <summary>Whether the track is audio, MIDI, a group or a return.</summary>
    public required TrackKind Kind { get; init; }

    /// <summary>The name Live shows: the one the user typed, or the one Live gave it.</summary>
    public required string Name { get; init; }

    /// <summary>Live's color index for the track.</summary>
    public required int Color { get; init; }

    /// <summary>The <see cref="Id"/> of the group track this one is folded into; null at the top level.</summary>
    public int? GroupId { get; init; }

    /// <summary>Whether the track is on; false is the track's Activator switched off.</summary>
    public required bool IsOn { get; init; }

    /// <summary>The track's delay.</summary>
    public required TrackDelay Delay { get; init; }

    /// <summary>The track's volume, a gain factor (1 is 0 dB), and its automation; see docs/set-mixer-automation.md.</summary>
    public MixerControl Volume { get; init; } = new(1);

    /// <summary>The track's pan, from -1 (left) to 1 (right), and its automation.</summary>
    public MixerControl Pan { get; init; } = new(0);

    /// <summary>
    /// The track's sends, a gain factor each (1 is 0 dB), in the order of the return tracks they go to:
    /// the first is the send to the first return track. Empty for a track without sends.
    /// </summary>
    public IReadOnlyList<MixerControl> Sends { get; init; } = [];

    /// <summary>
    /// The audio clips in the track, arrangement clips and session clips both, in file order. Clips
    /// in take lanes are not read.
    /// </summary>
    public IReadOnlyList<SetAudioClip> AudioClips { get; init; } = [];

    /// <summary>The MIDI clips in the track, arrangement clips and session clips both, in file order.</summary>
    public IReadOnlyList<SetMidiClip> MidiClips { get; init; } = [];
}

/// <summary>A locator on the arrangement's timeline.</summary>
/// <param name="Id">Live's id for the locator, unique in the set.</param>
/// <param name="Beat">Where it sits, in beats from the start of the arrangement (bar 1 is beat 0).</param>
/// <param name="Name">The locator's name, as shown on the timeline.</param>
public sealed record SetLocator(int Id, double Beat, string Name);

/// <summary>A change of the set's tempo along the arrangement.</summary>
/// <param name="Beat">Where it takes effect, in beats from the start of the arrangement. A jump is two changes at the same beat: the old tempo held, then the new.</param>
/// <param name="Bpm">The tempo from there, in beats per minute.</param>
public readonly record struct TempoChange(double Beat, double Bpm);
