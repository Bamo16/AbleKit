using System.Globalization;
using System.Net;
using System.Text;

namespace AbleKit.Sets;

/// <summary>
/// Changes a Live set by editing its text, not by writing a model out: each edit replaces only the
/// characters it targets, and every other character of the decompressed XML stays as Live wrote it.
/// Open a set with <see cref="Open"/> or <see cref="Parse"/>, make edits by the ids <see cref="LiveSet"/>
/// exposes, then take the result with <see cref="ToBytes"/> or <see cref="Save"/>.
/// </summary>
/// <remarks>
/// <para>
/// An edit that cannot be made throws before it changes anything: an unknown id
/// (<see cref="KeyNotFoundException"/>), a value Live could not hold (<see cref="ArgumentException"/>),
/// or an operation this editor leaves out (<see cref="InvalidOperationException"/>), such as moving
/// or deleting a group track or a track inside a group.
/// </para>
/// <para>
/// The edits cover a clip's warp, position, loop, gain, pitch, name, color and sample; a track's
/// delay, switch, name and color, and moving, deleting and duplicating it; locators; the opening tempo
/// and time signature and the lists of changes after them; and the volume, pan and sends of tracks with
/// their automation. While a clip leads the set's tempo (<see cref="LiveSet.TempoLeader"/>), the tempo
/// cannot be edited and neither can that clip be moved, rewarped or removed. Nothing else can be changed. A new value is checked against what Live writes, but that Live
/// opens the result is not proved: keep the backup <see cref="Save"/> makes.
/// </para>
/// <para>
/// <strong>Close the set in Live before saving.</strong> Live does not lock a set it has open and
/// overwrites it on its next save, undoing the edits.
/// </para>
/// </remarks>
public sealed partial class LiveSetEditor
{
    private string? _path;
    private readonly TimeProvider _time;

    private byte[] _onDisk;
    private string _saved;
    private SetXml _xml;
    private LiveSet? _read;

    private LiveSetEditor(string? path, byte[] file, TimeProvider? time)
    {
        _path = path;
        _onDisk = file;
        _time = time ?? TimeProvider.System;
        _saved = Decode(file);
        _xml = new SetXml(_saved);
        _read = LiveSetParser.ParseText(_saved);
    }

    /// <summary>The set's path when it was opened from one; null when it came from bytes.</summary>
    public string? Path => _path;

    /// <summary>Whether the text now differs from what was opened or last saved.</summary>
    public bool IsChanged => !string.Equals(_xml.Text, _saved, StringComparison.Ordinal);

    /// <summary>The set as the edited text now reads, to check an edit took.</summary>
    /// <exception cref="InvalidDataException">The edited text is no longer a set this library reads.</exception>
    public LiveSet Set => _read ??= LiveSetParser.ParseText(_xml.Text);

    /// <summary>The edited set's decompressed XML.</summary>
    public string ToXml() => _xml.Text;

    /// <summary>
    /// Opens the set at <paramref name="path"/> to edit, shared so a set open in Live opens too.
    /// </summary>
    /// <param name="path">The set's path.</param>
    /// <param name="time">The clock that stamps backups; the system clock when null.</param>
    /// <exception cref="FileNotFoundException">There is no file at <paramref name="path"/>.</exception>
    /// <exception cref="DirectoryNotFoundException">There is no folder at <paramref name="path"/>.</exception>
    /// <exception cref="IOException">The file is locked by another program. Trying again may help.</exception>
    /// <exception cref="UnauthorizedAccessException">Reading the file is not permitted.</exception>
    /// <exception cref="InvalidDataException">The file is not a set this library reads.</exception>
    public static LiveSetEditor Open(string path, TimeProvider? time = null) =>
        new(path, ReadShared(path), time);

    /// <summary>
    /// Starts a new set from the blank one built into the library: no tracks beyond the main track,
    /// eight empty scenes, 120 BPM, 4/4. It is the set Live 12 Lite's installer ships as its default
    /// (written by Live 12.1), with no track, plug-in, path or user setting in it. It has no file yet:
    /// take it with <see cref="ToBytes"/> or write it with <see cref="SaveAs"/>.
    /// </summary>
    /// <param name="time">The clock that stamps backups; the system clock when null.</param>
    public static LiveSetEditor Create(TimeProvider? time = null) =>
        new(null, SetFile.Compress(Template("BlankSet.xml") + "\n"), time);

    /// <summary>Opens a set already in memory to edit; it cannot be saved, only taken with <see cref="ToBytes"/>.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a set this library reads.</exception>
    public static LiveSetEditor Parse(ReadOnlySpan<byte> als) => new(null, als.ToArray(), null);

    /// <summary>
    /// The edited set as a gzip file. With no edit made it is the bytes the set was opened from, the
    /// compression as Live wrote it.
    /// </summary>
    public byte[] ToBytes() => IsChanged ? SetFile.Compress(_xml.Text) : _onDisk;

    /// <summary>
    /// Saves the edits to the set: copies it into its project's <c>Backup</c> folder first, named as
    /// <see cref="LiveSets.Relink"/> names its backups (<c>Song [label 2026-10-01 093000].als</c>),
    /// then writes beside the set and swaps it in, so a failure leaves the set as it was. The edited
    /// set must read back, and the file must be as it was when opened or last saved; nothing is written
    /// otherwise. Close the set in Live first.
    /// </summary>
    /// <param name="backupLabel">Who is saving, put in the backup's name.</param>
    /// <returns>False when nothing was changed, and so nothing written.</returns>
    /// <exception cref="InvalidOperationException">The editor was opened from bytes.</exception>
    /// <exception cref="ArgumentException"><paramref name="backupLabel"/> is empty or cannot be in a file name.</exception>
    /// <exception cref="InvalidDataException">The edited text no longer reads as a set. Nothing is written.</exception>
    /// <exception cref="IOException">
    /// The file changed since it was opened, or cannot be written. Nothing is written in the first case.
    /// </exception>
    public bool Save(string backupLabel)
    {
        if (_path is null)
            throw new InvalidOperationException(
                "A set opened from bytes has no file to save to; use ToBytes."
            );

        SetFile.CheckLabel(backupLabel);

        if (!IsChanged)
            return false;

        _ = Set;

        if (!ReadShared(_path).AsSpan().SequenceEqual(_onDisk))
            throw new IOException($"'{_path}' changed since it was opened; nothing was saved.");

        var bytes = SetFile.Compress(_xml.Text);

        SetFile.Backup(_path, backupLabel, _time);
        SetFile.Write(_path, bytes);

        _onDisk = bytes;
        _saved = _xml.Text;

        return true;
    }

    /// <summary>
    /// Writes the set, edits included, to a new path, so any set can serve as a template. The set it
    /// was opened from is not touched, and afterwards this editor is the new file's: <see cref="Path"/>
    /// is <paramref name="path"/> and <see cref="Save"/> writes there.
    /// A file already at <paramref name="path"/> is not replaced unless <paramref name="replace"/> is
    /// set, and then it is copied into its project's <c>Backup</c> folder first, as <see cref="Save"/> does.
    /// Saved into another folder, the samples' relative paths are written again from there.
    /// The set must read back, and the file is written beside the path and swapped in, so a failure
    /// leaves nothing half written. Works for a set opened from bytes or made by <see cref="Create"/>.
    /// </summary>
    /// <param name="path">Where to write; its folder must exist.</param>
    /// <param name="replace">Whether a file already at <paramref name="path"/> may be replaced.</param>
    /// <param name="backupLabel">Who is saving, put in the name of the backup of a replaced file.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty, or <paramref name="backupLabel"/> cannot be in a file name.</exception>
    /// <exception cref="IOException">
    /// A file is already at <paramref name="path"/> and <paramref name="replace"/> is not set (nothing is
    /// written), or the file cannot be written.
    /// </exception>
    /// <exception cref="DirectoryNotFoundException">The folder of <paramref name="path"/> does not exist.</exception>
    /// <exception cref="InvalidDataException">The edited text no longer reads as a set. Nothing is written.</exception>
    public void SaveAs(string path, bool replace = false, string backupLabel = "AbleKit")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        SetFile.CheckLabel(backupLabel);

        var target = System.IO.Path.GetFullPath(path);

        if (!Directory.Exists(System.IO.Path.GetDirectoryName(target)))
            throw new DirectoryNotFoundException($"The folder of '{target}' does not exist.");

        if (!replace && File.Exists(target))
            throw new IOException($"'{target}' already exists; nothing was saved.");

        _ = Set;

        var xml = MovedTo(target);
        var bytes = string.Equals(xml, _saved, StringComparison.Ordinal)
            ? _onDisk
            : SetFile.Compress(xml);
        var temporary = $"{target}.tmp";

        try
        {
            File.WriteAllBytes(temporary, bytes);

            if (replace && File.Exists(target))
                SetFile.Backup(target, backupLabel, _time);

            File.Move(temporary, target, overwrite: replace);
        }
        finally
        {
            File.Delete(temporary);
        }

        if (!ReferenceEquals(xml, _xml.Text))
        {
            _xml = new SetXml(xml);
            _read = null;
        }

        _path = target;
        _onDisk = bytes;
        _saved = _xml.Text;
    }

    /// <summary>
    /// The text for the set written at <paramref name="target"/>: when that is another folder, each
    /// sample path Live reads from the set's folder is written again from the new one, as Live's own
    /// Save As does. The same text when nothing needs it.
    /// </summary>
    private string MovedTo(string target)
    {
        if (_path is null)
            return _xml.Text;

        var from = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(_path))!;

        if (from == System.IO.Path.GetDirectoryName(target))
            return _xml.Text;

        List<Splice> splices = [];

        foreach (var sample in Descendants(_xml.Root).Where(n => n.Name is "SampleRef"))
        {
            if (
                _xml.Find(sample, "FileRef") is not { } file
                || _xml.Find(file, "RelativePathType") is not { } type
                || _xml.Attribute(type, "Value") is not ("1" or "3")
                || _xml.Find(file, "RelativePath") is null
                || _xml.Find(file, "Path") is null
            )
                continue;

            // The relative path finds the sample when the project has been moved; else the full path.
            var beside = System.IO.Path.GetFullPath(
                System.IO.Path.Combine(
                    from,
                    WebUtility.HtmlDecode(_xml.ValueOf(file, "RelativePath"))
                )
            );
            var full = WebUtility.HtmlDecode(_xml.ValueOf(file, "Path"));
            var found = File.Exists(beside) ? beside : full;

            if (!System.IO.Path.IsPathFullyQualified(found))
                continue;

            var (relative, kind) = RelativePath(target, new FileInfo(found));

            splices.AddRange(
                new[]
                {
                    _xml.SetValue(file, "RelativePath", SetXml.Escape(relative)),
                    _xml.SetValue(
                        file,
                        "RelativePathType",
                        kind.ToString(CultureInfo.InvariantCulture)
                    ),
                }.OfType<Splice>()
            );
        }

        return splices.Count is 0 ? _xml.Text : SetXml.Apply(_xml.Text, splices);
    }

    /// <summary>
    /// Sets the opening tempo, in beats per minute from 20 to 999, writing both the main track's
    /// manual value and the automation's opening event so the two agree. Tempo changes after the
    /// opening stay as they are.
    /// </summary>
    /// <remarks>
    /// An arrangement clip with Warp off plays seconds, so its end in beats follows the tempo, as in
    /// Live: the edit moves it. One that would reach into the next clip is cut off at that clip's start,
    /// with its loop end moved to match and no fade out, and setting the tempo back does not bring the
    /// cut part back. In a set with curved tempo ramps (<see cref="LiveSet.HasCurvedTempo"/>) no end is
    /// moved: open and save it in Live. Over a straight ramp the end can differ from Live's by a few
    /// thousandths of a beat.
    /// </remarks>
    /// <returns>
    /// The clips cut off at the next clip's start, each with its old and new end; empty when no audio was
    /// cut. A clip that only ends earlier or later is not listed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bpm"/> is outside Live's range.</exception>
    /// <exception cref="InvalidOperationException">A clip leads the set's tempo (<see cref="LiveSet.TempoLeader"/>).</exception>
    public IReadOnlyList<ClipTrim> SetTempo(double bpm)
    {
        if (!(bpm is >= 20 and <= 999))
            throw new ArgumentOutOfRangeException(nameof(bpm), bpm, "must be from 20 to 999");

        RefuseWhileLed("tempo edits");

        var main = _xml.Need(LiveSetNode(), "MainTrack");
        var tempo = _xml.Need(main, "DeviceChain/Mixer/Tempo");

        return CommitTempo(OpeningValue(main, tempo, SetXml.Number(bpm)), bpm, Set.TempoChanges);
    }

    /// <summary>
    /// Sets the time signature the set opens in, writing both the main track's manual value and the
    /// automation's opening event so the two agree. Changes after the opening stay as they are.
    /// </summary>
    /// <param name="numerator">Beats per bar, from 1 to 99.</param>
    /// <param name="denominator">The note value of a beat: 1, 2, 4, 8 or 16.</param>
    /// <exception cref="ArgumentOutOfRangeException">The numerator or denominator is outside Live's range.</exception>
    public void SetTimeSignature(int numerator, int denominator)
    {
        if (numerator is < 1 or > 99)
            throw new ArgumentOutOfRangeException(
                nameof(numerator),
                numerator,
                "must be from 1 to 99"
            );

        if (denominator is not (1 or 2 or 4 or 8 or 16))
            throw new ArgumentOutOfRangeException(
                nameof(denominator),
                denominator,
                "must be 1, 2, 4, 8 or 16"
            );

        // Live codes it as the numerator less one, plus 99 per halving of the denominator.
        var coded = numerator - 1 + 99 * int.Log2(denominator);
        var main = _xml.Need(LiveSetNode(), "MainTrack");
        var signature = _xml.Need(main, "DeviceChain/Mixer/TimeSignature");

        Commit(OpeningValue(main, signature, coded.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Turns the arrangement loop on over <paramref name="start"/> to <paramref name="start"/> plus
    /// <paramref name="length"/> beats and puts the play position (Live's start marker) at
    /// <paramref name="playFrom"/>, so that pressing play loops that stretch.
    /// </summary>
    /// <param name="start">The loop's first beat, 0 or more.</param>
    /// <param name="length">The loop's length in beats, more than 0.</param>
    /// <param name="playFrom">Where play starts, in beats; the loop's start when omitted.</param>
    /// <exception cref="ArgumentException">A value is not finite, <paramref name="start"/> or <paramref name="playFrom"/> is negative, or <paramref name="length"/> is not positive.</exception>
    public void SetArrangementLoop(double start, double length, double? playFrom = null)
    {
        var from = playFrom ?? start;

        Finite(start, nameof(start));
        Finite(length, nameof(length));
        Finite(from, nameof(playFrom));

        if (start < 0 || from < 0 || length <= 0)
            throw new ArgumentException("the loop starts at 0 or later and has a positive length");

        var transport = _xml.Need(LiveSetNode(), "Transport");

        Commit([
            _xml.SetValue(transport, "LoopOn", "true"),
            _xml.SetValue(transport, "LoopStart", SetXml.Number(start)),
            _xml.SetValue(transport, "LoopLength", SetXml.Number(length)),
            _xml.SetValue(transport, "CurrentTime", SetXml.Number(from)),
        ]);
    }

    /// <summary>
    /// The changes that put <paramref name="raw"/> in a main track control's manual value and in its
    /// opening automation event, the last at or before beat 0.
    /// </summary>
    private List<Splice?> OpeningValue(XmlNode main, XmlNode control, string raw)
    {
        List<Splice?> splices = [_xml.SetValue(control, "Manual", raw)];

        var target = _xml.Attribute(_xml.Need(control, "AutomationTarget"), "Id");
        var opening = (_xml.Find(main, "AutomationEnvelopes/Envelopes")?.Children ?? [])
            .Where(e =>
                e.Name == "AutomationEnvelope"
                && _xml.Find(e, "EnvelopeTarget/PointeeId") is { } p
                && _xml.Attribute(p, "Value") == target
            )
            .SelectMany(e => _xml.Find(e, "Automation/Events")?.Children ?? [])
            .Select(e => (Node: e, Time: Real(_xml.Attribute(e, "Time"))))
            .OrderBy(e => e.Time)
            .LastOrDefault(e => e.Time <= 0);

        if (opening.Node is { } node && _xml.AttributeSpan(node, "Value") is var (start, end))
            splices.Add(
                _xml.Text.AsSpan(start, end - start).SequenceEqual(raw)
                    ? null
                    : new Splice(start, end, raw)
            );

        return splices;
    }

    /// <summary>Adds a locator at the end of the set's locators, with an id one above the highest in use.</summary>
    /// <param name="beat">Where it sits, in beats from the start of the arrangement.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The new locator's id.</returns>
    /// <exception cref="ArgumentException"><paramref name="beat"/> is not a finite number, or <paramref name="name"/> holds control characters.</exception>
    public int AddLocator(double beat, string name)
    {
        Finite(beat, nameof(beat));

        var container = _xml.Need(LiveSetNode(), "Locators/Locators");
        var id =
            container
                .Children.Select(l =>
                    int.Parse(_xml.Attribute(l, "Id") ?? "-1", CultureInfo.InvariantCulture)
                )
                .DefaultIfEmpty(-1)
                .Max() + 1;
        var eol = _xml.Eol;
        var outer = _xml.IndentOf(container);
        var indent =
            container.Children.Count > 0 ? _xml.IndentOf(container.Children[0]) : outer + "\t";

        var block = new StringBuilder()
            .Append(indent)
            .Append($"<Locator Id=\"{id}\">")
            .Append(eol)
            .Append(indent)
            .Append($"\t<LomId Value=\"0\" />")
            .Append(eol)
            .Append(indent)
            .Append($"\t<Time Value=\"{SetXml.Number(beat)}\" />")
            .Append(eol)
            .Append(indent)
            .Append($"\t<Name Value=\"{SetXml.Escape(name)}\" />")
            .Append(eol)
            .Append(indent)
            .Append("\t<Annotation Value=\"\" />")
            .Append(eol)
            .Append(indent)
            .Append("\t<IsSongStart Value=\"false\" />")
            .Append(eol)
            .Append(indent)
            .Append("</Locator>")
            .Append(eol)
            .ToString();

        Splice splice;

        if (container.IsEmpty)
            splice = new(
                container.Start,
                container.End,
                $"<Locators>{eol}{block}{outer}</Locators>"
            );
        else if (container.Children.Count > 0)
        {
            var at = _xml.Lines(container.Children[^1]).End;
            splice = new(at, at, block);
        }
        else
            splice = new(container.StartTagEnd, container.EndTagStart, $"{eol}{block}{outer}");

        Commit([splice]);

        return id;
    }

    /// <summary>Moves or renames a locator; a property left null stays.</summary>
    /// <exception cref="KeyNotFoundException">There is no locator with this id.</exception>
    public void EditLocator(int locatorId, double? beat = null, string? name = null)
    {
        var locator = Locator(locatorId);

        if (beat is { } b)
            Finite(b, nameof(beat));

        Commit([
            beat is { } moved ? _xml.SetValue(locator, "Time", SetXml.Number(moved)) : null,
            name is not null ? _xml.SetValue(locator, "Name", SetXml.Escape(name)) : null,
        ]);
    }

    /// <summary>Removes a locator.</summary>
    /// <exception cref="KeyNotFoundException">There is no locator with this id.</exception>
    public void RemoveLocator(int locatorId)
    {
        var (start, end) = _xml.Lines(Locator(locatorId));

        Commit([new(start, end, "")]);
    }

    private XmlNode Locator(int id) =>
        _xml.Need(LiveSetNode(), "Locators/Locators")
            .Children.FirstOrDefault(l =>
                _xml.Attribute(l, "Id") == id.ToString(CultureInfo.InvariantCulture)
            )
        ?? throw new KeyNotFoundException($"The set has no locator with id {id}.");

    private XmlNode LiveSetNode() =>
        _xml.Find(_xml.Root, "LiveSet")
        ?? throw new InvalidDataException("Not a Live set AbleKit edits: <LiveSet> is missing.");

    private void Commit(IEnumerable<Splice?> splices)
    {
        var changes = splices.OfType<Splice>().ToList();

        if (changes.Count is 0)
            return;

        _xml = new SetXml(SetXml.Apply(_xml.Text, changes));
        _read = null;
    }

    private static void Finite(double value, string name)
    {
        if (!double.IsFinite(value))
            throw new ArgumentException("must be a finite number", name);
    }

    private static double Real(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            ? n
            : throw new InvalidDataException("Not a Live set AbleKit edits: a number is not one.");

    private static byte[] ReadShared(string path)
    {
        using var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );
        using var memory = new MemoryStream();

        file.CopyTo(memory);

        return memory.ToArray();
    }

    /// <summary>The text of a set's gzip bytes, checked to write back as the same bytes so nothing is lost on the way.</summary>
    private static string Decode(byte[] file)
    {
        try
        {
            using var gzip = SetFile.Decompress(new MemoryStream(file));
            using var raw = new MemoryStream();

            gzip.CopyTo(raw);

            var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
            var text = strict.GetString(raw.GetBuffer(), 0, (int)raw.Length);

            return strict.GetBytes(text).AsSpan().SequenceEqual(raw.ToArray())
                ? text
                : throw new InvalidDataException("the text does not survive being read as UTF-8");
        }
        catch (Exception ex)
            when (ex is InvalidDataException or EndOfStreamException or DecoderFallbackException)
        {
            throw new InvalidDataException($"Not a Live set AbleKit edits: {ex.Message}.", ex);
        }
    }
}
