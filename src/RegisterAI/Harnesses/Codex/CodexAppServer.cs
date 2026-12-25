// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RegisterAI.Harnesses.Codex;

/// <summary>
/// One conversation with <c>codex app-server</c>, the JSON-RPC interface Codex's own apps
/// change its configuration through: one JSON message per line, without a
/// <c>jsonrpc</c> member. It initializes, then writes each key with
/// <c>config/value/write</c> and waits for each answer before the next; or, with an entry
/// to write again, that entry's command, arguments and variables in one
/// <c>config/batchWrite</c>.
/// </summary>
/// <param name="edits">The keys to write, in order.</param>
/// <param name="entry">The entry to write again in place, instead of the keys, or null.</param>
/// <remarks>
/// <para>
/// Every answer is waited for before the input is ended: the app-server stops taking
/// requests the moment its input ends, so a request still queued then is never
/// answered. Read in its source at rust-v0.178.0-alpha.5.
/// </para>
/// <para>
/// Measured 2026-12-15 at codex-cli 0.178.0-alpha.5, in scratch homes: initialize was
/// answered 140 to 380 ms after the start, each write 2 to 14 ms after it was sent, and
/// the app-server exited 0 about 20 ms after its input ended. A value of null removes
/// the key, a write of the value already there leaves the file as it was, a write into
/// a server table that does not exist is refused without touching the file, and a
/// method this version does not have is answered with code -32600 and the words
/// <c>unknown variant</c>.
/// </para>
/// <para>
/// Measured 2026-12-21 at codex-cli 0.179.0-alpha.5.1, in scratch homes: a batch that
/// replaces <c>command</c>, <c>args</c> and <c>env</c> of an entry leaves every other key
/// of its table and the comments of the file as they were, and replaces the whole
/// <c>env</c> table; and a batch with one edit Codex refuses writes none of them. Both
/// methods are in the app-server's protocol at rust-v0.103.0, rust-v0.123.0, rust-v0.159.0
/// and rust-v0.179.0-alpha.5.1, read in its source and not run for the older ones.
/// </para>
/// </remarks>
internal sealed class CodexAppServer(IReadOnlyList<CodexAppServer.Edit> edits, CodexAppServer.Entry? entry = null)
{
    private const int Initialize = 0;
    private const int FirstWrite = 1;
    private readonly List<string> _transcript = [];

    /// <summary>The app-server's arguments: plugins switched off for this one process, then the subcommand.</summary>
    /// <remarks>
    /// <para>
    /// At its start the app-server syncs Codex's curated plugins, and the sync begins with
    /// <c>git ls-remote https://github.com/openai/plugins.git HEAD</c>, which inherits the
    /// app-server's handles. Measured 2026-12-15 at codex-cli 0.178.0-alpha.5, in scratch
    /// homes: in each of 4 starts without the override, git was started 190 to 400 ms
    /// after the app-server, the app-server exited about 20 ms after its input ended, and
    /// git was still running 45 s later, holding the app-server's output open. RegisterAI
    /// reads that output for 5 s after the app-server has gone, and the git, which is not
    /// in the app-server's job, runs on. While a harness was given every handle RegisterAI
    /// could pass on, that git held RegisterAI's own output as well, and one such git was
    /// found 11 minutes after its start with its only thread suspended and no CPU time
    /// used. In
    /// each of 4 starts with the override the app-server started no process, its output
    /// ended when it exited, and nothing was added under <c>.tmp</c> in Codex's home.
    /// </para>
    /// <para>
    /// The key is the <c>plugins</c> feature, stable and on by default in the source of
    /// rust-v0.123.0, rust-v0.166.0-alpha.6 and rust-v0.178.0-alpha.5. An override is a
    /// layer of this one process and is not written to config.toml. The source of
    /// rust-v0.103.0 has no such feature, and logs an unknown feature key and goes on;
    /// that version was read, not run.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> Arguments { get; } = ["-c", "features.plugins=false", "app-server"];

    /// <summary>How each edit was answered, in order, as far as the conversation got.</summary>
    public List<Answer> Answers { get; } = [];

    /// <summary>Why the conversation stopped before every edit was answered, or null.</summary>
    public string? Failure { get; private set; }

    /// <summary>Whether the entry's batch was sent.</summary>
    public bool BatchSent { get; private set; }

    /// <summary>How the entry's batch was answered, or null when it was not.</summary>
    public BatchAnswer? Batch { get; private set; }

    /// <summary>One line per message answered, for <c>said</c>.</summary>
    public IReadOnlyList<string> Transcript => _transcript;

    /// <summary>The edits that make a setting read as a value: the key, and every older key Codex reads in its place, removed.</summary>
    /// <param name="name">The server's name.</param>
    /// <param name="setting">The setting.</param>
    /// <param name="value">The value as Codex prints it, or null to remove the key.</param>
    /// <returns>The edits.</returns>
    public static IEnumerable<Edit> EditsFor(string name, CodexSetting setting, string? value)
    {
        ArgumentNullException.ThrowIfNull(setting);

        yield return new(setting, $"mcp_servers.{name}.{setting.Key}", value);

        foreach (var alias in setting.Aliases)
        {
            yield return new(setting, $"mcp_servers.{name}.{alias}", null);
        }
    }

    /// <summary>Has the conversation. It never throws for an app-server that misbehaves.</summary>
    /// <param name="conversation">The app-server's input and output.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>The conversation.</returns>
    public async Task TalkAsync(IConversation conversation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        var hello = Message(Initialize, "initialize", writer =>
        {
            writer.WriteStartObject("clientInfo");
            writer.WriteString("name", Vocabulary.Tool);
            writer.WriteNull("title");
            writer.WriteString("version", ToolVersion.Text);
            writer.WriteEndObject();
        });

        if (!await conversation.SendAsync(hello, cancellationToken).ConfigureAwait(false))
        {
            Failure = "it closed its input before initialize";
            return;
        }

        switch (await ReplyAsync(conversation, Initialize, cancellationToken).ConfigureAwait(false))
        {
            case null:
                Failure = "it ended its output without answering initialize";
                return;

            case { Error: { } refused }:
                Failure = "it refused initialize: " + Cut(refused);
                return;
        }

        if (!await conversation.SendAsync("{\"method\":\"initialized\"}", cancellationToken).ConfigureAwait(false))
        {
            Failure = "it closed its input after initialize";
            return;
        }

        if (entry is not null)
        {
            await RewriteAsync(conversation, entry, cancellationToken).ConfigureAwait(false);
            return;
        }

        for (var index = 0; index < edits.Count; index++)
        {
            var edit = edits[index];

            if (!await conversation.SendAsync(Write(FirstWrite + index, edit), cancellationToken).ConfigureAwait(false))
            {
                Failure = string.Create(CultureInfo.InvariantCulture, $"it closed its input after {index} of {edits.Count} writes");
                return;
            }

            if (await ReplyAsync(conversation, FirstWrite + index, cancellationToken).ConfigureAwait(false) is not { } reply)
            {
                Failure = string.Create(CultureInfo.InvariantCulture, $"it ended its output after answering {index} of {edits.Count} writes");
                return;
            }

            var refusal = reply.Error is { } error ? Cut(error) : null;

            Answers.Add(new(edit, refusal is null, reply.Status, refusal));
            _transcript.Add($"config/value/write {edit.KeyPath} = {edit.Value ?? "null"}: {refusal ?? reply.Status ?? "answered"}");
        }
    }

    /// <summary>Writes the entry's command, arguments and variables in one batch.</summary>
    private async Task RewriteAsync(IConversation conversation, Entry rewritten, CancellationToken cancellationToken)
    {
        if (!await conversation.SendAsync(BatchWrite(rewritten), cancellationToken).ConfigureAwait(false))
        {
            Failure = "it closed its input before the write";
            return;
        }

        BatchSent = true;

        if (await ReplyAsync(conversation, FirstWrite, cancellationToken).ConfigureAwait(false) is not { } reply)
        {
            Failure = "it ended its output without answering the write";
            return;
        }

        // A refusal may repeat what it was sent, the values of the variables included, so
        // they are taken out before it is cut, which could leave half of one behind.
        var refusal = reply.Error is { } error ? Cut(Redaction.Apply(error, rewritten.Environment.Select(pair => pair.Value))) : null;

        Batch = new BatchAnswer(refusal is null, refusal);
        _transcript.Add($"config/batchWrite mcp_servers.{rewritten.Name}.command, mcp_servers.{rewritten.Name}.args, mcp_servers.{rewritten.Name}.env: {refusal ?? reply.Status ?? "answered"}");
    }

    /// <summary>The batch that writes an entry's command, arguments and variables, each in place of what was there.</summary>
    private static string BatchWrite(Entry rewritten) =>
        Message(FirstWrite, "config/batchWrite", writer =>
        {
            writer.WriteStartArray("edits");
            WriteEdit(writer, $"mcp_servers.{rewritten.Name}.command", value => value.WriteStringValue(rewritten.Command));
            WriteEdit(writer, $"mcp_servers.{rewritten.Name}.args", value =>
            {
                value.WriteStartArray();

                foreach (var argument in rewritten.Arguments)
                {
                    value.WriteStringValue(argument);
                }

                value.WriteEndArray();
            });
            WriteEdit(writer, $"mcp_servers.{rewritten.Name}.env", value =>
            {
                if (rewritten.Environment.Count is 0)
                {
                    value.WriteNullValue();
                    return;
                }

                value.WriteStartObject();

                foreach (var (name, text) in rewritten.Environment)
                {
                    value.WriteString(name, text);
                }

                value.WriteEndObject();
            });
            writer.WriteEndArray();
        });

    private static void WriteEdit(Utf8JsonWriter writer, string keyPath, Action<Utf8JsonWriter> value)
    {
        writer.WriteStartObject();
        writer.WriteString("keyPath", keyPath);
        writer.WritePropertyName("value");
        value(writer);
        writer.WriteString("mergeStrategy", "replace");
        writer.WriteEndObject();
    }

    private static string Write(int id, Edit edit) =>
        Message(id, "config/value/write", writer =>
        {
            writer.WriteString("keyPath", edit.KeyPath);

            if (edit.Value is null)
            {
                writer.WriteNull("value");
            }
            else if (edit.Setting.Limit is not null)
            {
                writer.WriteNumber("value", CodexSetting.Seconds(edit.Value) ?? 0);
            }
            else
            {
                writer.WriteString("value", edit.Value);
            }

            writer.WriteString("mergeStrategy", "replace");
        });

    private static string Message(int id, string method, Action<Utf8JsonWriter> parameters)
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", id);
            writer.WriteString("method", method);
            writer.WriteStartObject("params");
            parameters(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>The answer to one request; every other line, a notification included, is passed over.</summary>
    private static async Task<Reply?> ReplyAsync(IConversation conversation, int id, CancellationToken cancellationToken)
    {
        while (await conversation.ReceiveAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (Parse(line, id) is { } reply)
            {
                return reply;
            }
        }

        return null;
    }

    private static Reply? Parse(string line, int id)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;

            if (root.ValueKind is not JsonValueKind.Object
                || root.TryGetProperty("method", out _)
                || !root.TryGetProperty("id", out var answered)
                || answered.ValueKind is not JsonValueKind.Number
                || !answered.TryGetInt32(out var number)
                || number != id)
            {
                return null;
            }

            if (root.TryGetProperty("error", out var error))
            {
                return new(null, Refusal(error));
            }

            return root.TryGetProperty("result", out var result)
                ? new(result.ValueKind is JsonValueKind.Object && result.TryGetProperty("status", out var status) && status.ValueKind is JsonValueKind.String ? status.GetString() : null, null)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>An error's message on one line, without what it repeats of a file, which has to go while the lines are still apart.</summary>
    private static string Refusal(JsonElement error)
    {
        var message = error.ValueKind is JsonValueKind.Object && error.TryGetProperty("message", out var text) && text.ValueKind is JsonValueKind.String
            ? text.GetString() ?? string.Empty
            : error.GetRawText();

        return string.Join(' ', Redaction.WithoutFileText(message).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>A message cut to a length a sentence can carry.</summary>
    private static string Cut(string line) => line.Length <= 200 ? line : line[..200] + " (cut)";

    /// <summary>One key to write, or to remove when its value is null.</summary>
    /// <param name="Setting">The setting it belongs to.</param>
    /// <param name="KeyPath">The dotted path from the top of the configuration.</param>
    /// <param name="Value">The value as Codex prints it, or null.</param>
    internal sealed record Edit(CodexSetting Setting, string KeyPath, string? Value);

    /// <summary>How one edit was answered.</summary>
    /// <param name="Edit">The edit.</param>
    /// <param name="Written">Whether Codex took it.</param>
    /// <param name="Status">Codex's status word for a write it took: <c>ok</c>, or <c>okOverridden</c> when a layer above the user configuration holds the key.</param>
    /// <param name="Refusal">Codex's message for a write it refused.</param>
    internal sealed record Answer(Edit Edit, bool Written, string? Status, string? Refusal);

    /// <summary>An entry written again in place.</summary>
    /// <param name="Name">The server's name.</param>
    /// <param name="Command">The command.</param>
    /// <param name="Arguments">The arguments.</param>
    /// <param name="Environment">The variables with their values.</param>
    internal sealed record Entry(string Name, string Command, IReadOnlyList<string> Arguments, IReadOnlyList<KeyValuePair<string, string>> Environment);

    /// <summary>How the batch that writes an entry again was answered.</summary>
    /// <param name="Written">Whether Codex took it.</param>
    /// <param name="Refusal">Codex's message for a batch it refused.</param>
    internal sealed record BatchAnswer(bool Written, string? Refusal);

    private sealed record Reply(string? Status, string? Error);
}
