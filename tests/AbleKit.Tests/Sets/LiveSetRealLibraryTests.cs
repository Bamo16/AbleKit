using System.IO.Compression;
using System.Text.RegularExpressions;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>Reading the sets of a real library (see <see cref="RealLibrary"/>), which are only opened to read.</summary>
public sealed partial class LiveSetRealLibraryTests
{
    [GeneratedRegex("""^\s*<(?:Audio|Midi|Group|Return)Track Id=""", RegexOptions.Multiline)]
    private static partial Regex TrackStart { get; }

    [GeneratedRegex("""<AudioClip Id=""")]
    private static partial Regex AudioClipStart { get; }

    /// <summary>The markers of a clip's warp, not the ones Live saves beside them for stretched modes.</summary>
    [GeneratedRegex("""<WarpMarkers>.*?</WarpMarkers>""", RegexOptions.Singleline)]
    private static partial Regex WarpMarkersBlock { get; }

    [GeneratedRegex("""<WarpMarker Id=""")]
    private static partial Regex WarpMarkerStart { get; }

    [GeneratedRegex("""<Locator Id=""")]
    private static partial Regex LocatorStart { get; }

    [Fact]
    public void Every_set_reads_with_the_counts_the_raw_xml_has()
    {
        var sets = SetsIn(RealLibrary.ProjectsFolder());
        Assert.SkipWhen(sets.Count is 0, "The projects folder holds no set.");

        List<string> wrong = [];

        foreach (var path in sets)
        {
            var name = Path.GetRelativePath(RealLibrary.ProjectsFolder(), path);

            try
            {
                var set = LiveSet.Read(path);
                var xml = RawXml(path);

                (string What, int Read, int Raw)[] counts =
                [
                    ("tracks", set.Tracks.Count, TrackStart.Count(xml)),
                    (
                        "audio clips",
                        set.Tracks.Sum(t => t.AudioClips.Count),
                        AudioClipStart.Count(xml)
                    ),
                    (
                        "warp markers",
                        set.Tracks.Sum(t => t.AudioClips.Sum(c => c.Warp.Markers.Count)),
                        WarpMarkersBlock
                            .Matches(xml)
                            .Sum(block => WarpMarkerStart.Count(block.Value))
                    ),
                    ("locators", set.Locators.Count, LocatorStart.Count(xml)),
                ];

                wrong.AddRange(
                    counts
                        .Where(c => c.Read != c.Raw)
                        .Select(c => $"{name}: {c.What} read {c.Read}, raw {c.Raw}")
                );
                wrong.AddRange(OutOfStep(set).Select(clip => $"{name}: {clip}"));
            }
            catch (Exception ex)
            {
                wrong.Add($"{name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        Assert.True(
            wrong.Count is 0,
            $"{wrong.Count} problems in {sets.Count} sets:\n{string.Join('\n', wrong)}"
        );
    }

    /// <summary>
    /// The arrangement clips whose length is not their loop region's length less the start offset,
    /// which holds for every clip with Loop off and is what makes the clip-beat mapping right.
    /// </summary>
    private static IEnumerable<string> OutOfStep(LiveSet set) =>
        set.Tracks.SelectMany(track =>
            track
                .AudioClips.Where(clip =>
                    clip.Location is ClipLocation.Arrangement && !clip.IsLooped
                )
                .Where(clip =>
                    Math.Abs(
                        clip.End - clip.Start - (clip.LoopEnd - clip.LoopStart - clip.StartOffset)
                    ) > 1e-6
                )
                .Select(clip =>
                    $"track {track.Id} clip {clip.Id} is not as long as its loop region"
                )
        );

    internal static List<string> SetsIn(string projects) =>
        [
            .. Directory
                .EnumerateFiles(projects, "*.als", SearchOption.AllDirectories)
                .Where(set =>
                    !Path.GetRelativePath(projects, set)
                        .Split(Path.DirectorySeparatorChar)
                        .Contains("Backup", StringComparer.OrdinalIgnoreCase)
                )
                .Order(StringComparer.OrdinalIgnoreCase),
        ];

    /// <summary>The set's XML as text, opened shared since Live may have the set open.</summary>
    internal static string RawXml(string path)
    {
        using var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete
        );
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);

        return reader.ReadToEnd();
    }
}
