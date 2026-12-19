using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>
/// The fixture set with what it lacks for the tempo and mixer tests, written as Live writes it (copied
/// from the mixer of Live's own demo song): a pan and two sends on track 11, whose pointee ids start at 500,
/// and a clip that leads the tempo.
/// </summary>
internal static class MixerSet
{
    /// <summary>The fixture with track 11's pan and two sends, none of them automated.</summary>
    public static string WithMixer()
    {
        var xml = SetText.FixtureXml();
        var eol = xml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var track = xml.IndexOf("<AudioTrack Id=\"11\"", StringComparison.Ordinal);
        var at = xml.IndexOf("</Volume>", track, StringComparison.Ordinal) + "</Volume>".Length;
        var block = string.Concat(
            Pan(501).Concat(Sends(503, 2)).Select(line => eol + new string('\t', 6) + line)
        );

        return (xml[..at] + block + xml[at..]).Replace(
            "<NextPointeeId Value=\"500\" />",
            "<NextPointeeId Value=\"520\" />",
            StringComparison.Ordinal
        );
    }

    /// <summary>The fixture with the mixer and the first clip of track 11 leading the tempo.</summary>
    public static string WithLeader() => Leader(WithMixer());

    /// <summary>The set with clip 0 of track 11 leading the tempo, as Live writes it after the markers.</summary>
    public static string Leader(string xml)
    {
        var clip = xml.IndexOf("<AudioClip Id=\"0\" Time=\"8\">", StringComparison.Ordinal);
        const string Marker = "<MarkersGenerated Value=\"false\" />";
        var at = xml.IndexOf(Marker, clip, StringComparison.Ordinal);
        var eol = xml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var indent = xml[(xml.LastIndexOf('\n', at) + 1)..at];

        return xml.Insert(at + Marker.Length, $"{eol}{indent}<IsSongTempoLeader Value=\"true\" />");
    }

    public static LiveSetEditor Editor(string xml) => SetText.Edit(xml);

    private static IEnumerable<string> Pan(int target) =>
        [
            "<Pan>",
            "\t<LomId Value=\"0\" />",
            "\t<Manual Value=\"0\" />",
            "\t<MidiControllerRange>",
            "\t\t<Min Value=\"-1\" />",
            "\t\t<Max Value=\"1\" />",
            "\t</MidiControllerRange>",
            $"\t<AutomationTarget Id=\"{target}\">",
            "\t\t<LockEnvelope Value=\"0\" />",
            "\t</AutomationTarget>",
            $"\t<ModulationTarget Id=\"{target + 1}\">",
            "\t\t<LockEnvelope Value=\"0\" />",
            "\t</ModulationTarget>",
            "</Pan>",
        ];

    private static IEnumerable<string> Sends(int first, int count)
    {
        yield return "<Sends>";

        for (var i = 0; i < count; i++)
        {
            var target = first + 2 * i;

            foreach (
                var line in new[]
                {
                    $"\t<TrackSendHolder Id=\"{i}\">",
                    "\t\t<Send>",
                    "\t\t\t<LomId Value=\"0\" />",
                    "\t\t\t<Manual Value=\"0.0003162277571\" />",
                    "\t\t\t<MidiControllerRange>",
                    "\t\t\t\t<Min Value=\"0.0003162277571\" />",
                    "\t\t\t\t<Max Value=\"1\" />",
                    "\t\t\t</MidiControllerRange>",
                    $"\t\t\t<AutomationTarget Id=\"{target}\">",
                    "\t\t\t\t<LockEnvelope Value=\"0\" />",
                    "\t\t\t</AutomationTarget>",
                    $"\t\t\t<ModulationTarget Id=\"{target + 1}\">",
                    "\t\t\t\t<LockEnvelope Value=\"0\" />",
                    "\t\t\t</ModulationTarget>",
                    "\t\t</Send>",
                    "\t\t<EnabledByUser Value=\"true\" />",
                    "\t</TrackSendHolder>",
                }
            )
                yield return line;
        }

        yield return "</Sends>";
    }
}
