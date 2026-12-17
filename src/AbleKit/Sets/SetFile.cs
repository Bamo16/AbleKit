using System.IO.Compression;

namespace AbleKit.Sets;

/// <summary>What every reader of a set shares: a set is a gzip file holding UTF-8 XML.</summary>
internal static class SetFile
{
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
}
