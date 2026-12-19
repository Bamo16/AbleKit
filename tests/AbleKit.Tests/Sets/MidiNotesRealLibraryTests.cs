using System.Text.RegularExpressions;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>
/// The notes of the MIDI clips of a real library (see <see cref="RealLibrary"/>), read and replaced in
/// memory: the set files are only opened to read, and nothing is saved.
/// </summary>
public sealed partial class MidiNotesRealLibraryTests
{
    [GeneratedRegex("<MidiNoteEvent [^>]*(?:Probability|VelocityDeviation)=\"")]
    private static partial Regex NoteWithExtras { get; }

    [GeneratedRegex("<PerNoteEventList |<NoteProbabilityGroup ")]
    private static partial Regex GroupsOrExpression { get; }

    [Fact]
    public void Notes_read_and_given_back_unchanged_leave_the_set_text_as_it_was()
    {
        var sets = LiveSetRealLibraryTests.SetsIn(RealLibrary.ProjectsFolder());
        Assert.SkipWhen(sets.Count is 0, "The projects folder holds no set.");

        List<string> wrong = [];
        var clips = 0;
        var notes = 0;

        foreach (var path in sets)
        {
            var editor = LiveSetEditor.Open(path);
            var raw = LiveSetRealLibraryTests.RawXml(path);
            var extras = NoteWithExtras.IsMatch(raw) || GroupsOrExpression.IsMatch(raw);

            foreach (var track in editor.Set.Tracks)
            {
                foreach (var clip in track.MidiClips)
                {
                    var read = editor.ReadMidiNotes(track.Id, clip.Id);
                    clips++;
                    notes += read.Count;

                    try
                    {
                        editor.ReplaceMidiNotes(track.Id, clip.Id, read);
                    }
                    catch (InvalidOperationException) when (extras)
                    {
                        // Refused as it should be: this clip carries what AbleKit does not keep.
                    }
                }
            }

            if (editor.ToXml() != raw || editor.IsChanged)
                wrong.Add(Path.GetRelativePath(RealLibrary.ProjectsFolder(), path));
        }

        Assert.True(wrong.Count is 0, $"Text changed in: {string.Join(", ", wrong)}");
        Assert.SkipWhen(
            clips is 0 || notes is 0,
            "No MIDI clip with notes here; point ABLEKIT_PROJECTS_FOLDER at a folder with some, such as the Lessons folder of Live's Core Library."
        );
    }

    [Fact]
    public void Replaced_notes_read_back_and_a_clip_that_uses_extras_is_refused()
    {
        var sets = LiveSetRealLibraryTests.SetsIn(RealLibrary.ProjectsFolder());
        Assert.SkipWhen(sets.Count is 0, "The projects folder holds no set.");

        List<string> wrong = [];
        var replaced = 0;
        var refused = 0;

        foreach (var path in sets)
        {
            var editor = LiveSetEditor.Open(path);

            foreach (var track in editor.Set.Tracks)
            {
                foreach (var clip in track.MidiClips)
                {
                    var read = editor.ReadMidiNotes(track.Id, clip.Id);
                    var before = editor.ToXml();
                    var name = $"{Path.GetFileName(path)} track {track.Id} clip {clip.Id}";

                    // Each note a beat later, a step softer and muted when it was not, and one more on top.
                    SetNote[] changed =
                    [
                        .. read.Select(n =>
                            n with
                            {
                                Start = n.Start + 1,
                                Velocity = Math.Max(1, n.Velocity - 1),
                                IsMuted = !n.IsMuted,
                            }
                        ),
                        new(60, 0, 0.5),
                    ];

                    try
                    {
                        editor.ReplaceMidiNotes(track.Id, clip.Id, changed);
                    }
                    catch (InvalidOperationException ex)
                        when (ex.Message.Contains("does not keep", StringComparison.Ordinal))
                    {
                        refused++;

                        if (editor.ToXml() != before)
                            wrong.Add($"{name}: refused but changed");

                        continue;
                    }

                    replaced++;

                    var back = editor.ReadMidiNotes(track.Id, clip.Id);

                    if (
                        !back.OrderBy(n => n.Pitch)
                            .ThenBy(n => n.Start)
                            .SequenceEqual(changed.OrderBy(n => n.Pitch).ThenBy(n => n.Start))
                    )
                        wrong.Add($"{name}: read back differently");

                    var ids = Regex
                        .Matches(Clip(editor.ToXml(), clip.Id, track.Id), "NoteId=\"(\\d+)\"")
                        .Select(m => int.Parse(m.Groups[1].Value))
                        .ToList();

                    if (ids.Count != ids.Distinct().Count())
                        wrong.Add($"{name}: repeated note id");
                }
            }
        }

        Assert.True(wrong.Count is 0, string.Join('\n', wrong));
        Assert.SkipWhen(replaced + refused is 0, "No set had a MIDI clip with notes.");
    }

    /// <summary>The text of one clip's <c>Notes</c>, by reading its note ids back from the set.</summary>
    private static string Clip(string xml, int clipId, int trackId)
    {
        var track = Regex.Match(xml, $"<MidiTrack Id=\"{trackId}\"[\\s\\S]*?</MidiTrack>").Value;
        var start = track.IndexOf($"<MidiClip Id=\"{clipId}\"", StringComparison.Ordinal);
        var end = track.IndexOf("</MidiClip>", start, StringComparison.Ordinal);

        return track[start..end];
    }
}
