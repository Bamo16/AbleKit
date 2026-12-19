using System.Diagnostics.CodeAnalysis;
using AbleKit.Analysis;

namespace AbleKit.Sets;

/// <summary>
/// What is inside a Live set (<c>.als</c>): its tempo and time signature, locators, tracks and
/// clips. It covers the part of the format a reader needs and will not grow to all of it: devices,
/// automation other than the main track's tempo and time signature and the volume, pan and sends of tracks, MIDI notes, scenes and the rest
/// are left out. Read one with <see cref="Read"/>.
/// </summary>
/// <remarks>
/// This is a view of the file, not the file: a set is never saved by writing this model out. Every id
/// Live keeps for a track, clip, warp marker and locator is kept, so <see cref="LiveSetEditor"/> can
/// find what an edit targets and change only that text.
/// </remarks>
public sealed record LiveSet
{
    /// <summary>The program that wrote the set, as it names itself: <c>Ableton Live 12.4.6</c>.</summary>
    public required string Creator { get; init; }

    /// <summary>The file format's version, as Live stamps it: <c>12.0_12402</c>. Any version is read.</summary>
    public required string MinorVersion { get; init; }

    /// <summary>The tempo the set starts at, in beats per minute.</summary>
    public required double Tempo { get; init; }

    /// <summary>The time signature the set starts in; its <see cref="TimeSignature.Time"/> is 0.</summary>
    public required TimeSignature TimeSignature { get; init; }

    /// <summary>
    /// The tempo changes along the arrangement, in order, after the opening <see cref="Tempo"/>. Empty
    /// when the tempo is not automated.
    /// </summary>
    public IReadOnlyList<TempoChange> TempoChanges { get; init; } = [];

    /// <summary>
    /// Whether the tempo automation holds curved ramps. <see cref="TempoChanges"/> reads them as straight
    /// lines, and <see cref="LiveSetEditor.ReplaceTempoChanges"/> refuses to change a set that has them.
    /// </summary>
    public bool HasCurvedTempo { get; init; }

    /// <summary>
    /// The time signature changes along the arrangement, in order, after the opening
    /// <see cref="TimeSignature"/>; each one's <see cref="TimeSignature.Time"/> is its beat.
    /// </summary>
    public IReadOnlyList<TimeSignature> TimeSignatureChanges { get; init; } = [];

    /// <summary>
    /// The audio clip the set's tempo follows (the Leader), or null when none does. While there is one,
    /// Live writes the tempo curve itself, and <see cref="LiveSetEditor"/> refuses to edit the tempo or
    /// to move, rewarp or remove that clip.
    /// </summary>
    public ClipReference? TempoLeader =>
        Tracks
            .SelectMany(t =>
                t.AudioClips.Where(c => c.IsTempoLeader).Select(c => new ClipReference(t.Id, c.Id))
            )
            .Select(r => (ClipReference?)r)
            .FirstOrDefault();

    /// <summary>The locators, in file order.</summary>
    public IReadOnlyList<SetLocator> Locators { get; init; } = [];

    /// <summary>The audio, MIDI, group and return tracks, in the order they are in the file.</summary>
    public IReadOnlyList<SetTrack> Tracks { get; init; } = [];

    /// <summary>
    /// Reads the set at <paramref name="path"/>. The file is opened for reading and shared, so a set
    /// open in Live reads too, though what Live has not saved is not in the file.
    /// </summary>
    /// <exception cref="FileNotFoundException">There is no file at <paramref name="path"/>.</exception>
    /// <exception cref="DirectoryNotFoundException">There is no folder at <paramref name="path"/>.</exception>
    /// <exception cref="IOException">The file is locked by another program. Trying again may help.</exception>
    /// <exception cref="UnauthorizedAccessException">Reading the file is not permitted.</exception>
    /// <exception cref="InvalidDataException">
    /// The file is not a set this library recognizes: not gzip, not XML, or without an element it
    /// needs. The message names what is missing.
    /// </exception>
    public static LiveSet Read(string path)
    {
        using var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );

        return LiveSetParser.Parse(file);
    }

    /// <summary>
    /// Reads the set at <paramref name="path"/>, or returns false when there is none. A file that is
    /// there but cannot be read throws, as <see cref="Read"/> does.
    /// </summary>
    /// <exception cref="IOException">The file is locked by another program. Trying again may help.</exception>
    /// <exception cref="UnauthorizedAccessException">Reading the file is not permitted.</exception>
    /// <exception cref="InvalidDataException">
    /// The file is not a set this library recognizes. The message names what is missing.
    /// </exception>
    public static bool TryRead(string path, [NotNullWhen(true)] out LiveSet? set)
    {
        try
        {
            set = Read(path);

            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            set = null;

            return false;
        }
    }

    /// <summary>Reads a set already in memory.</summary>
    /// <exception cref="InvalidDataException">
    /// The bytes are not a set this library recognizes. The message names what is missing.
    /// </exception>
    public static LiveSet Parse(ReadOnlySpan<byte> als) =>
        LiveSetParser.Parse(new MemoryStream(als.ToArray()));

    /// <summary>
    /// Reads a set already in memory, or returns false when it is not one this library recognizes.
    /// <see cref="Parse"/> says why.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> als, [NotNullWhen(true)] out LiveSet? set)
    {
        try
        {
            set = Parse(als);

            return true;
        }
        catch (InvalidDataException)
        {
            set = null;

            return false;
        }
    }
}
