using System.Globalization;
using System.Text;

namespace AbleKit.Sets;

public sealed partial class LiveSetEditor
{
    /// <summary>
    /// The notes of a MIDI clip, ordered by start and then pitch. A note's per-note expression,
    /// probability and velocity range are not read: see <see cref="ReplaceMidiNotes"/>.
    /// </summary>
    /// <param name="trackId">The id of the track the clip is in, <see cref="SetTrack.Id"/>.</param>
    /// <param name="clipId">The clip's id, <see cref="SetMidiClip.Id"/>.</param>
    /// <exception cref="KeyNotFoundException">There is no such track, or no MIDI clip with this id in it.</exception>
    public IReadOnlyList<SetNote> ReadMidiNotes(int trackId, int clipId) =>
        NotesOf(_xml, Clip(trackId, clipId, "MidiClip", "MIDI"));

    /// <summary>
    /// Replaces the whole list of notes of a MIDI clip. Notes are written as Live writes them: one key
    /// track per pitch, with new note ids above every id the clip has used. Giving back the notes
    /// <see cref="ReadMidiNotes"/> returned changes nothing at all. The rest of the clip, its loop
    /// included, is as it was: a note outside the loop region is kept, and Live does not play it.
    /// </summary>
    /// <remarks>
    /// Notes that overlap on one pitch are written as given: Live's own editing may not allow this; not checked.
    /// Per-note expression, probability and velocity range are out on purpose. A clip whose notes use any
    /// of them is refused, so nothing is lost without a word.
    /// </remarks>
    /// <param name="trackId">The id of the track the clip is in, <see cref="SetTrack.Id"/>.</param>
    /// <param name="clipId">The clip's id, <see cref="SetMidiClip.Id"/>.</param>
    /// <param name="notes">The clip's notes from now on, in any order; empty to clear them.</param>
    /// <exception cref="KeyNotFoundException">There is no such track, or no MIDI clip with this id in it.</exception>
    /// <exception cref="ArgumentException">A pitch is not 0 to 127, a velocity not 1 to 127, an off velocity not 0 to 127, a length not more than 0, or a number is not finite.</exception>
    /// <exception cref="InvalidOperationException">The clip's notes use per-note expression, probability or velocity range; or the clip lacks the elements that hold notes.</exception>
    public void ReplaceMidiNotes(int trackId, int clipId, IReadOnlyList<SetNote> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);

        for (var i = 0; i < notes.Count; i++)
        {
            var n = notes[i] ?? throw new ArgumentException($"note {i} is null");

            if (n.Pitch is < 0 or > 127)
                throw new ArgumentException($"note {i} has pitch {n.Pitch}, not 0 to 127");

            if (!double.IsFinite(n.Start) || !double.IsFinite(n.Length))
                throw new ArgumentException($"note {i} has a start or length that is not finite");

            if (n.Length <= 0)
                throw new ArgumentException($"note {i} has length {n.Length}, not more than 0");

            if (!(n.Velocity >= 1 && n.Velocity <= 127))
                throw new ArgumentException($"note {i} has velocity {n.Velocity}, not 1 to 127");

            if (!(n.OffVelocity >= 0 && n.OffVelocity <= 127))
                throw new ArgumentException(
                    $"note {i} has off velocity {n.OffVelocity}, not 0 to 127"
                );
        }

        var clip = Clip(trackId, clipId, "MidiClip", "MIDI");
        var holder = Required(_xml, clip, "Notes", "notes");
        var keyTracks = Required(_xml, holder, "KeyTracks", "notes");
        Required(_xml, holder, "NoteIdGenerator/NextId", "notes");

        RefuseExtras(_xml, holder);

        if (Canonical(NotesOf(_xml, clip)).SequenceEqual(Canonical(notes)))
            return;

        var used = Descendants(keyTracks)
            .Where(n => n.Name == "MidiNoteEvent")
            .Select(n => (int)NoteNumber(_xml, n, "NoteId", 0))
            .DefaultIfEmpty(0)
            .Max();
        var id = Math.Max((int)_xml.NumberOf(holder, "NoteIdGenerator/NextId"), used + 1);

        var outer = _xml.IndentOf(keyTracks);
        var unit = outer.Contains('\t', StringComparison.Ordinal) ? "\t" : "  ";
        var eol = _xml.Eol;
        var text = new StringBuilder();
        var track = 0;

        if (notes.Count is 0)
            text.Append("<KeyTracks />");
        else
        {
            var one = outer + unit;
            var two = one + unit;

            text.Append("<KeyTracks>").Append(eol);

            foreach (var key in notes.GroupBy(n => n.Pitch).OrderBy(g => g.Key))
            {
                text.Append(one).Append($"<KeyTrack Id=\"{track++}\">").Append(eol);
                text.Append(two).Append("<Notes>").Append(eol);

                foreach (var n in key.OrderBy(n => n.Start))
                {
                    text.Append(two)
                        .Append(unit)
                        .Append(
                            $"<MidiNoteEvent Time=\"{SetXml.Number(n.Start)}\" Duration=\"{SetXml.Number(n.Length)}\" Velocity=\"{SetXml.Number(n.Velocity)}\" OffVelocity=\"{SetXml.Number(n.OffVelocity)}\""
                        )
                        .Append(n.IsMuted ? " IsEnabled=\"false\"" : "")
                        .Append($" NoteId=\"{id++}\" />")
                        .Append(eol);
                }

                text.Append(two).Append("</Notes>").Append(eol);
                text.Append(two).Append($"<MidiKey Value=\"{key.Key}\" />").Append(eol);
                text.Append(one).Append("</KeyTrack>").Append(eol);
            }

            text.Append(outer).Append("</KeyTracks>");
        }

        Commit([
            new Splice(keyTracks.Start, keyTracks.End, text.ToString()),
            _xml.SetValue(
                holder,
                "NoteIdGenerator/NextId",
                id.ToString(CultureInfo.InvariantCulture)
            ),
        ]);
    }

    /// <summary>The notes of a clip, as <see cref="SetNote"/>s; what a note leaves out takes Live's default.</summary>
    private static List<SetNote> NotesOf(SetXml xml, XmlNode clip)
    {
        var notes = new List<SetNote>();

        if (xml.Find(clip, "Notes/KeyTracks") is not { } keyTracks)
            return notes;

        foreach (var key in keyTracks.Children.Where(c => c.Name == "KeyTrack"))
        {
            var pitch = (int)xml.NumberOf(key, "MidiKey");
            var events = xml.Find(key, "Notes")?.Children ?? [];

            foreach (var n in events.Where(c => c.Name == "MidiNoteEvent"))
            {
                notes.Add(
                    new(
                        pitch,
                        NoteNumber(xml, n, "Time", 0),
                        NoteNumber(xml, n, "Duration", 0),
                        NoteNumber(xml, n, "Velocity", 100),
                        NoteNumber(xml, n, "OffVelocity", 64),
                        xml.Attribute(n, "IsEnabled") == "false"
                    )
                );
            }
        }

        return [.. notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch)];
    }

    private static double NoteNumber(SetXml xml, XmlNode note, string name, double otherwise) =>
        xml.Attribute(note, name) is not { } text ? otherwise
        : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n
        : throw new InvalidDataException(
            $"Not a Live set AbleKit edits: a note's {name} is not a number."
        );

    private static IEnumerable<SetNote> Canonical(IEnumerable<SetNote> notes) =>
        notes
            .OrderBy(n => n.Pitch)
            .ThenBy(n => n.Start)
            .ThenBy(n => n.Length)
            .ThenBy(n => n.Velocity)
            .ThenBy(n => n.OffVelocity)
            .ThenBy(n => n.IsMuted);

    /// <summary>Refuses a clip whose notes carry what <see cref="SetNote"/> does not hold.</summary>
    private static void RefuseExtras(SetXml xml, XmlNode holder)
    {
        List<string> used = [];

        if (xml.Find(holder, "PerNoteEventStore/EventLists") is { Children.Count: > 0 })
            used.Add("per-note expression");

        if (xml.Find(holder, "NoteProbabilityGroups") is { Children.Count: > 0 })
            used.Add("probability groups");

        var notes = Descendants(holder).Where(n => n.Name == "MidiNoteEvent").ToList();

        if (notes.Any(n => NoteNumber(xml, n, "Probability", 1) != 1))
            used.Add("note probability");

        if (notes.Any(n => NoteNumber(xml, n, "VelocityDeviation", 0) != 0))
            used.Add("velocity range");

        if (used.Count > 0)
            throw new InvalidOperationException(
                $"The clip's notes use {string.Join(" and ", used)}, which AbleKit does not keep: replacing the notes would lose it, so the clip is left as it is."
            );
    }
}
