using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace AbleKit.Sets;

public sealed partial class LiveSetEditor
{
    [GeneratedRegex("""^<([\w.]+)((?: [^>]*?)?)(/?)>""")]
    private static partial Regex RootTag { get; }

    [GeneratedRegex("\\sId=\"\\d+\"")]
    private static partial Regex IdOnTag { get; }

    /// <summary>
    /// Puts the device held by a Live device preset (<c>.adv</c>, a gzipped XML file) at the end of a
    /// track's device chain. The device goes in whole, with the settings the preset holds: none are
    /// modeled. Every automation and modulation target in it gets a fresh pointee id from
    /// <c>NextPointeeId</c>, which moves past them, and the device takes the next place in the chain.
    /// </summary>
    /// <remarks>
    /// AbleKit ships no presets: <see cref="LivePresets"/> finds the ones Live installed. That a preset is
    /// on disk does not mean the user's edition of Live includes the device. A rack (<c>.adg</c>) is not
    /// added. A second instrument on a track, or an instrument on an audio track, is not refused:
    /// Live's own editing may not allow this; not checked.
    /// </remarks>
    /// <param name="trackId">The track's id, <see cref="SetTrack.Id"/>.</param>
    /// <param name="presetPath">The path of a device preset.</param>
    /// <returns>The device's place in the track's chain, counted from 0.</returns>
    /// <exception cref="KeyNotFoundException">There is no track with this id.</exception>
    /// <exception cref="FileNotFoundException">There is no file at <paramref name="presetPath"/>.</exception>
    /// <exception cref="InvalidDataException">
    /// The file is not a Live device preset, or it is a rack (<c>.adg</c>, or a preset that holds a rack).
    /// </exception>
    /// <exception cref="InvalidOperationException">The track has no device chain to put the device in.</exception>
    public int AddDevice(int trackId, string presetPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(presetPath);

        var track = TrackNode(trackId);
        var device = ReadDevice(presetPath);
        var devices =
            _xml.Find(track, "DeviceChain/DeviceChain/Devices")
            ?? throw new InvalidOperationException(
                $"Track {trackId} has no device chain to put a device in."
            );

        var live = LiveSetNode();
        var next = int.Parse(_xml.ValueOf(live, "NextPointeeId"), CultureInfo.InvariantCulture);
        var place = devices.Children.Count;

        // Live numbers devices once and leaves gaps, so the count can be an id that is taken.
        var deviceId =
            devices
                .Children.Select(d =>
                    int.Parse(_xml.Attribute(d, "Id") ?? "-1", CultureInfo.InvariantCulture)
                )
                .DefaultIfEmpty(-1)
                .Max() + 1;
        var count = 0;

        // Each target gets an id of its own: a preset writes them all as 0.
        var numbered = IdAttribute.Replace(
            device,
            match =>
                IsPointee(match.Groups[1].Value)
                    ? $"{match.Groups[1].Value}{match.Groups[2].Value}Id=\"{next + count++}\""
                    : match.Value
        );

        // The device's id in the chain is on its root element.
        var tag = RootTag.Match(numbered);
        var attributes = IdOnTag.IsMatch(tag.Groups[2].Value)
            ? IdOnTag.Replace(tag.Groups[2].Value, $" Id=\"{deviceId}\"")
            : $"{tag.Groups[2].Value} Id=\"{deviceId}\"";

        numbered =
            $"<{tag.Groups[1].Value}{attributes}{tag.Groups[3].Value}>" + numbered[tag.Length..];

        var eol = _xml.Eol;
        var indent = _xml.IndentOf(devices) + "\t";
        var block = string.Concat(
            numbered.Split('\n').Select(l => (l.Length is 0 ? l : indent + l) + eol)
        );

        Splice put;

        if (devices.IsEmpty || place is 0)
            put = new(
                devices.Start,
                devices.End,
                $"<Devices>{eol}{block}{_xml.IndentOf(devices)}</Devices>"
            );
        else
        {
            var (_, end) = _xml.Lines(devices.Children[^1]);

            put = new(end, end, block);
        }

        Commit([
            put,
            _xml.SetValue(
                live,
                "NextPointeeId",
                (next + count).ToString(CultureInfo.InvariantCulture)
            ),
        ]);

        return place;
    }

    /// <summary>The device element of a preset, indented from nothing and with LF line ends.</summary>
    private static string ReadDevice(string path)
    {
        var name = System.IO.Path.GetFileName(path);

        if (!File.Exists(path))
            throw new FileNotFoundException($"There is no preset at '{path}'.", path);

        if (path.EndsWith(".adg", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                $"'{name}' is a rack (.adg). AbleKit adds one device from a device preset (.adv), not a rack."
            );

        string text;

        try
        {
            using var file = File.OpenRead(path);
            using var zip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new StreamReader(zip, Encoding.UTF8);

            text = reader.ReadToEnd();
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException(
                $"'{name}' is not a Live device preset: it is not a gzip file."
            );
        }

        SetXml xml;

        try
        {
            xml = new SetXml(text);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException)
        {
            throw new InvalidDataException(
                $"'{name}' is not a Live device preset: its XML cannot be read."
            );
        }

        if (xml.Root.Name is not "Ableton" || xml.Root.Children.Count is not 1)
            throw new InvalidDataException(
                $"'{name}' is not a Live device preset: it has no single device inside an <Ableton> element."
            );

        var node = xml.Root.Children[0];

        if (
            node.Name is "GroupDevicePreset"
            || node.Name.EndsWith("GroupDevice", StringComparison.Ordinal)
        )
            throw new InvalidDataException(
                $"'{name}' holds a rack ({node.Name}). AbleKit adds one device from a device preset, not a rack."
            );

        var (start, _) = xml.Lines(node);
        var baseIndent = xml.IndentOf(node);

        return string.Join(
            "\n",
            text[start..node.End]
                .Split('\n')
                .Select(l => l.TrimEnd('\r'))
                .Select(l =>
                    l.StartsWith(baseIndent, StringComparison.Ordinal) ? l[baseIndent.Length..] : l
                )
        );
    }
}
