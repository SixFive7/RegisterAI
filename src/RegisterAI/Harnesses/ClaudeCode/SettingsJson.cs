// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;

namespace RegisterAI.Harnesses.ClaudeCode;

/// <summary>
/// The text of Claude Code's settings.json: read as strict JSON, as Claude Code reads it,
/// and written in the format Claude Code gives it, with every key, value and number as it was.
/// </summary>
/// <remarks>
/// Measured 2026-12-25 at Claude Code 2.1.358, whose <c>claude plugin install</c> writes the
/// file: two spaces, line feeds, one at the end, no byte order mark, and the escapes of
/// JavaScript's <c>JSON.stringify</c>, whatever the file had. Its own write also moves the keys
/// it knows to the front, rewrites numbers and keeps one of two keys of the same name; this one
/// does none of that.
/// </remarks>
internal static class SettingsJson
{
    private static readonly JsonWriterOptions Format = new() { Indented = true, NewLine = "\n", MaxDepth = int.MaxValue, Encoder = new JavaScriptEscapes() };

    /// <summary>Reads a file's bytes as an object, in which a key named twice has its last value.</summary>
    /// <param name="bytes">The bytes, or null when there is no file, which reads as an empty object.</param>
    /// <returns>The object.</returns>
    /// <exception cref="JsonException">It is not a JSON object in UTF-8.</exception>
    public static JsonElement Read(byte[]? bytes)
    {
        var root = JsonElement.Parse(Text(bytes).Span, new JsonDocumentOptions { MaxDepth = int.MaxValue });

        return root.ValueKind is JsonValueKind.Object ? root : throw new JsonException("it does not hold a JSON object");
    }

    /// <summary>Reads the bytes of an object to change it; a key named twice is refused, because one of the two would be lost.</summary>
    /// <param name="bytes">The bytes, or null when there is no file.</param>
    /// <returns>The object.</returns>
    /// <exception cref="JsonException">It is not a JSON object in UTF-8, or it names a key twice.</exception>
    public static JsonObject Open(byte[]? bytes) =>
        JsonNode.Parse(Text(bytes).Span, null, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = int.MaxValue })!.AsObject();

    /// <summary>The bytes of an object in Claude Code's format.</summary>
    /// <param name="root">The object.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="InvalidOperationException">It holds an escaped half of a surrogate pair, which UTF-8 cannot hold.</exception>
    public static byte[] Write(JsonObject root)
    {
        ArgumentNullException.ThrowIfNull(root);

        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream, Format))
        {
            root.WriteTo(writer);
        }

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    /// <summary>A file's bytes without a byte order mark, which JSON does not have and Claude Code skips.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The rest.</returns>
    public static ReadOnlyMemory<byte> WithoutMark(byte[] bytes) => bytes.AsMemory(bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0);

    private static ReadOnlyMemory<byte> Text(byte[]? bytes)
    {
        var text = WithoutMark(bytes ?? "{}"u8.ToArray());

        // .NET's reader does not look inside a string, and its writer puts U+FFFD for what is not UTF-8.
        return !Utf8.IsValid(text.Span) ? throw new JsonException("it is not UTF-8 text")
            : text.Span.Trim(" \t\r\n"u8).IsEmpty ? throw new JsonException("it is empty, which is what a write cut short leaves")
            : text;
    }

    /// <summary>
    /// Escapes what <c>JSON.stringify</c> escapes: a quote, a backslash and what is below a
    /// space. .NET's most relaxed encoder also escapes a no-break space, U+2028 and every
    /// character past U+FFFF.
    /// </summary>
    private sealed class JavaScriptEscapes : JavaScriptEncoder
    {
        public override int MaxOutputCharactersPerInputCharacter => 6;

        public override bool WillEncode(int unicodeScalar) => unicodeScalar is < ' ' or '"' or '\\';

        public override unsafe int FindFirstCharacterToEncode(char* text, int textLength)
        {
            for (var index = 0; index < textLength; index++)
            {
                if (WillEncode(text[index]))
                {
                    return index;
                }
            }

            return -1;
        }

        public override unsafe bool TryEncodeUnicodeScalar(int unicodeScalar, char* buffer, int bufferLength, out int numberOfCharactersWritten)
        {
            var escape = unicodeScalar switch
            {
                '"' => "\\\"",
                '\\' => @"\\",
                '\b' => @"\b",
                '\f' => @"\f",
                '\n' => @"\n",
                '\r' => @"\r",
                '\t' => @"\t",
                _ => $"\\u{unicodeScalar:x4}",
            };

            var fits = escape.TryCopyTo(new Span<char>(buffer, bufferLength));

            numberOfCharactersWritten = fits ? escape.Length : 0;
            return fits;
        }
    }
}
