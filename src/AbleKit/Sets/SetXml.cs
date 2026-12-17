using System.Globalization;
using System.Text;

namespace AbleKit.Sets;

/// <summary>An element of a set's text: where its tags are, so an edit can replace just those characters.</summary>
internal sealed class XmlNode(string name, XmlNode? parent, int start)
{
    public string Name { get; } = name;

    public XmlNode? Parent { get; } = parent;

    public List<XmlNode> Children { get; } = [];

    /// <summary>Where its start tag's <c>&lt;</c> is.</summary>
    public int Start { get; } = start;

    /// <summary>Just past its start tag's <c>&gt;</c>.</summary>
    public int StartTagEnd { get; set; }

    /// <summary>Where its end tag's <c>&lt;</c> is; -1 for an element written <c>&lt;X /&gt;</c>.</summary>
    public int EndTagStart { get; set; } = -1;

    /// <summary>Just past the element.</summary>
    public int End { get; set; }

    public bool IsEmpty => EndTagStart < 0;
}

/// <summary>One change to a set's text: the characters from <see cref="Start"/> up to <see cref="End"/> become <see cref="Text"/>.</summary>
internal readonly record struct Splice(int Start, int End, string Text);

/// <summary>
/// A set's XML as the text Live wrote, with an index of where each element sits. It never rewrites the
/// text it holds: changes are <see cref="Splice"/>s applied by <see cref="Apply"/>, which give back new
/// text with every other character as it was.
/// </summary>
internal sealed class SetXml
{
    public SetXml(string text)
    {
        Text = text;
        Root = Scan(text);
        Eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    }

    public string Text { get; }

    public XmlNode Root { get; }

    /// <summary>The line ending the set uses, for the lines an edit adds.</summary>
    public string Eol { get; }

    /// <summary>The text with <paramref name="splices"/> applied, each against the text as it is now.</summary>
    public static string Apply(string text, IEnumerable<Splice> splices)
    {
        var ordered = splices.OrderByDescending(s => s.Start).ThenByDescending(s => s.End).ToList();
        var floor = text.Length;
        var builder = new StringBuilder(text);

        foreach (var splice in ordered)
        {
            if (splice.End > floor || splice.Start > splice.End)
                throw new InvalidOperationException("two edits overlap");

            builder
                .Remove(splice.Start, splice.End - splice.Start)
                .Insert(splice.Start, splice.Text);
            floor = splice.Start;
        }

        return builder.ToString();
    }

    public XmlNode? Find(XmlNode from, string path)
    {
        var node = from;

        foreach (var name in path.Split('/'))
        {
            node = node.Children.FirstOrDefault(child => child.Name == name);

            if (node is null)
                return null;
        }

        return node;
    }

    public XmlNode Need(XmlNode from, string path) =>
        Find(from, path)
        ?? throw new InvalidDataException(
            $"Not a Live set AbleKit edits: <{path}> is missing in <{from.Name}>."
        );

    /// <summary>Where the characters of attribute <paramref name="name"/>'s value are, inside the quotes.</summary>
    public (int Start, int End)? AttributeSpan(XmlNode node, string name)
    {
        var key = $" {name}=\"";
        var at = Text.IndexOf(
            key,
            node.Start,
            node.StartTagEnd - node.Start,
            StringComparison.Ordinal
        );

        if (at < 0)
            return null;

        var start = at + key.Length;

        return (start, Text.IndexOf('"', start));
    }

    public string? Attribute(XmlNode node, string name) =>
        AttributeSpan(node, name) is var (start, end) ? Text[start..end] : null;

    /// <summary>The raw <c>Value</c> of the element at <paramref name="path"/> under <paramref name="from"/>.</summary>
    public string ValueOf(XmlNode from, string path) =>
        Attribute(Need(from, path), "Value")
        ?? throw new InvalidDataException($"Not a Live set AbleKit edits: <{path}> has no Value.");

    public double NumberOf(XmlNode from, string path) =>
        double.TryParse(
            ValueOf(from, path),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var n
        )
            ? n
            : throw new InvalidDataException(
                $"Not a Live set AbleKit edits: <{path}> is not a number."
            );

    /// <summary>A change of the <c>Value</c> of the element at <paramref name="path"/>; none when it already holds <paramref name="raw"/>.</summary>
    public Splice? SetValue(XmlNode from, string path, string raw)
    {
        var node = Need(from, path);
        var (start, end) =
            AttributeSpan(node, "Value")
            ?? throw new InvalidDataException(
                $"Not a Live set AbleKit edits: <{path}> has no Value."
            );

        return Text.AsSpan(start, end - start).SequenceEqual(raw)
            ? null
            : new Splice(start, end, raw);
    }

    /// <summary>The whole lines an element is on, when it shares them with nothing else.</summary>
    public (int Start, int End) Lines(XmlNode node)
    {
        var start = node.Start;

        while (start > 0 && Text[start - 1] is ' ' or '\t')
            start--;

        if (start > 0 && Text[start - 1] is not '\n')
            throw new InvalidDataException(
                $"Not a Live set AbleKit edits: <{node.Name}> shares its line."
            );

        var end = node.End;

        while (end < Text.Length && Text[end] is ' ' or '\t')
            end++;

        if (end < Text.Length)
        {
            end += Text[end] is '\r' && end + 1 < Text.Length && Text[end + 1] is '\n' ? 2 : 1;

            if (Text[end - 1] is not '\n')
                throw new InvalidDataException(
                    $"Not a Live set AbleKit edits: <{node.Name}> shares its line."
                );
        }

        return (start, end);
    }

    /// <summary>The whitespace before an element on its line.</summary>
    public string IndentOf(XmlNode node)
    {
        var start = node.Start;

        while (start > 0 && Text[start - 1] is ' ' or '\t')
            start--;

        return Text[start..node.Start];
    }

    /// <summary>Numbers as Live writes them: the shortest text that reads back as the same double, never an exponent.</summary>
    public static string Number(double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);

        return text.Contains('E')
            ? ((decimal)value).ToString(
                "0.############################",
                CultureInfo.InvariantCulture
            )
            : text;
    }

    /// <summary>Text for an attribute value: the characters XML needs escaped.</summary>
    public static string Escape(string value)
    {
        if (value.Any(char.IsControl))
            throw new ArgumentException("a name cannot hold control characters", nameof(value));

        return value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
    }

    private static XmlNode Scan(string text)
    {
        Stack<XmlNode> open = [];
        XmlNode? root = null;
        var at = 0;

        while ((at = text.IndexOf('<', at)) >= 0)
        {
            if (at + 1 >= text.Length)
                throw Broken("cut short");

            switch (text[at + 1])
            {
                case '?':
                    at = Past(text, "?>", at);

                    break;
                case '!':
                    at = Past(text, text.AsSpan(at).StartsWith("<!--") ? "-->" : ">", at);

                    break;
                case '/':
                    var close = text.IndexOf('>', at);

                    if (close < 0 || !open.TryPop(out var done))
                        throw Broken("an end tag with nothing open");

                    done.EndTagStart = at;
                    done.End = close + 1;
                    at = close + 1;

                    break;
                default:
                    var name = at + 1;
                    var nameEnd = name;

                    while (
                        nameEnd < text.Length
                        && text[nameEnd] is not (' ' or '\t' or '\r' or '\n' or '>' or '/')
                    )
                        nameEnd++;

                    var end = TagEnd(text, nameEnd);
                    var node = new XmlNode(
                        text[name..nameEnd],
                        open.TryPeek(out var parent) ? parent : null,
                        at
                    )
                    {
                        StartTagEnd = end + 1,
                    };

                    parent?.Children.Add(node);
                    root ??= node;

                    if (text[end - 1] is '/')
                        node.End = end + 1;
                    else
                        open.Push(node);

                    at = end + 1;

                    break;
            }
        }

        return open.Count is 0 && root is not null
            ? root
            : throw Broken("an element is never closed");
    }

    private static int Past(string text, string marker, int from)
    {
        var at = text.IndexOf(marker, from, StringComparison.Ordinal);

        return at < 0 ? throw Broken("cut short") : at + marker.Length;
    }

    /// <summary>The <c>&gt;</c> that ends the tag, past any inside an attribute's quotes.</summary>
    private static int TagEnd(string text, int from)
    {
        var quote = '\0';

        for (var i = from; i < text.Length; i++)
        {
            var c = text[i];

            if (quote is not '\0')
                quote = c == quote ? '\0' : quote;
            else if (c is '"' or '\'')
                quote = c;
            else if (c is '>')
                return i;
        }

        throw Broken("cut short");
    }

    private static InvalidDataException Broken(string why) =>
        new($"Not a Live set AbleKit edits: the XML is {why}.");
}
