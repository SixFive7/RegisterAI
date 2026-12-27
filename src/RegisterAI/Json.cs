// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace RegisterAI;

/// <summary>RegisterAI's JSON: UTF-8, indented, with a line feed at the end.</summary>
internal static class Json
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        NewLine = "\n",

        // A path with other letters stays readable. This never goes into HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Settings as deep as a harness can have them, with a limit on what the indenting costs.</summary>
    public static readonly JsonDocumentOptions Nested = new() { MaxDepth = 1000 };

    public static byte[] Document(Action<Utf8JsonWriter> body, JsonWriterOptions? options = null)
    {
        using var document = new MemoryStream();

        using (var writer = new Utf8JsonWriter(document, options ?? WriterOptions))
        {
            body(writer);
        }

        document.WriteByte((byte)'\n');

        return document.ToArray();
    }

    /// <summary>Why JSON could not be read: the place alone where .NET names it, because its message repeats what stands there, which can be a secret.</summary>
    public static string Why(Exception failure) =>
        failure is JsonException { LineNumber: { } line, BytePositionInLine: { } at }
            ? $"reading stops at line {line + 1}, byte {at + 1}"
            : failure.Message.TrimEnd('.');

    /// <summary>A file's bytes without a byte order mark, which a harness skips and .NET's reader refuses.</summary>
    public static ReadOnlyMemory<byte> WithoutMark(byte[] bytes) => bytes.AsMemory(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0);

    public static void WriteStrings(this Utf8JsonWriter writer, string name, IEnumerable<string> values)
    {
        writer.WritePropertyName(name);
        writer.WriteStrings(values);
    }

    public static void WriteStrings(this Utf8JsonWriter writer, IEnumerable<string> values)
    {
        writer.WriteStartArray();

        foreach (var value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    public static void WriteHeader(this Utf8JsonWriter writer, string? verb)
    {
        writer.WriteString("tool", Vocabulary.Tool);
        writer.WriteString("version", ToolVersion.Text);
        writer.WriteNumber("schema", Vocabulary.Schema);
        writer.WriteString("verb", verb);
    }
}
