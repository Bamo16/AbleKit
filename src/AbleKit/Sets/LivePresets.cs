namespace AbleKit.Sets;

/// <summary>A device preset (<c>.adv</c>) that Live installed.</summary>
/// <param name="Name">The preset's name, such as <c>Drift</c>.</param>
/// <param name="Path">The preset's file, for <see cref="LiveSetEditor.AddDevice"/>.</param>
/// <param name="Install">The Live install it was found in, such as <c>Live 12 Lite</c>.</param>
public sealed record LivePreset(string Name, string Path, string Install);

/// <summary>
/// Finds the default instrument presets Live installs, to put on a track with
/// <see cref="LiveSetEditor.AddDevice"/>. AbleKit ships none. A preset being on disk does not mean the
/// user's edition of Live includes the device.
/// </summary>
public static class LivePresets
{
    private const string Instruments = "Core Library/Defaults/Instruments";

    /// <summary>
    /// The default instrument presets of every Live install found, newest install first and by name
    /// within one. Empty when there is none. On Windows it looks in
    /// <c>%ProgramData%\Ableton\Live *\Resources</c> (where Live 12 puts them) and
    /// <c>%ProgramFiles%\Ableton\Live *\Resources</c>; on macOS in
    /// <c>/Applications/Ableton Live *.app/Contents/App-Resources</c>.
    /// </summary>
    public static IReadOnlyList<LivePreset> DefaultInstruments() => DefaultInstruments(Installs());

    /// <summary>The default instrument presets of the given installs, ordered as <see cref="DefaultInstruments()"/>.</summary>
    /// <param name="installs">
    /// Install folders: a Windows <c>...\Live 12 Lite</c> folder, or a macOS <c>Ableton Live 12 Lite.app</c>.
    /// </param>
    public static IReadOnlyList<LivePreset> DefaultInstruments(IEnumerable<string> installs)
    {
        ArgumentNullException.ThrowIfNull(installs);

        return
        [
            .. installs
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(i => (Install: i, Folder: InstrumentFolder(i)))
                .Where(x => x.Folder is not null)
                .OrderByDescending(x => Version(x.Install))
                .ThenBy(x => x.Install, StringComparer.OrdinalIgnoreCase)
                .SelectMany(x =>
                    Directory
                        .EnumerateFiles(x.Folder!, "*.adv")
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .Select(f => new LivePreset(
                            Path.GetFileNameWithoutExtension(f),
                            f,
                            InstallName(x.Install)
                        ))
                ),
        ];
    }

    /// <summary>The Live install folders found on this machine, as <see cref="DefaultInstruments()"/> looks for them.</summary>
    public static IReadOnlyList<string> Installs()
    {
        var found = new List<string>();

        if (OperatingSystem.IsWindows())
            foreach (
                var root in new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                }
            )
                found.AddRange(Children(Path.Combine(root, "Ableton"), "Live *"));
        else if (OperatingSystem.IsMacOS())
            found.AddRange(Children("/Applications", "Ableton Live *.app"));

        return found;
    }

    private static string[] Children(string folder, string pattern)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder, pattern) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string? InstrumentFolder(string install)
    {
        foreach (var resources in new[] { "Resources", "Contents/App-Resources" })
        {
            var folder = Path.Combine(install, resources, Instruments);

            if (Directory.Exists(folder))
                return folder;
        }

        return null;
    }

    private static string InstallName(string install)
    {
        var name = Path.GetFileName(install.TrimEnd('/', '\\'));

        return name.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>The major version in a name such as <c>Live 12 Lite</c>; 0 when there is none.</summary>
    private static int Version(string install) =>
        InstallName(install)
            .Split(' ')
            .Select(p => int.TryParse(p, out var n) ? n : -1)
            .FirstOrDefault(n => n >= 0);
}
