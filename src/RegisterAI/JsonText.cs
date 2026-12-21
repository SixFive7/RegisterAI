// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;

namespace RegisterAI;

/// <summary>
/// A JSON file edited as text: one string element added to an array or taken out of it,
/// with the objects and the array on the way made where they are missing, and every other
/// byte left as it was, order, indentation, line ends and a byte order mark included.
/// </summary>
/// <remarks>
/// <para>
/// The file is parsed the way Claude Code parses its settings: strict JSON, no comments
/// and no trailing commas. Measured 2026-12-21 at Claude Code 2.1.353: a settings file
/// with a <c>//</c> comment or a trailing comma is refused with <c>Invalid JSON syntax in
/// settings file</c> and left byte for byte, so a file this reader refuses is one Claude
/// Code does not read either.
/// </para>
/// <para>
/// A member named twice is read as its last occurrence, which is what JavaScript's
/// <c>JSON.parse</c> keeps. What is inserted copies the file's own style: its line end,
/// the indentation of the lines around it, and a space after a colon when the file has
/// one. A file with no line break gets the element on the same line.
/// </para>
/// <para>
/// A file that is not UTF-8, or holds an escaped half of a surrogate pair, which no
/// string can hold, is refused as well, and nothing is thrown: such a file is left for its
/// owner to mend, and RegisterAI writes nothing into it.
/// </para>
/// </remarks>
internal sealed class JsonText
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private readonly byte[] _bytes;
    private readonly ObjectNode _root;
    private readonly string _newLine;
    private readonly string _unit;
    private readonly bool _spaced;
    private readonly bool _multiLine;

    private JsonText(byte[] bytes, ObjectNode root)
    {
        _bytes = bytes;
        _root = root;
        _newLine = Contains(bytes, "\r\n"u8) ? "\r\n" : "\n";
        _multiLine = Array.IndexOf(bytes, (byte)'\n') >= 0;
        _unit = Unit(root);
        _spaced = Spaced(root);
    }

    /// <summary>The empty object a file that does not exist starts as: Claude Code's own style, two spaces and a line feed.</summary>
    public static byte[] Empty { get; } = "{}\n"u8.ToArray();

    /// <summary>Reads a file's bytes as an object.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="problem">Why it is not an object this reader can edit, or null.</param>
    /// <returns>The text, or null with the problem.</returns>
    public static JsonText? Parse(byte[] bytes, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var offset = bytes.AsSpan().StartsWith(Bom) ? Bom.Length : 0;

        if (bytes.AsSpan(offset).Trim(" \t\r\n"u8).IsEmpty)
        {
            problem = "it is empty, which is what a write cut short leaves";
            return null;
        }

        if (!Utf8.IsValid(bytes.AsSpan(offset)))
        {
            problem = "it is not UTF-8 text";
            return null;
        }

        try
        {
            var reader = new Utf8JsonReader(bytes.AsSpan(offset), new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false });

            if (!reader.Read() || reader.TokenType is not JsonTokenType.StartObject)
            {
                problem = "it does not hold a JSON object";
                return null;
            }

            var root = (ObjectNode)ReadValue(ref reader, offset);

            if (reader.Read())
            {
                problem = "it holds more than one JSON value";
                return null;
            }

            problem = null;
            return new JsonText(bytes, root);
        }
        catch (JsonException failure)
        {
            problem = "it is not JSON Claude Code reads: " + failure.Message;
            return null;
        }
        catch (InvalidOperationException failure)
        {
            // An escaped half of a surrogate pair is JSON, and no string can be made of it.
            problem = "it holds a string that cannot be read as text: " + failure.Message;
            return null;
        }
    }

    /// <summary>The string elements of the array at a path.</summary>
    /// <param name="path">The member names from the root to the array.</param>
    /// <param name="problem">Why the path holds no array of strings, when something of another kind is in the way, or null.</param>
    /// <returns>The strings, empty when the path does not exist; null with the problem.</returns>
    public IReadOnlyList<string>? Strings(IReadOnlyList<string> path, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(path);

        Node node = _root;

        for (var index = 0; index < path.Count; index++)
        {
            if (node is not ObjectNode holder)
            {
                problem = $"'{string.Join('.', path.Take(index))}' is not an object";
                return null;
            }

            if (holder.Last(path[index]) is not { } member)
            {
                problem = null;
                return [];
            }

            node = member.Value;
        }

        if (node is not ArrayNode array)
        {
            problem = $"'{string.Join('.', path)}' is not an array";
            return null;
        }

        problem = null;
        return [.. array.Items.OfType<ScalarNode>().Where(item => item.Text is not null).Select(item => item.Text!)];
    }

    /// <summary>Whether the value at a path is the literal <c>true</c>.</summary>
    /// <param name="path">The member names from the root to the value.</param>
    /// <returns>Whether it is; false for any other value and for a path that does not exist.</returns>
    public bool IsTrue(IReadOnlyList<string> path)
    {
        ArgumentNullException.ThrowIfNull(path);

        Node node = _root;

        foreach (var name in path)
        {
            if (node is not ObjectNode holder || holder.Last(name) is not { } member)
            {
                return false;
            }

            node = member.Value;
        }

        return node is ScalarNode { Text: null } scalar && _bytes.AsSpan(scalar.Start, scalar.End - scalar.Start).SequenceEqual("true"u8);
    }

    /// <summary>The bytes with a string added to the array at a path, made where it is missing.</summary>
    /// <param name="path">The member names from the root to the array.</param>
    /// <param name="value">The string.</param>
    /// <param name="problem">Why it cannot be added, or null.</param>
    /// <returns>The new bytes; the same bytes when the array holds the string already; null with the problem.</returns>
    public byte[]? Add(IReadOnlyList<string> path, string value, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(path);

        var holder = _root;

        for (var index = 0; index < path.Count; index++)
        {
            if (holder.Last(path[index]) is not { } member)
            {
                problem = null;
                return InsertMember(holder, path[index], [.. path.Skip(index + 1)], value);
            }

            if (index == path.Count - 1)
            {
                if (member.Value is not ArrayNode array)
                {
                    problem = $"'{string.Join('.', path)}' is not an array";
                    return null;
                }

                problem = null;
                return array.Items.OfType<ScalarNode>().Any(item => item.Text == value) ? _bytes : InsertItem(array, member, value);
            }

            if (member.Value is not ObjectNode next)
            {
                problem = $"'{string.Join('.', path.Take(index + 1))}' is not an object";
                return null;
            }

            holder = next;
        }

        throw new ArgumentException("The path is empty.", nameof(path));
    }

    /// <summary>The bytes with the first string a test matches taken out of the array at a path.</summary>
    /// <param name="path">The member names from the root to the array.</param>
    /// <param name="match">Which strings go.</param>
    /// <param name="problem">Why it cannot be taken out, or null.</param>
    /// <returns>The new bytes; the same bytes when no string matches or the path does not exist; null with the problem.</returns>
    public byte[]? RemoveFirst(IReadOnlyList<string> path, Func<string, bool> match, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(match);

        if (Strings(path, out problem) is null)
        {
            return null;
        }

        Node node = _root;

        foreach (var name in path)
        {
            if (node is not ObjectNode holder || holder.Last(name) is not { } member)
            {
                return _bytes;
            }

            node = member.Value;
        }

        var array = (ArrayNode)node;
        var index = array.Items.FindIndex(item => item is ScalarNode { Text: { } text } && match(text));

        if (index < 0)
        {
            return _bytes;
        }

        var items = array.Items;

        // The element goes with the separator on one side of it: the one after it, or for
        // the last element the one before it, so the lines around it keep their shape.
        return items.Count is 1
            ? Splice(array.Start + 1, array.End - 1, string.Empty)
            : index < items.Count - 1
                ? Splice(items[index].Start, items[index + 1].Start, string.Empty)
                : Splice(items[index - 1].End, items[index].End, string.Empty);
    }

    /// <summary>The bytes with every string a test matches taken out of the array at a path.</summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <param name="path">The member names from the root to the array.</param>
    /// <param name="match">Which strings go.</param>
    /// <param name="problem">Why they cannot be taken out, or null.</param>
    /// <returns>The new bytes; the same bytes when none matches; null with the problem.</returns>
    public static byte[]? RemoveAll(byte[] bytes, IReadOnlyList<string> path, Func<string, bool> match, out string? problem)
    {
        var current = bytes;

        // Each pass takes one out and reads the result again, so every offset it uses is
        // one of the text it edits.
        for (var pass = 0; pass < 1000; pass++)
        {
            if (Parse(current, out problem) is not { } text)
            {
                return null;
            }

            var next = text.RemoveFirst(path, match, out problem);

            if (next is null || ReferenceEquals(next, current))
            {
                return next;
            }

            current = next;
        }

        problem = "it holds more matching elements than this edit takes out";
        return null;
    }

    private static Node ReadValue(ref Utf8JsonReader reader, int offset)
    {
        var start = (int)reader.TokenStartIndex + offset;

        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
            {
                var node = new ObjectNode(start);

                while (reader.Read())
                {
                    if (reader.TokenType is JsonTokenType.EndObject)
                    {
                        node.End = (int)reader.TokenStartIndex + offset + 1;
                        return node;
                    }

                    var nameStart = (int)reader.TokenStartIndex + offset;
                    var name = reader.GetString()!;

                    _ = reader.Read();
                    node.Members.Add(new Member(name, nameStart, ReadValue(ref reader, offset)));
                }

                throw new JsonException("an object is not closed");
            }

            case JsonTokenType.StartArray:
            {
                var node = new ArrayNode(start);

                while (reader.Read())
                {
                    if (reader.TokenType is JsonTokenType.EndArray)
                    {
                        node.End = (int)reader.TokenStartIndex + offset + 1;
                        return node;
                    }

                    node.Items.Add(ReadValue(ref reader, offset));
                }

                throw new JsonException("an array is not closed");
            }

            case JsonTokenType.String:
                return new ScalarNode(start, (int)reader.BytesConsumed + offset, reader.GetString());

            default:
                return new ScalarNode(start, (int)reader.BytesConsumed + offset, null);
        }
    }

    private byte[] InsertItem(ArrayNode array, Member member, string value)
    {
        var literal = Literal(value);

        if (array.Items.Count > 0)
        {
            var last = array.Items[^1];

            return LeadingIndent(last.Start) is { } indent
                ? Splice(last.End, last.End, "," + _newLine + indent + literal)
                : Splice(last.End, last.End, (_spaced ? ", " : ",") + literal);
        }

        var own = LineIndent(member.NameStart);

        return _multiLine
            ? Splice(array.Start + 1, array.End - 1, _newLine + own + _unit + literal + _newLine + own)
            : Splice(array.Start + 1, array.End - 1, literal);
    }

    private byte[] InsertMember(ObjectNode holder, string name, IReadOnlyList<string> rest, string value)
    {
        if (holder.Members.Count > 0)
        {
            var last = holder.Members[^1];

            if (LeadingIndent(last.NameStart) is { } indent)
            {
                return Splice(last.Value.End, last.Value.End, "," + _newLine + indent + MemberText(name, rest, value, indent));
            }

            return Splice(last.Value.End, last.Value.End, (_spaced ? ", " : ",") + MemberText(name, rest, value, null));
        }

        if (!_multiLine)
        {
            return Splice(holder.Start + 1, holder.End - 1, MemberText(name, rest, value, null));
        }

        var own = LineIndent(holder.Start);
        var inner = own + _unit;

        return Splice(holder.Start + 1, holder.End - 1, _newLine + inner + MemberText(name, rest, value, inner) + _newLine + own);
    }

    /// <summary>A member and its value: objects down the rest of the path, then an array holding the string; on lines of their own at an indentation, or on one line when it is null.</summary>
    private string MemberText(string name, IReadOnlyList<string> rest, string value, string? indent)
    {
        var colon = _spaced ? ": " : ":";
        var text = new StringBuilder().Append(Literal(name)).Append(colon);

        if (rest.Count is 0)
        {
            return indent is null
                ? text.Append('[').Append(Literal(value)).Append(']').ToString()
                : text.Append('[').Append(_newLine).Append(indent).Append(_unit).Append(Literal(value)).Append(_newLine).Append(indent).Append(']').ToString();
        }

        if (indent is null)
        {
            return text.Append('{').Append(MemberText(rest[0], [.. rest.Skip(1)], value, null)).Append('}').ToString();
        }

        var inner = indent + _unit;

        return text.Append('{').Append(_newLine).Append(inner).Append(MemberText(rest[0], [.. rest.Skip(1)], value, inner)).Append(_newLine).Append(indent).Append('}').ToString();
    }

    private byte[] Splice(int from, int to, string text)
    {
        var inserted = Encoding.UTF8.GetBytes(text);
        var result = new byte[_bytes.Length - (to - from) + inserted.Length];

        _bytes.AsSpan(0, from).CopyTo(result);
        inserted.CopyTo(result.AsSpan(from));
        _bytes.AsSpan(to).CopyTo(result.AsSpan(from + inserted.Length));

        return result;
    }

    /// <summary>The spaces and tabs a position's line starts with, when the position is the first thing on that line; otherwise null.</summary>
    private string? LeadingIndent(int position)
    {
        var start = LineStart(position);

        for (var index = start; index < position; index++)
        {
            if (_bytes[index] is not ((byte)' ' or (byte)'\t'))
            {
                return null;
            }
        }

        return Encoding.UTF8.GetString(_bytes, start, position - start);
    }

    /// <summary>The spaces and tabs the line holding a position starts with.</summary>
    private string LineIndent(int position)
    {
        var start = LineStart(position);
        var end = start;

        while (end < _bytes.Length && _bytes[end] is (byte)' ' or (byte)'\t')
        {
            end++;
        }

        return Encoding.UTF8.GetString(_bytes, start, end - start);
    }

    private int LineStart(int position)
    {
        var start = position;

        while (start > 0 && _bytes[start - 1] is not (byte)'\n')
        {
            start--;
        }

        // The byte order mark belongs to no line's indentation.
        return start is 0 && _bytes.AsSpan().StartsWith(Bom) ? Bom.Length : start;
    }

    /// <summary>One level of indentation: what the root's first member stands in from the root's own line, or two spaces.</summary>
    private string Unit(ObjectNode root)
    {
        if (root.Members.Count > 0 && LeadingIndent(root.Members[0].NameStart) is { Length: > 0 } member)
        {
            var own = LineIndent(root.Start);

            if (member.Length > own.Length && member.StartsWith(own, StringComparison.Ordinal))
            {
                return member[own.Length..];
            }
        }

        return "  ";
    }

    /// <summary>Whether the file puts a space after a colon: its first member decides, and a file without members gets one.</summary>
    private bool Spaced(ObjectNode root)
    {
        var first = root.Members.Count > 0 ? root.Members[0] : null;

        if (first is null)
        {
            return true;
        }

        for (var index = first.NameStart + 1; index < first.Value.Start; index++)
        {
            if (_bytes[index] is (byte)':')
            {
                return index + 1 < _bytes.Length && _bytes[index + 1] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';
            }
        }

        return true;
    }

    private static string Literal(string value) => "\"" + JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).Value + "\"";

    private static bool Contains(byte[] bytes, ReadOnlySpan<byte> part) => bytes.AsSpan().IndexOf(part) >= 0;

    private abstract class Node(int start)
    {
        public int Start { get; } = start;

        public int End { get; set; }
    }

    private sealed class ScalarNode : Node
    {
        public ScalarNode(int start, int end, string? text)
            : base(start)
        {
            End = end;
            Text = text;
        }

        /// <summary>The string's value, or null for a number, true, false or null.</summary>
        public string? Text { get; }
    }

    private sealed class ArrayNode(int start) : Node(start)
    {
        public List<Node> Items { get; } = [];
    }

    private sealed class ObjectNode(int start) : Node(start)
    {
        public List<Member> Members { get; } = [];

        public Member? Last(string name) => Members.LastOrDefault(member => member.Name == name);
    }

    private sealed record Member(string Name, int NameStart, Node Value);
}
