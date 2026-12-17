using System.IO.Compression;
using System.Text;

namespace AbleKit.Sets;

/// <summary>What every reader and writer of a set shares: a set is a gzip file holding UTF-8 XML.</summary>
internal static class SetFile
{
    /// <summary>The folder in a project that holds Live's own backups and the ones made here.</summary>
    public const string BackupFolder = "Backup";

    /// <summary>The XML inside <paramref name="set"/>, a gzip stream; reading it throws <see cref="InvalidDataException"/> if it is not one.</summary>
    public static GZipStream Decompress(Stream set) => new(set, CompressionMode.Decompress);

    /// <summary>The whole XML of the set at <paramref name="path"/> as text.</summary>
    public static string ReadText(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = Decompress(file);
        using var reader = new StreamReader(gzip);

        return reader.ReadToEnd();
    }

    /// <summary>The gzip of <paramref name="xml"/> as UTF-8 without a byte order mark.</summary>
    public static byte[] Compress(string xml)
    {
        using var memory = new MemoryStream();

        using (var gzip = new GZipStream(memory, CompressionLevel.Optimal))
            gzip.Write(new UTF8Encoding(false).GetBytes(xml));

        return memory.ToArray();
    }

    /// <exception cref="ArgumentException"><paramref name="label"/> is empty or cannot be in a file name.</exception>
    public static void CheckLabel(string label)
    {
        if (
            string.IsNullOrWhiteSpace(label)
            || label.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
        )
            throw new ArgumentException($"'{label}' cannot go in a file name", "backupLabel");
    }

    /// <summary>Copies the set into its project's <c>Backup</c> folder as <c>Song [label 2026-10-01 093000].als</c>.</summary>
    public static void Backup(string set, string label, TimeProvider time)
    {
        var folder = Path.Combine(Path.GetDirectoryName(set)!, BackupFolder);
        Directory.CreateDirectory(folder);

        File.Copy(
            set,
            Path.Combine(
                folder,
                $"{Path.GetFileNameWithoutExtension(set)} [{label} {time.GetLocalNow():yyyy-MM-dd HHmmss}].als"
            )
        );
    }

    /// <summary>Writes beside the set and swaps it in, so a failure leaves the set as it was.</summary>
    public static void Write(string set, string xml) => Write(set, Compress(xml));

    /// <summary>Writes the gzip <paramref name="bytes"/> beside the set and swaps it in.</summary>
    public static void Write(string set, byte[] bytes)
    {
        var temporary = $"{set}.tmp";

        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, set, overwrite: true);
    }
}
