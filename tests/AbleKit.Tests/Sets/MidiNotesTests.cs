using AbleKit.Sets;
using static AbleKit.Tests.Sets.SetText;

namespace AbleKit.Tests.Sets;

/// <summary>Reading and replacing a MIDI clip's notes.</summary>
public sealed class MidiNotesTests
{
    private const int Track = 13;
    private const int Clip = 0;

    /// <summary>The fixture's one note, as it is written.</summary>
    private const string FixtureNote =
        "<MidiNoteEvent Time=\"0\" Duration=\"1\" Velocity=\"100\" NoteId=\"1\" />";

    private const string Generator =
        "</KeyTracks>\n\t\t<NoteIdGenerator>\n\t\t\t<NextId Value=\"2\" />\n\t\t</NoteIdGenerator>";

    /// <summary>
    /// The fixture's MIDI clip with the elements Live always writes next to the key tracks, which the
    /// fixture leaves out, and <paramref name="notes"/> in place of its note.
    /// </summary>
    private static string Xml(string tail = "", string? notes = null) =>
        FixtureXml()
            .Replace(FixtureNote, notes ?? FixtureNote, StringComparison.Ordinal)
            .Replace("</KeyTracks>", Generator + tail, StringComparison.Ordinal);

    private static LiveSetEditor Open(string tail = "", string? notes = null) =>
        Edit(Xml(tail, notes));

    /// <summary>
    /// A per-note expression list as Live 12 writes one (taken from Live's own demo set), for the note with id 1.
    /// </summary>
    private const string Expression =
        "<PerNoteEventStore><EventLists><PerNoteEventList Id=\"108\" NoteId=\"1\" CC=\"-1\"><Events>"
        + "<PerNoteEvent TimeOffset=\"0.377140567765567758\" Value=\"0\" CurveControl1X=\"0\" CurveControl1Y=\"0.670231613971769224\" CurveControl2X=\"0.155089117821222977\" CurveControl2Y=\"0.484255293501603179\" />"
        + "<PerNoteEvent TimeOffset=\"0.779934908841158792\" Value=\"127\" />"
        + "</Events></PerNoteEventList></EventLists></PerNoteEventStore>";

    [Fact]
    public void Reads_a_note_with_Lives_defaults_for_what_it_leaves_out()
    {
        var note = Assert.Single(Open().ReadMidiNotes(Track, Clip));

        Assert.Equal(new(60, 0, 1, 100, 64, false), note);
    }

    [Fact]
    public void Reads_a_muted_note_from_IsEnabled_false()
    {
        var editor = Open(
            notes: "<MidiNoteEvent Time=\"2\" Duration=\"0.5\" Velocity=\"90\" OffVelocity=\"0\" IsEnabled=\"false\" NoteId=\"1\" />"
        );

        Assert.Equal(new SetNote(60, 2, 0.5, 90, 0, true), editor.ReadMidiNotes(Track, Clip)[0]);
    }

    [Fact]
    public void Giving_back_the_notes_that_were_read_changes_nothing()
    {
        var editor = Open();
        var before = editor.ToXml();

        editor.ReplaceMidiNotes(Track, Clip, editor.ReadMidiNotes(Track, Clip));

        Assert.Equal(before, editor.ToXml());
        Assert.Equal(Xml(), editor.ToXml());
    }

    [Fact]
    public void Replaced_notes_read_back_one_key_track_per_pitch_with_ids_above_every_old_one()
    {
        var editor = Open();
        SetNote[] notes =
        [
            new(64, 1, 0.5, 80),
            new(60, 0, 1, 100, 40, true),
            new(64, 0, 0.25, 127),
            new(0, 3.5, 2, 1, 0),
            new(127, -0.5, 0.125),
        ];

        editor.ReplaceMidiNotes(Track, Clip, notes);

        Assert.Equal(
            notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch),
            editor.ReadMidiNotes(Track, Clip)
        );

        var xml = editor.ToXml();
        var clip = xml[xml.IndexOf("<MidiClip", StringComparison.Ordinal)..];
        clip = clip[..clip.IndexOf("</MidiClip>", StringComparison.Ordinal)];

        Assert.Equal(4, clip.Split("<KeyTrack Id=").Length - 1);
        Assert.Contains("<KeyTrack Id=\"0\">", clip, StringComparison.Ordinal);
        Assert.Contains("<KeyTrack Id=\"3\">", clip, StringComparison.Ordinal);
        Assert.Contains(
            "<MidiNoteEvent Time=\"0\" Duration=\"1\" Velocity=\"100\" OffVelocity=\"40\" IsEnabled=\"false\" NoteId=\"",
            clip,
            StringComparison.Ordinal
        );
        Assert.Equal(1, clip.Split("IsEnabled").Length - 1);

        var ids = System
            .Text.RegularExpressions.Regex.Matches(clip, "NoteId=\"(\\d+)\"")
            .Select(m => int.Parse(m.Groups[1].Value))
            .ToList();

        Assert.Equal(5, ids.Count);
        Assert.Equal(5, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(id >= 2, "ids start at the generator's NextId"));
        Assert.Contains($"<NextId Value=\"{ids.Max() + 1}\" />", clip, StringComparison.Ordinal);

        // The rest of the set is as it was, and Live's own reader would find the same clip.
        Assert.Equal(
            Xml()[..Xml().IndexOf("<KeyTracks>", StringComparison.Ordinal)],
            xml[..xml.IndexOf("<KeyTracks>", StringComparison.Ordinal)]
        );
        Assert.Equal(Track, editor.Set.Tracks.Single(t => t.Id == Track).Id);
    }

    [Fact]
    public void An_empty_list_clears_the_notes_and_keeps_the_ids_going_up()
    {
        var editor = Open();

        editor.ReplaceMidiNotes(Track, Clip, []);

        Assert.Empty(editor.ReadMidiNotes(Track, Clip));
        Assert.Contains("<KeyTracks />", editor.ToXml(), StringComparison.Ordinal);

        editor.ReplaceMidiNotes(Track, Clip, [new(62, 0, 1)]);

        Assert.Contains("NoteId=\"2\"", editor.ToXml(), StringComparison.Ordinal);
    }

    [Fact]
    public void Notes_go_into_a_new_clip_from_the_template()
    {
        var editor = Fixture();
        var track = editor.AddTrack(
            TrackKind.Midi,
            editor.Set.Tracks.Count(t => t.Kind is not TrackKind.Return),
            "Keys"
        );
        var clip = editor.AddMidiClip(track, 0, 4, "Part").ClipIds[0];

        editor.ReplaceMidiNotes(track, clip, [new(60, 0, 1), new(64, 1, 1), new(67, 2, 2)]);

        Assert.Equal([60, 64, 67], editor.ReadMidiNotes(track, clip).Select(n => n.Pitch));
        Assert.Contains("<NextId Value=\"4\" />", editor.ToXml(), StringComparison.Ordinal);
    }

    [Fact]
    public void Notes_of_a_clip_that_uses_expression_probability_or_a_velocity_range_are_refused()
    {
        (string Name, string Tail, string? Notes)[] cases =
        [
            ("per-note expression", Expression, null),
            (
                "note probability",
                "",
                "<MidiNoteEvent Time=\"0\" Duration=\"1\" Velocity=\"100\" OffVelocity=\"64\" Probability=\"0.7083332539\" NoteId=\"1\" />"
            ),
            (
                "velocity range",
                "",
                "<MidiNoteEvent Time=\"0\" Duration=\"0.25\" Velocity=\"1\" VelocityDeviation=\"3\" OffVelocity=\"64\" NoteId=\"1\" />"
            ),
            (
                "probability groups",
                "<NoteProbabilityGroups><NoteProbabilityGroup Id=\"1\" /></NoteProbabilityGroups>",
                null
            ),
        ];

        foreach (var (name, tail, notes) in cases)
        {
            var editor = Edit(Xml(tail, notes));
            var before = editor.ToXml();

            var ex = Assert.Throws<InvalidOperationException>(() =>
                editor.ReplaceMidiNotes(Track, Clip, [new(62, 0, 1)])
            );

            Assert.Contains(name, ex.Message, StringComparison.Ordinal);
            Assert.Equal(before, editor.ToXml());
            Assert.False(editor.IsChanged);
        }
    }

    [Fact]
    public void A_clip_without_the_elements_that_hold_notes_is_refused()
    {
        var editor = Edit(FixtureXml());

        var ex = Assert.Throws<InvalidOperationException>(() =>
            editor.ReplaceMidiNotes(Track, Clip, [new(62, 0, 1)])
        );

        Assert.Contains("NoteIdGenerator", ex.Message, StringComparison.Ordinal);
        Assert.False(editor.IsChanged);
    }

    [Theory]
    [InlineData(-1, 0, 1, 100, 64)]
    [InlineData(128, 0, 1, 100, 64)]
    [InlineData(60, double.NaN, 1, 100, 64)]
    [InlineData(60, 0, 0, 100, 64)]
    [InlineData(60, 0, double.PositiveInfinity, 100, 64)]
    [InlineData(60, 0, 1, 0, 64)]
    [InlineData(60, 0, 1, 128, 64)]
    [InlineData(60, 0, 1, 100, -1)]
    [InlineData(60, 0, 1, 100, 128)]
    public void A_note_out_of_range_is_refused_and_nothing_changes(
        int pitch,
        double start,
        double length,
        double velocity,
        double off
    )
    {
        var editor = Open();

        Assert.Throws<ArgumentException>(() =>
            editor.ReplaceMidiNotes(Track, Clip, [new(pitch, start, length, velocity, off)])
        );
        Assert.False(editor.IsChanged);
    }

    [Fact]
    public void An_unknown_clip_is_refused()
    {
        Assert.Throws<KeyNotFoundException>(() => Open().ReadMidiNotes(Track, 99));
        Assert.Throws<KeyNotFoundException>(() => Open().ReplaceMidiNotes(99, Clip, []));
    }
}
