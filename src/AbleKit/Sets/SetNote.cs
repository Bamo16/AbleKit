namespace AbleKit.Sets;

/// <summary>
/// A note of a MIDI clip, as <see cref="LiveSetEditor.ReadMidiNotes"/> reads it and
/// <see cref="LiveSetEditor.ReplaceMidiNotes"/> writes it. Per-note expression, probability and velocity
/// range are not part of it, on purpose (see <see cref="LiveSetEditor.ReplaceMidiNotes"/>).
/// </summary>
/// <param name="Pitch">The MIDI key, 0 to 127; 60 is middle C (C3 in Live).</param>
/// <param name="Start">Where the note starts, in clip beats; see <see cref="SetMidiClip.LoopStart"/>.</param>
/// <param name="Length">How long the note is, in beats; more than 0.</param>
/// <param name="Velocity">How hard the note is struck, 1 to 127.</param>
/// <param name="OffVelocity">How fast the key is released, 0 to 127; Live's default is 64.</param>
/// <param name="IsMuted">Whether the note is deactivated, and plays nothing.</param>
public sealed record SetNote(
    int Pitch,
    double Start,
    double Length,
    double Velocity = 100,
    double OffVelocity = 64,
    bool IsMuted = false
);
