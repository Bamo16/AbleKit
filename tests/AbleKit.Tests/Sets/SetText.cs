using System.IO.Compression;
using System.Text;
using AbleKit.Sets;

namespace AbleKit.Tests.Sets;

/// <summary>The fixture set and its text, for the tests that cut it about or compare the text of an edit.</summary>
internal static class SetText
{
    public static readonly string FixturePath = Path.Combine(
        AppContext.BaseDirectory,
        "Fixtures",
        "set-small.als"
    );

    public static LiveSetEditor Fixture() => LiveSetEditor.Open(FixturePath);

    public static string Unzip(byte[] gz)
    {
        using var gzip = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);

        return reader.ReadToEnd();
    }

    public static byte[] Gzip(string xml)
    {
        using var memory = new MemoryStream();

        using (var gzip = new GZipStream(memory, CompressionLevel.Fastest))
            gzip.Write(Encoding.UTF8.GetBytes(xml));

        return memory.ToArray();
    }

    /// <summary>The fixture's XML.</summary>
    public static string FixtureXml() => Unzip(File.ReadAllBytes(FixturePath));

    /// <summary>
    /// The text with the first <paramref name="element"/> at or after <paramref name="from"/> cut out,
    /// whole lines and all.
    /// </summary>
    public static string Without(string xml, string element, string from)
    {
        var after = xml.IndexOf(from, StringComparison.Ordinal);
        var open = xml.IndexOf($"<{element}>", after, StringComparison.Ordinal);
        var close =
            xml.IndexOf($"</{element}>", open, StringComparison.Ordinal) + element.Length + 3;
        var start = xml.LastIndexOf('\n', open) + 1;
        var end = xml.IndexOf('\n', close) + 1;

        return xml[..start] + xml[end..];
    }

    public static LiveSetEditor Edit(string xml) => LiveSetEditor.Parse(Gzip(xml));
}
