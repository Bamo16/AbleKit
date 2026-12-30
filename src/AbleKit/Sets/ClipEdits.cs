namespace AbleKit.Sets;

/// <summary>What an overwrite did to a clip that was underneath the clip that landed on it.</summary>
public enum OverwriteKind
{
    /// <summary>The part under the new clip was cut off one end; the clip is still there, shorter.</summary>
    Trimmed,

    /// <summary>
    /// The new clip landed inside it, which leaves a piece each side: the clip keeps the first piece and
    /// its id, and the later one is a new clip with an id of its own.
    /// </summary>
    Split,

    /// <summary>The new clip covered it whole, and it is gone.</summary>
    Removed,
}

/// <summary>
/// A clip of the set that an edit changed because another clip landed on it (see
/// <c>docs/adr/0002-clips-overwrite-what-they-land-on.md</c>).
/// </summary>
/// <param name="TrackId">The track the clip is on.</param>
/// <param name="ClipId">The clip's id before the edit.</param>
/// <param name="Kind">What was done to it.</param>
/// <param name="OldStart">Where the clip started, in arrangement beats, before the edit.</param>
/// <param name="OldEnd">Where the clip ended, in arrangement beats, before the edit.</param>
/// <param name="NewClipIds">
/// The ids of the clips a <see cref="OverwriteKind.Split"/> made, apart from <paramref name="ClipId"/>;
/// empty for the other kinds.
/// </param>
public sealed record ClipOverwrite(
    int TrackId,
    int ClipId,
    OverwriteKind Kind,
    double OldStart,
    double OldEnd,
    IReadOnlyList<int> NewClipIds
);

/// <summary>
/// An arrangement clip with Warp off that a tempo edit cut off at the next clip's start, so that part
/// of what it played is gone (see <see cref="LiveSetEditor.SetTempo"/>).
/// </summary>
/// <param name="TrackId">The track the clip is on.</param>
/// <param name="ClipId">The clip's id.</param>
/// <param name="OldEnd">Where the clip ended, in arrangement beats, before the edit.</param>
/// <param name="NewEnd">
/// Where it ends now: the next clip's start. That is at or past <paramref name="OldEnd"/> in beats, which
/// is short of where the clip would have had to reach to keep all of its audio.
/// </param>
public sealed record ClipTrim(int TrackId, int ClipId, double OldEnd, double NewEnd);

/// <summary>What an edit that puts clips on the arrangement made, and what it overwrote on the way.</summary>
/// <param name="ClipIds">
/// The ids of the clips the edit added, duplicated, moved or changed, in the order they were asked for.
/// A moved clip keeps its id unless the track it goes to already has a clip with it.
/// </param>
/// <param name="Overwritten">The clips of the set the edit changed because the clips it placed landed on them.</param>
public sealed record ClipEditResult(
    IReadOnlyList<int> ClipIds,
    IReadOnlyList<ClipOverwrite> Overwritten
);

/// <summary>One clip to move in <see cref="LiveSetEditor.MoveClips"/>.</summary>
/// <param name="TrackId">The track the clip is on now.</param>
/// <param name="ClipId">The clip's id.</param>
/// <param name="Start">Where the clip is to start, in arrangement beats; it keeps its length.</param>
/// <param name="ToTrackId">The track it goes to, of the same kind; null to stay on its own.</param>
public sealed record ClipMove(int TrackId, int ClipId, double Start, int? ToTrackId = null);
