using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using AbleKit.Analysis;

namespace AbleKit.Sets;

/// <summary>
/// Reads a set's XML into the model. The XML is streamed into a tree that leaves out what the model
/// never looks at and Live writes most of (each sample's transients and source context, devices, MIDI
/// notes, scenes), so a set of tens of thousands of elements costs a few thousand.
/// </summary>
internal static class LiveSetParser
{
    /// <summary>Elements read past without being built: big, and nothing in the model.</summary>
    private static readonly HashSet<string> Skipped =
    [
        "Onsets",
        "SourceContext",
        "Devices",
        "Notes",
        "Scenes",
        "GroovePool",
        "PreHearTrack",
        "AutomationLanes",
    ];

    private static readonly XmlReaderSettings Settings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        IgnoreWhitespace = true,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
    };

    /// <summary>Reads the gzip stream <paramref name="set"/>.</summary>
    /// <exception cref="InvalidDataException">It is not a set this library recognizes.</exception>
    public static LiveSet Parse(Stream set) =>
        Load(() =>
        {
            using var gzip = SetFile.Decompress(set);

            return Tree(XmlReader.Create(gzip, Settings));
        });

    /// <summary>Reads a set's XML as text.</summary>
    /// <exception cref="InvalidDataException">It is not a set this library recognizes.</exception>
    public static LiveSet ParseText(string xml) =>
        Load(() => Tree(XmlReader.Create(new StringReader(xml), Settings)));

    private static XElement Tree(XmlReader reader)
    {
        using (reader)
        {
            reader.MoveToContent();

            return Build(reader);
        }
    }

    private static LiveSet Load(Func<XElement> tree)
    {
        XElement root;

        try
        {
            root = tree();
        }
        catch (Exception ex)
            when (ex is XmlException or EndOfStreamException or InvalidDataException)
        {
            throw Unreadable(ex.Message, ex);
        }

        return Read(root);
    }

    private static LiveSet Read(XElement root)
    {
        if (root.Name.LocalName != "Ableton" || root.Element("LiveSet") is not { } live)
            throw Unreadable("it has no <Ableton><LiveSet>");

        var main = Need(live, "MainTrack");
        var mixer = Need(main, "DeviceChain/Mixer");
        var tempo = Need(mixer, "Tempo");
        var signature = Need(mixer, "TimeSignature");

        // The opening value is the last event at or before the start, which Live stamps far before it,
        // and the changes are the events after it. The manual value is only where the control was left
        // and can disagree with the opening one, so it serves only when nothing is automated.
        var tempoEvents = Events(main, tempo);
        var tempoAt = tempoEvents.FindLastIndex(e => e.Beat <= 0);
        var signatureEvents = Events(main, signature);
        var signatureAt = signatureEvents.FindLastIndex(e => e.Beat <= 0);

        return new()
        {
            Creator = Attribute(root, "Creator"),
            MinorVersion = Attribute(root, "MinorVersion"),
            Tempo = tempoAt >= 0 ? tempoEvents[tempoAt].Value : Number(tempo, "Manual"),
            TimeSignature = Decode(
                0,
                signatureAt >= 0 ? signatureEvents[signatureAt].Value : Number(signature, "Manual")
            ),
            HasCurvedTempo = tempoEvents.Any(e => e.Curve is not null),
            TempoChanges =
            [
                .. tempoEvents.Skip(tempoAt + 1).Select(e => new TempoChange(e.Beat, e.Value)),
            ],
            TimeSignatureChanges =
            [
                .. signatureEvents.Skip(signatureAt + 1).Select(e => Decode(e.Beat, e.Value)),
            ],
            Locators =
            [
                .. live.Element("Locators")
                    ?.Element("Locators")
                    ?.Elements("Locator")
                    .Select(locator => new SetLocator(
                        Whole(locator, "Id"),
                        Number(locator, "Time"),
                        Text(locator, "Name")
                    ))
                    ?? [],
            ],
            Tracks = [.. Need(live, "Tracks").Elements().Select(ReadTrack)],
        };
    }

    private static SetTrack ReadTrack(XElement track)
    {
        var (audio, midi) = Clips(track);
        var mixer = Need(track, "DeviceChain/Mixer");

        return new()
        {
            Id = Whole(track, "Id"),
            Kind = track.Name.LocalName switch
            {
                "AudioTrack" => TrackKind.Audio,
                "MidiTrack" => TrackKind.Midi,
                "GroupTrack" => TrackKind.Group,
                "ReturnTrack" => TrackKind.Return,
                var other => throw Unreadable($"<Tracks> holds a <{other}>"),
            },
            Name = Text(Need(track, "Name"), "EffectiveName"),
            Color = Integer(track, "Color"),
            GroupId = Integer(track, "TrackGroupId") is var group and >= 0 ? group : null,
            IsOn = Boolean(Need(track, "DeviceChain/Mixer/On"), "Manual"),
            Delay = new(
                Number(track, "TrackDelay/Value"),
                Boolean(track, "TrackDelay/IsValueSampleBased")
                    ? DelayUnit.Samples
                    : DelayUnit.Milliseconds
            ),
            Volume = mixer.Element("Volume") is { } volume ? Control(track, volume) : new(1),
            Pan = Control(track, mixer.Element("Pan")),
            Sends =
            [
                .. mixer
                    .Element("Sends")
                    ?.Elements("TrackSendHolder")
                    .Select(holder => Control(track, Need(holder, "Send")))
                    ?? [],
            ],
            AudioClips = audio,
            MidiClips = midi,
        };
    }

    /// <summary>A track's clips: those on the arrangement, then those in session slots.</summary>
    private static (List<SetAudioClip> Audio, List<SetMidiClip> Midi) Clips(XElement track)
    {
        List<SetAudioClip> audio = [];
        List<SetMidiClip> midi = [];

        if (track.Element("DeviceChain")?.Element("MainSequencer") is not { } sequencer)
            return (audio, midi);

        foreach (
            var clip in sequencer.Descendants("ArrangerAutomation").Elements("Events").Elements()
        )
            Add(clip, ClipLocation.Arrangement, null);

        foreach (var slot in sequencer.Element("ClipSlotList")?.Elements("ClipSlot") ?? [])
        {
            foreach (var clip in slot.Element("ClipSlot")?.Element("Value")?.Elements() ?? [])
                Add(clip, ClipLocation.Session, Whole(slot, "Id"));
        }

        return (audio, midi);

        void Add(XElement clip, ClipLocation location, int? slot)
        {
            switch (clip.Name.LocalName)
            {
                case "AudioClip":
                    audio.Add(ReadAudioClip(clip, location, slot));

                    break;
                case "MidiClip":
                    // A clip without a <Loop> (an older Live, or another tool) plays from where it
                    // starts for as long as it is, with Loop off.
                    var loop = clip.Element("Loop");
                    var start = Number(clip, "CurrentStart");
                    var end = Number(clip, "CurrentEnd");

                    midi.Add(
                        new()
                        {
                            Id = Whole(clip, "Id"),
                            Location = location,
                            SlotIndex = slot,
                            Name = Text(clip, "Name"),
                            Color = Integer(clip, "Color"),
                            Start = start,
                            End = end,
                            LoopStart = loop is null ? 0 : Number(loop, "LoopStart"),
                            LoopEnd = loop is null ? end - start : Number(loop, "LoopEnd"),
                            StartOffset = loop is null ? 0 : Number(loop, "StartRelative"),
                            IsLooped = loop is not null && Boolean(loop, "LoopOn"),
                            IsDisabled = Boolean(clip, "Disabled"),
                        }
                    );

                    break;
            }
        }
    }

    private static SetAudioClip ReadAudioClip(XElement clip, ClipLocation location, int? slot)
    {
        var loop = Need(clip, "Loop");

        // A clip without <Fades> (an older Live, or another tool) has no fades and no crossfade.
        var fades = clip.Element("Fades");

        return new()
        {
            Id = Whole(clip, "Id"),
            Location = location,
            SlotIndex = slot,
            Name = Text(clip, "Name"),
            Color = Integer(clip, "Color"),
            Start = Number(clip, "CurrentStart"),
            End = Number(clip, "CurrentEnd"),
            LoopStart = Number(loop, "LoopStart"),
            LoopEnd = Number(loop, "LoopEnd"),
            StartOffset = Number(loop, "StartRelative"),
            OutMarker = Number(loop, "OutMarker"),
            HiddenLoopStart = Number(loop, "HiddenLoopStart"),
            HiddenLoopEnd = Number(loop, "HiddenLoopEnd"),
            FadeInLength = fades is null ? 0 : OptionalReal(fades, "FadeInLength", 0),
            FadeOutLength = fades is null ? 0 : OptionalReal(fades, "FadeOutLength", 0),
            CrossfadeIn = fades is not null && Optional(fades, "CrossfadeInState", 0) is not 0,
            IsLooped = Boolean(loop, "LoopOn"),
            IsDisabled = Boolean(clip, "Disabled"),
            IsTempoLeader = Optional(clip, "IsSongTempoLeader", false),
            Warp = ReadWarp(clip),
            Gain = Number(clip, "SampleVolume"),
            PitchCoarse = Integer(clip, "PitchCoarse"),
            PitchFine = Number(clip, "PitchFine"),
            SamplePath = Text(clip, "SampleRef/FileRef/Path"),
        };
    }

    /// <summary>
    /// The clip's warp as <see cref="Warp"/> holds it: the switch, the mode and its settings, the
    /// markers (the hidden last one too, as the analysis file reader keeps it) and the time signature.
    /// The mode's settings fall back to Live's defaults when the set does not state them.
    /// </summary>
    private static Warp ReadWarp(XElement clip)
    {
        var defaults = new Warp();
        var mode = Integer(clip, "WarpMode");

        if (!Enum.IsDefined((WarpMode)mode))
            throw Unreadable($"{Describe(clip)} has WarpMode {mode}");

        return new()
        {
            IsWarped = Boolean(clip, "IsWarped"),
            Mode = (WarpMode)mode,
            Markers =
            [
                .. Need(clip, "WarpMarkers")
                    .Elements("WarpMarker")
                    .Select(marker => new WarpMarker(
                        Real(marker, "SecTime"),
                        Real(marker, "BeatTime"),
                        marker.Attribute("Id") is not null ? Whole(marker, "Id") : null
                    )),
            ],
            MarkersGenerated = Optional(clip, "MarkersGenerated", defaults.MarkersGenerated),
            TimeSignature = clip.Element("TimeSignature")
                ?.Element("TimeSignatures")
                ?.Element("RemoteableTimeSignature")
                is { } remote
                ? new(
                    Integer(remote, "Numerator"),
                    Integer(remote, "Denominator"),
                    Number(remote, "Time")
                )
                : defaults.TimeSignature,
            TransientResolution = Optional(
                clip,
                "TransientResolution",
                defaults.TransientResolution
            ),
            TransientLoopMode = Optional(clip, "TransientLoopMode", defaults.TransientLoopMode),
            TransientEnvelope = Optional(clip, "TransientEnvelope", defaults.TransientEnvelope),
            GranularityTones = Optional(clip, "GranularityTones", defaults.GranularityTones),
            GranularityTexture = Optional(clip, "GranularityTexture", defaults.GranularityTexture),
            FluctuationTexture = Optional(clip, "FluctuationTexture", defaults.FluctuationTexture),
            ComplexProFormants = Optional(clip, "ComplexProFormants", defaults.ComplexProFormants),
            ComplexProEnvelope = Optional(clip, "ComplexProEnvelope", defaults.ComplexProEnvelope),
        };
    }

    /// <summary>
    /// The events of the main track's envelope that automates <paramref name="parameter"/>, in time
    /// order; none when it is not automated.
    /// </summary>
    private static List<AutomationPoint> Events(XElement main, XElement parameter)
    {
        var target = Attribute(Need(parameter, "AutomationTarget"), "Id");

        return
        [
            .. (
                main.Element("AutomationEnvelopes")
                    ?.Element("Envelopes")
                    ?.Elements("AutomationEnvelope")
                ?? []
            )
                .Where(envelope =>
                    envelope
                        .Element("EnvelopeTarget")
                        ?.Element("PointeeId")
                        ?.Attribute("Value")
                        ?.Value == target
                )
                .SelectMany(envelope =>
                    envelope.Element("Automation")?.Element("Events")?.Elements() ?? []
                )
                .Select(e => new AutomationPoint(Real(e, "Time"), Real(e, "Value"), Curve(e)))
                .OrderBy(e => e.Beat),
        ];
    }

    /// <summary>The bend an event carries, or null when it has none.</summary>
    private static AutomationCurve? Curve(XElement e) =>
        e.Attribute("CurveControl1X") is null
            ? null
            : new(
                Real(e, "CurveControl1X"),
                Real(e, "CurveControl1Y"),
                Real(e, "CurveControl2X"),
                Real(e, "CurveControl2Y")
            );

    /// <summary>A mixer control's value at the start and the points after it.</summary>
    private static MixerControl Control(XElement track, XElement? parameter)
    {
        if (parameter is null)
            return new(0);

        var events = Events(track, parameter);
        var at = events.FindLastIndex(e => e.Beat <= 0);

        return new(
            at >= 0 ? events[at].Value : Number(parameter, "Manual"),
            [.. events.Skip(at + 1)]
        );
    }

    /// <summary>Live codes a time signature as the numerator less one, plus 99 per halving of the denominator.</summary>
    private static TimeSignature Decode(double beat, double encoded) =>
        encoded is >= 0 and <= 494 && encoded == Math.Floor(encoded)
            ? new((int)encoded % 99 + 1, 1 << ((int)encoded / 99), beat)
            : throw Unreadable($"a time signature is coded {encoded.ToString(Invariant)}");

    /// <summary>Builds a tree of the element the reader is on, without the elements in <see cref="Skipped"/>.</summary>
    private static XElement Build(XmlReader xml)
    {
        var element = new XElement(xml.LocalName);

        while (xml.MoveToNextAttribute())
            element.SetAttributeValue(xml.LocalName, xml.Value);

        xml.MoveToElement();

        if (xml.IsEmptyElement)
        {
            xml.Read();

            return element;
        }

        xml.Read();

        while (xml.NodeType is not XmlNodeType.EndElement)
        {
            if (xml.NodeType is not XmlNodeType.Element)
                xml.Read();
            else if (Skipped.Contains(xml.LocalName))
                xml.Skip();
            else
                element.Add(Build(xml));
        }

        xml.Read();

        return element;
    }

    private static CultureInfo Invariant => CultureInfo.InvariantCulture;

    /// <summary>The element at <paramref name="path"/> (names joined by <c>/</c>) under <paramref name="parent"/>.</summary>
    private static XElement Need(XElement parent, string path)
    {
        var element = parent;

        foreach (var name in path.Split('/'))
        {
            element =
                element.Element(name)
                ?? throw Unreadable($"<{path}> is missing in {Describe(parent)}");
        }

        return element;
    }

    private static string Describe(XElement element) =>
        element.Attribute("Id") is { } id
            ? $"<{element.Name.LocalName} Id=\"{id.Value}\">"
            : $"<{element.Name.LocalName}>";

    private static string Attribute(XElement element, string name) =>
        element.Attribute(name)?.Value
        ?? throw Unreadable($"{Describe(element)} has no {name} attribute");

    private static double Real(XElement element, string name) =>
        double.TryParse(Attribute(element, name), NumberStyles.Float, Invariant, out var number)
            ? number
            : throw Unreadable($"{Describe(element)} has a {name} that is not a number");

    private static int Whole(XElement element, string name) =>
        int.TryParse(Attribute(element, name), NumberStyles.Integer, Invariant, out var number)
            ? number
            : throw Unreadable($"{Describe(element)} has a {name} that is not a whole number");

    /// <summary>The Value attribute of the child at <paramref name="path"/>.</summary>
    private static string Text(XElement parent, string path) =>
        Attribute(Need(parent, path), "Value");

    private static double Number(XElement parent, string path) => Real(Need(parent, path), "Value");

    private static int Integer(XElement parent, string path) => Whole(Need(parent, path), "Value");

    private static bool Boolean(XElement parent, string path) =>
        Text(parent, path) switch
        {
            "true" => true,
            "false" => false,
            _ => throw Unreadable($"<{path}> in {Describe(parent)} is not true or false"),
        };

    private static double OptionalReal(XElement parent, string path, double fallback) =>
        parent.Element(path) is null ? fallback : Number(parent, path);

    private static bool Optional(XElement parent, string path, bool fallback) =>
        parent.Element(path) is null ? fallback : Boolean(parent, path);

    private static int Optional(XElement parent, string path, int fallback) =>
        parent.Element(path) is null ? fallback : Integer(parent, path);

    private static float Optional(XElement parent, string path, float fallback) =>
        parent.Element(path) is null ? fallback : (float)Number(parent, path);

    private static InvalidDataException Unreadable(string reason, Exception? inner = null) =>
        new($"Not a Live set AbleKit reads: {reason}.", inner);
}
