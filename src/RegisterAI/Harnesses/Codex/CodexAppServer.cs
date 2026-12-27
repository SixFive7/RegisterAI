// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.Harnesses.Codex;

/// <summary>
/// The exchange with 'codex app-server': one JSON message a line, each answered before the next is sent.
/// Codex drops what it has not read when its input closes. See docs/harnesses/codex.md.
/// </summary>
internal sealed class CodexAppServer(Func<string, string> redact, IReadOnlyList<CodexAppServer.Edit> edits, Request? entry = null)
{
    private const int Initialize = 0;
    private const int FirstWrite = 1;
    private readonly List<string> _transcript = [];

    /// <summary>Without plugins, because the git that Codex starts to fetch them can keep the output open.</summary>
    public static IReadOnlyList<string> Arguments { get; } = ["-c", "features.plugins=false", "app-server"];

    public List<(Edit Edit, Reply Reply)> Answers { get; } = [];

    public string? Failure { get; private set; }

    /// <summary>The entry was sent. Without an answer it can still have been written.</summary>
    public bool BatchSent { get; private set; }

    public Reply? Batch { get; private set; }

    /// <summary>What was asked and answered, for the report, without the values of variables.</summary>
    public IReadOnlyList<string> Transcript => _transcript;

    /// <summary>The write of a setting, and one for each older key that Codex would otherwise fall back on.</summary>
    public static IEnumerable<Edit> EditsFor(string name, CodexSetting setting, string? value)
    {
        yield return new(setting, $"mcp_servers.{name}.{setting.Key}", value);

        foreach (var alias in setting.Aliases)
        {
            yield return new(setting, $"mcp_servers.{name}.{alias}", null);
        }
    }

    public async Task TalkAsync(IConversation conversation, CancellationToken cancellationToken)
    {
        var hello = Message(Initialize, "initialize", new JsonObject
        {
            ["clientInfo"] = new JsonObject
            {
                ["name"] = Vocabulary.Tool,
                ["title"] = null,
                ["version"] = ToolVersion.Text,
            },
        });

        if (!await conversation.SendAsync(hello, cancellationToken))
        {
            Failure = "it closed its input before initialize";
            return;
        }

        switch (await ReplyAsync(conversation, Initialize, cancellationToken))
        {
            case null:
                Failure = "it ended its output without answering initialize";
                return;

            case { Error: { } refused }:
                Failure = "it refused initialize: " + refused.TrimEnd('.');
                return;
        }

        if (!await conversation.SendAsync("{\"method\":\"initialized\"}", cancellationToken))
        {
            Failure = "it closed its input after initialize";
            return;
        }

        if (entry is not null)
        {
            await RewriteAsync(conversation, entry, cancellationToken);
            return;
        }

        for (var index = 0; index < edits.Count; index++)
        {
            var edit = edits[index];

            if (!await conversation.SendAsync(Write(FirstWrite + index, edit), cancellationToken))
            {
                Failure = string.Create(CultureInfo.InvariantCulture, $"it closed its input after {index} of {edits.Count} writes");
                return;
            }

            if (await ReplyAsync(conversation, FirstWrite + index, cancellationToken) is not { } reply)
            {
                Failure = string.Create(CultureInfo.InvariantCulture, $"it ended its output after answering {index} of {edits.Count} writes");
                return;
            }

            Answers.Add((edit, reply));
            _transcript.Add($"config/value/write {edit.KeyPath} = {edit.Value ?? "null"}: {reply.Error ?? reply.Status ?? "answered"}");
        }
    }

    /// <summary>Writes the command, the arguments and the variables in one step. Every other key of the entry stays, and every comment outside those three.</summary>
    private async Task RewriteAsync(IConversation conversation, Request rewritten, CancellationToken cancellationToken)
    {
        if (!await conversation.SendAsync(BatchWrite(rewritten), cancellationToken))
        {
            Failure = "it closed its input before the write";
            return;
        }

        BatchSent = true;

        if (await ReplyAsync(conversation, FirstWrite, cancellationToken) is not { } reply)
        {
            Failure = "it ended its output without answering the write";
            return;
        }

        Batch = reply;
        _transcript.Add($"config/batchWrite mcp_servers.{rewritten.Name}.command, mcp_servers.{rewritten.Name}.args, mcp_servers.{rewritten.Name}.env: {reply.Error ?? reply.Status ?? "answered"}");
    }

    private static string BatchWrite(Request rewritten)
    {
        var table = $"mcp_servers.{rewritten.Name}";
        var arguments = new JsonArray([.. rewritten.Arguments.Select(argument => (JsonNode)argument)]);
        var environment = new JsonObject();

        foreach (var (name, value) in rewritten.Environment)
        {
            environment[name] = value;
        }

        return Message(FirstWrite, "config/batchWrite", new JsonObject
        {
            ["edits"] = new JsonArray(
                Replace(table + ".command", rewritten.Command),
                Replace(table + ".args", arguments),
                Replace(table + ".env", environment.Count is 0 ? null : environment)),
        });
    }

    private static string Write(int id, Edit edit)
    {
        JsonNode? value = edit.Value;

        if (edit.Setting.Limit is not null && edit.Value is not null)
        {
            value = EntrySettings.Number(edit.Value) ?? 0;
        }

        return Message(id, "config/value/write", Replace(edit.KeyPath, value));
    }

    private static JsonObject Replace(string keyPath, JsonNode? value) => new()
    {
        ["keyPath"] = keyPath,
        ["value"] = value,
        ["mergeStrategy"] = "replace",
    };

    private static string Message(int id, string method, JsonObject parameters) =>
        new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters }.ToJsonString();

    /// <summary>The answer to this request. Whatever else Codex sends is passed over.</summary>
    private async Task<Reply?> ReplyAsync(IConversation conversation, int id, CancellationToken cancellationToken)
    {
        while (await conversation.ReceiveAsync(cancellationToken) is { } line)
        {
            if (Parse(line, id) is { } reply)
            {
                return reply;
            }
        }

        return null;
    }

    private Reply? Parse(string line, int id)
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
                ? new(result.ValueKind is JsonValueKind.Object ? Entries.Text(result, "status") : null, null)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Codex's message in one line. Redacted before it is joined and cut, so that no part of a value is left.</summary>
    private string Refusal(JsonElement error)
    {
        var message = error.ValueKind is JsonValueKind.Object && Entries.Text(error, "message") is { } text
            ? text
            : error.GetRawText();

        var line = string.Join(' ', redact(message).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        return line.Length <= 200 ? line : line[..200] + " (cut)";
    }

    /// <summary>A null value deletes the key.</summary>
    internal sealed record Edit(CodexSetting Setting, string KeyPath, string? Value);

    internal sealed record Reply(string? Status, string? Error);
}
