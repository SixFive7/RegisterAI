// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RegisterAI;

/// <summary>
/// One conversation with <c>codex app-server</c>, the JSON-RPC interface Codex's own apps
/// change its configuration through: one JSON message per line, without a
/// <c>jsonrpc</c> member. It initializes, then writes each key with
/// <c>config/value/write</c> and waits for each answer before the next. With an entry to
/// write again, it first reads the entry's table with <c>config/read</c> and writes the
/// entry's command, arguments and variables in one <c>config/batchWrite</c>.
/// </summary>
/// <param name="edits">The keys to write, in order.</param>
/// <param name="entry">The entry to write again in place, or null.</param>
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
/// <c>env</c> table; a batch with one edit Codex refuses writes none of them; and
/// <c>config/read</c> with <c>includeLayers</c> answers the user configuration's own table,
/// as the file holds it, beside the merged view. The three methods are in the
/// app-server's protocol at rust-v0.103.0, rust-v0.123.0, rust-v0.159.0 and
/// rust-v0.179.0-alpha.5.1, read in its source and not run for the older ones.
/// </para>
/// </remarks>
internal sealed class CodexAppServer(IReadOnlyList<CodexAppServer.Edit> edits, CodexAppServer.Entry? entry = null)
{
    private const int Initialize = 0;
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
    /// in the app-server's job, runs on. While a client was given every handle RegisterAI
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

    /// <summary>
    /// The entry's table as the user configuration holds it, read before the entry is
    /// written again: each key with its value as JSON, a table's keys under its own name
    /// with a dot, and the command, arguments and variables left out; null when it was not
    /// read.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>>? Table { get; private set; }

    /// <summary>Why the table was not read, or null.</summary>
    public string? TableUnread { get; private set; }

    /// <summary>Whether the entry's batch was sent.</summary>
    public bool BatchSent { get; private set; }

    /// <summary>How the entry's batch was answered, or null when it was not.</summary>
    public BatchAnswer? Batch { get; private set; }

    /// <summary>Whether Codex took anything of this conversation.</summary>
    public bool WroteAnything => Batch is { Written: true } || Answers.Any(answer => answer.Written);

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
            TableUnread = Failure;
            return;
        }

        var id = Initialize + 1;

        if (entry is not null && !await RewriteAsync(conversation, entry, id, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        id += entry is null ? 0 : 2;

        for (var index = 0; index < edits.Count; index++)
        {
            var edit = edits[index];

            if (!await conversation.SendAsync(Write(id + index, edit), cancellationToken).ConfigureAwait(false))
            {
                Failure = string.Create(CultureInfo.InvariantCulture, $"it closed its input after {index} of {edits.Count} writes");
                return;
            }

            if (await ReplyAsync(conversation, id + index, cancellationToken).ConfigureAwait(false) is not { } reply)
            {
                Failure = string.Create(CultureInfo.InvariantCulture, $"it ended its output after answering {index} of {edits.Count} writes");
                return;
            }

            var refusal = reply.Error is { } error ? Cut(error) : null;

            Answers.Add(new(edit, refusal is null, reply.Status, refusal));
            _transcript.Add($"config/value/write {edit.KeyPath} = {edit.Value ?? "null"}: {refusal ?? reply.Status ?? "answered"}");
        }
    }

    /// <summary>Reads the entry's table, then writes its command, arguments and variables in one batch.</summary>
    /// <returns>Whether the conversation can go on.</returns>
    private async Task<bool> RewriteAsync(IConversation conversation, Entry rewritten, int id, CancellationToken cancellationToken)
    {
        if (!await conversation.SendAsync(Message(id, "config/read", writer => writer.WriteBoolean("includeLayers", true)), cancellationToken).ConfigureAwait(false))
        {
            Failure = "it closed its input before the read";
            TableUnread = Failure;
            return false;
        }

        switch (await ReplyAsync(conversation, id, cancellationToken).ConfigureAwait(false))
        {
            case null:
                Failure = "it ended its output without answering the read";
                TableUnread = Failure;
                return false;

            case { Error: { } refused }:
                TableUnread = "it refused the read: " + Cut(refused);
                _transcript.Add("config/read: " + Cut(refused));
                break;

            case { Result: { } read }:
                (Table, TableUnread) = TableOf(read, rewritten.Name);
                _transcript.Add("config/read: " + (TableUnread ?? "answered"));
                break;
        }

        var keys = $"mcp_servers.{rewritten.Name}.command, mcp_servers.{rewritten.Name}.args, mcp_servers.{rewritten.Name}.env";

        if (!await conversation.SendAsync(BatchWrite(id + 1, rewritten), cancellationToken).ConfigureAwait(false))
        {
            Failure = "it closed its input before the write";
            return false;
        }

        BatchSent = true;

        if (await ReplyAsync(conversation, id + 1, cancellationToken).ConfigureAwait(false) is not { } reply)
        {
            Failure = "it ended its output without answering the write";
            return false;
        }

        // A refusal may repeat what it was sent, the values of the variables included, so
        // they are taken out before it is cut, which could leave half of one behind.
        var refusal = reply.Error is { } error ? Cut(Redaction.Apply(error, rewritten.Environment.Select(pair => pair.Value))) : null;

        Batch = new BatchAnswer(refusal is null, refusal);
        _transcript.Add($"config/batchWrite {keys}: {refusal ?? reply.Status ?? "answered"}");

        return true;
    }

    /// <summary>The batch that writes an entry's command, arguments and variables, each in place of what was there.</summary>
    private static string BatchWrite(int id, Entry rewritten) =>
        Message(id, "config/batchWrite", writer =>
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

    /// <summary>The entry's table in the user configuration's layer of a <c>config/read</c> answer, or why there is none.</summary>
    private static (IReadOnlyList<KeyValuePair<string, string>>? Table, string? Problem) TableOf(JsonElement read, string name)
    {
        if (read.ValueKind is not JsonValueKind.Object || !read.TryGetProperty("layers", out var layers) || layers.ValueKind is not JsonValueKind.Array)
        {
            return (null, "it answered no layers");
        }

        foreach (var layer in layers.EnumerateArray())
        {
            if (layer.ValueKind is not JsonValueKind.Object
                || !layer.TryGetProperty("name", out var layerName)
                || layerName.ValueKind is not JsonValueKind.Object
                || !layerName.TryGetProperty("type", out var type)
                || type.ValueKind is not JsonValueKind.String
                || type.GetString() is not "user")
            {
                continue;
            }

            if (layer.TryGetProperty("config", out var config)
                && config.ValueKind is JsonValueKind.Object
                && config.TryGetProperty("mcp_servers", out var servers)
                && servers.ValueKind is JsonValueKind.Object
                && servers.TryGetProperty(name, out var table)
                && table.ValueKind is JsonValueKind.Object)
            {
                var keys = new List<KeyValuePair<string, string>>();

                Flatten(table, string.Empty, keys);
                return (keys, null);
            }

            return (null, "the user configuration holds no table of that name");
        }

        return (null, "it answered no user configuration");
    }

    private static void Flatten(JsonElement table, string prefix, List<KeyValuePair<string, string>> keys)
    {
        foreach (var property in table.EnumerateObject())
        {
            if (prefix.Length is 0 && property.Name is "command" or "args" or "env")
            {
                continue;
            }

            if (property.Value.ValueKind is JsonValueKind.Object)
            {
                Flatten(property.Value, prefix + property.Name + ".", keys);
            }
            else
            {
                keys.Add(KeyValuePair.Create(prefix + property.Name, property.Value.GetRawText()));
            }
        }
    }

    private static string Write(int id, Edit edit) =>
        Message(id, "config/value/write", writer =>
        {
            writer.WriteString("keyPath", edit.KeyPath);

            if (edit.Value is null)
            {
                writer.WriteNull("value");
            }
            else if (edit.Setting.Kind is SettingKind.Seconds)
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
                return new(null, Refusal(error), null);
            }

            return root.TryGetProperty("result", out var result)
                ? new(result.ValueKind is JsonValueKind.Object && result.TryGetProperty("status", out var status) && status.ValueKind is JsonValueKind.String ? status.GetString() : null, null, result.Clone())
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>An error's message on one line.</summary>
    private static string Refusal(JsonElement error)
    {
        var message = error.ValueKind is JsonValueKind.Object && error.TryGetProperty("message", out var text) && text.ValueKind is JsonValueKind.String
            ? text.GetString() ?? string.Empty
            : error.GetRawText();

        return string.Join(' ', message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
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

    private sealed record Reply(string? Status, string? Error, JsonElement? Result);
}
