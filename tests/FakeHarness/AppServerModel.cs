// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.FakeHarness;

/// <summary>
/// A model of <c>codex app-server</c> as far as RegisterAI talks to it. It answers as codex-cli 0.178.0-alpha.5 did on
/// 2026-12-15. A batch is checked whole before any of it is written, as 0.179.0-alpha.5.1 did on 2026-12-21.
/// </summary>
internal sealed class AppServerModel
{
    /// <summary>The variable that names one of <see cref="Modes"/>.</summary>
    public const string ModeVariable = "FAKEHARNESS_APPSERVER";

    /// <summary>Every way it misbehaves.</summary>
    /// <remarks>
    /// <c>absent</c> is a Codex without the subcommand, which takes the word for a prompt and finds no terminal.
    /// <c>refuse-batch</c> repeats the values of the variables it was sent, which is the most a refusal could give away.
    /// <c>ignore-batch</c> says that it took the batch, and writes nothing.
    /// <c>stuck</c> does not read its input either, so the end of its input does not end the process.
    /// <c>crash-quote-config</c> and <c>refuse-quote-config</c> give a TOML error that quotes the line of a variable in config.toml.
    /// <c>refuse-repeat</c> repeats a variable's value 180 characters into the message, so that a cut can fall inside it.
    /// <c>noisy</c> prints a warning that is not JSON before each answer. In <c>latin1</c> that warning is not UTF-8 either.
    /// <c>warn-stuck</c> writes such a warning to stderr, and then does what <c>stuck</c> does.
    /// </remarks>
    public static IReadOnlyList<string> Modes { get; } =
    [
        "absent", "no-value-write", "no-batch-write", "refuse-batch", "ignore-batch", "crash-after-batch", "silent", "stuck",
        "crash", "crash-quote-config", "refuse-quote-config", "refuse-repeat", "refuse-initialize", "noisy", "latin1", "warn-stuck",
    ];

    /// <summary>The argument that makes the fake harness play the git of the plugin sync.</summary>
    public const string StandInArgument = "--fake-plugin-sync-git";

    /// <summary>JSON as a Rust program writes it, with nothing escaped beyond what JSON needs.</summary>
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _mode;
    private readonly Func<string, string?> _variable;
    private readonly StringBuilder _error = new();
    private bool _initialized;

    private AppServerModel(string home, string mode, Func<string, string?> variable, bool pluginSync)
    {
        Home = home;
        _mode = mode;
        _variable = variable;
        PluginSync = pluginSync;
    }

    /// <summary>How long the git of the plugin sync holds the handles it inherited. It is longer than <c>Tool.Budget</c>, so a run that waits for it fails.</summary>
    public static TimeSpan PluginSyncHold { get; } = TimeSpan.FromMinutes(2);

    /// <summary>Whether it started the plugin sync. The git of the real one still ran 45 s after the app-server, in 4 of 4 starts of codex-cli 0.178.0-alpha.5 on 2026-12-15.</summary>
    public bool PluginSync { get; }

    /// <summary>A few of each kind of file that a start leaves in the home. The real one left 73 or 74 at codex-cli 0.179.0-alpha.5.1 on 2026-12-21.</summary>
    public static IReadOnlyList<string> Residue { get; } =
    [
        "installation_id",
        "logs_2.sqlite",
        "logs_2.sqlite-shm",
        "logs_2.sqlite-wal",
        "state_5.sqlite",
        Path.Combine(".sandbox", "sandbox.2026-12-21.log"),
        Path.Combine("skills", ".system", ".codex-system-skills.marker"),
        Path.Combine("skills", ".system", "imagegen", "SKILL.md"),
        Path.Combine("skills", ".system", "imagegen", "scripts", "image_gen.py"),
    ];

    public bool Ended { get; private set; }

    public string Home { get; }

    public int ExitCode { get; private set; }

    /// <summary>What it wrote to stderr.</summary>
    public string Error => _error.ToString();

    public bool Silent => _mode is "silent" or "stuck" or "warn-stuck";

    public bool Stuck => _mode is "stuck" or "warn-stuck";

    /// <summary>What it writes to stderr first, in Latin-1.</summary>
    public string? Warning => _mode is "warn-stuck" ? "WARN codex_core::config: unknown feature key in config: caf\u00E9\n" : null;

    public bool Latin1 => _mode is "latin1";

    /// <summary>Starts it, or returns null and gives what it printed in <paramref name="refused"/>.</summary>
    public static AppServerModel? Start(IReadOnlyList<string> arguments, Func<string, string?> variable, out ModelOutcome? refused)
    {
        var mode = variable(ModeVariable) ?? string.Empty;

        if (mode is not "" && !Modes.Contains(mode))
        {
            throw new InvalidOperationException($"'{mode}' is not one of the fake app-server's modes.");
        }

        if (mode is "absent")
        {
            refused = new ModelOutcome(1, string.Empty, "Error: stdin is not a terminal\n");
            return null;
        }

        if (CodexModel.OpenHome(variable) is not { } home)
        {
            refused = CodexModel.HomeRefused(variable);
            return null;
        }

        refused = null;

        foreach (var file in Residue)
        {
            var path = Path.Combine(home, file);

            _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            if (!File.Exists(path))
            {
                File.WriteAllText(path, "left by the fake app-server\n");
            }
        }

        var pluginSync = !CodexModel.Overrides(arguments).Overrides.Contains(("features.plugins", "false"));

        if (pluginSync)
        {
            var lockFile = Path.Combine(Directory.CreateDirectory(Path.Combine(home, ".tmp")).FullName, "plugins.sync.lock");
            File.WriteAllText(lockFile, string.Empty);
        }

        return new AppServerModel(home, mode, variable, pluginSync);
    }

    public static bool IsAppServer(string executable, IReadOnlyList<string> arguments) =>
        Path.GetFileNameWithoutExtension(executable).Equals("codex", StringComparison.OrdinalIgnoreCase)
        && CodexModel.Overrides(arguments).Command is ["app-server", ..];

    public IReadOnlyList<string> Answer(string line)
    {
        var answer = Answered(line);

        return answer.Length is 0 ? answer : _mode switch
        {
            "noisy" => ["WARN codex_core::config: unknown feature key in config: plugins", .. answer],
            "latin1" => ["WARN codex_core::config: unknown feature key in config: caf\u00E9", .. answer],
            _ => answer,
        };
    }

    /// <summary>The answer before <c>noisy</c> or <c>latin1</c> puts a line in front of it.</summary>
    private string[] Answered(string line)
    {
        if (Ended || Silent)
        {
            return [];
        }

        JsonObject message;

        try
        {
            message = JsonNode.Parse(line) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            _ = _error.Append("failed to parse a message: ").Append(line).Append('\n');
            return [];
        }

        var method = message["method"]?.GetValue<string>() ?? string.Empty;

        // A notification, such as initialized, gets no answer.
        if (message["id"] is not { } id)
        {
            return [];
        }

        if (method is "initialize" && _mode is "refuse-initialize")
        {
            _ = _error.Append("The client was refused.\n");

            return [Refusal(id, "This client is not supported.", null)];
        }

        if (method is "initialize")
        {
            _initialized = true;

            return
            [
                "{\"method\":\"remoteControl/status/changed\",\"params\":{\"status\":\"disabled\"}}",
                Result(id, new JsonObject
                {
                    ["userAgent"] = "fake/0.999.0",
                    ["codexHome"] = Home,
                    ["platformFamily"] = "windows",
                    ["platformOs"] = "windows",
                }),
            ];
        }

        if (!_initialized)
        {
            return [Refusal(id, "Not initialized", null)];
        }

        var known = method switch
        {
            "config/value/write" => _mode is not "no-value-write",
            "config/batchWrite" => _mode is not "no-batch-write",
            _ => false,
        };

        if (!known)
        {
            return [Refusal(id, $"Invalid request: unknown variant `{method}`, expected one of `initialize`, `thread/start`, `config/read`", null)];
        }

        if (_mode is "crash")
        {
            return Crash("thread 'main' panicked at app-server/src/config.rs:1:1:\nthe fake app-server was told to crash\n");
        }

        if (_mode is "crash-quote-config")
        {
            return Crash(VariableQuoted());
        }

        if (_mode is "refuse-quote-config")
        {
            return [Refusal(id, VariableQuoted(), "configValidationError")];
        }

        if (_mode is "refuse-repeat")
        {
            return [Refusal(id, $"Invalid configuration: {new string('.', 157)}{CodexModel.LoadServers(Home).Last().Value!["env"]!.AsObject().Last().Value}", "configValidationError")];
        }

        var parameters = message["params"] as JsonObject ?? [];
        var answered = method is "config/batchWrite" ? Batch(id, parameters) : Write(id, parameters);

        return answered is null ? [] : [answered];
    }

    /// <summary>A TOML error as Codex writes it, which quotes the line of the last server's last variable. A text with a backslash stands in single quotes there.</summary>
    private string VariableQuoted()
    {
        var (key, value) = CodexModel.LoadServers(Home).Last().Value!["env"]!.AsObject().Last();
        var quote = value!.GetValue<string>().Contains('\\', StringComparison.Ordinal) ? '\'' : '"';

        return $"TOML parse error at line 4, column 1\n  |\n4 | {key} = {quote}{value}{quote}\n  | ^\n";
    }

    public void EndOfInput() => Ended = true;

    /// <summary>Ends as a Rust program that panics, without an answer.</summary>
    private string[] Crash(string said)
    {
        Ended = true;
        ExitCode = 101;
        _ = _error.Append(said);

        return [];
    }

    private string Write(JsonNode id, JsonObject parameters)
    {
        var servers = CodexModel.LoadServers(Home);

        if (Check(servers, parameters) is { } refused)
        {
            return Refusal(id, refused, "configValidationError");
        }

        var key = Apply(servers, parameters);

        CodexModel.SaveServers(Home, servers);

        return Result(id, Written(servers, CodexModel.Managed(_variable).ContainsKey(key)));
    }

    /// <summary>Writes all edits, or none when one is refused. Null means that it crashed before it answered.</summary>
    private string? Batch(JsonNode id, JsonObject parameters)
    {
        var servers = CodexModel.LoadServers(Home);
        var edits = (parameters["edits"] as JsonArray ?? []).Select(edit => edit as JsonObject ?? []).ToList();

        // The values come first, so that a cut leaves them in, and are escaped as in Codex's own messages.
        if (_mode is "refuse-batch")
        {
            var values = edits.Select(edit => edit["value"]).Where(value => value is JsonObject).Select(value => value!.ToJsonString(Relaxed));

            return Refusal(id, "Invalid configuration: the fake app-server was told to refuse " + string.Join(", ", values), "configValidationError");
        }

        if (_mode is "ignore-batch")
        {
            return Result(id, Written(servers, managed: false));
        }

        foreach (var edit in edits)
        {
            if (Check(servers, edit) is { } refused)
            {
                return Refusal(id, refused, "configValidationError");
            }
        }

        var managed = false;

        foreach (var edit in edits)
        {
            managed |= CodexModel.Managed(_variable).ContainsKey(Apply(servers, edit));
        }

        CodexModel.SaveServers(Home, servers);

        if (_mode is "crash-after-batch")
        {
            _ = Crash("thread 'main' panicked at app-server/src/config.rs:1:1:\nthe fake app-server was told to crash after the batch\n");

            return null;
        }

        return Result(id, Written(servers, managed));
    }

    /// <summary>Why an edit is refused, in Codex's words, or null when it is taken.</summary>
    private string? Check(JsonObject servers, JsonObject edit)
    {
        var keyPath = edit["keyPath"]?.GetValue<string>() ?? string.Empty;
        var value = edit["value"];

        if (keyPath.Split('.') is not ["mcp_servers", var name, var key])
        {
            return $"The fake app-server writes mcp_servers.<name>.<key> only, not '{keyPath}'.";
        }

        if (servers[name] is not JsonObject)
        {
            return $"Invalid configuration: invalid transport\nin `mcp_servers.{name}`\n";
        }

        return value is not null && !CodexModel.Lacks(_variable).Contains(key) && Invalid(key, value) is { } invalid
            ? $"Invalid configuration: {invalid}\nin `mcp_servers.{name}.{key}`\n"
            : null;
    }

    /// <summary>Writes one edit, and returns its key.</summary>
    private static string Apply(JsonObject servers, JsonObject edit)
    {
        var path = edit["keyPath"]!.GetValue<string>().Split('.');
        var server = servers[path[1]]!.AsObject();
        var value = edit["value"];

        if (value is null)
        {
            _ = server.Remove(path[2]);
        }
        else
        {
            server[path[2]] = value.DeepClone();
        }

        return path[2];
    }

    private JsonObject Written(JsonObject servers, bool managed) => new()
    {
        ["status"] = managed ? "okOverridden" : "ok",
        ["version"] = Version(servers),
        ["filePath"] = Path.Combine(Home, CodexModel.StateFile),
        ["overriddenMetadata"] = managed ? new JsonObject { ["message"] = "Managed configuration sets this key." } : null,
    };

    private static string Version(JsonObject servers) =>
        "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(servers.ToJsonString())));

    /// <summary>Why a key does not take a value, in Codex's words, or null when it does.</summary>
    private static string? Invalid(string key, JsonNode value) => key switch
    {
        "default_tools_approval_mode" => value.GetValueKind() is JsonValueKind.String && value.GetValue<string>() is "auto" or "prompt" or "writes" or "approve"
            ? null
            : $"unknown variant `{Text(value)}`, expected one of `auto`, `prompt`, `writes`, `approve`",
        "startup_timeout_sec" or "tool_timeout_sec" => value.GetValueKind() is not JsonValueKind.Number
            ? $"invalid type: {Text(value)}, expected f64"
            : value.GetValue<double>() < 0 ? "cannot convert float seconds to Duration: value is negative" : null,
        "startup_timeout_ms" => value.GetValueKind() is JsonValueKind.Number ? null : $"invalid type: {Text(value)}, expected u64",
        "enabled" => value.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? null : $"invalid type: {Text(value)}, expected a boolean",
        "command" => value.GetValueKind() is JsonValueKind.String ? null : $"invalid type: {Text(value)}, expected a string",
        "args" => value is JsonArray array
            ? array.FirstOrDefault(item => item?.GetValueKind() is not JsonValueKind.String) is { } item ? $"invalid type: {Text(item)}, expected a string" : null
            : $"invalid type: {Text(value)}, expected a sequence",
        "env" => value is JsonObject table
            ? table.FirstOrDefault(pair => pair.Value?.GetValueKind() is not JsonValueKind.String) is { Value: { } other } ? $"invalid type: {Text(other)}, expected a string" : null
            : $"invalid type: {Text(value)}, expected a map",
        _ => null,
    };

    private static string Text(JsonNode value) =>
        value.GetValueKind() is JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();

    private static string Result(JsonNode id, JsonObject result) =>
        new JsonObject { ["id"] = id.DeepClone(), ["result"] = result }.ToJsonString();

    private static string Refusal(JsonNode id, string message, string? code) =>
        new JsonObject
        {
            ["error"] = new JsonObject
            {
                ["code"] = -32600,
                ["data"] = code is null ? null : new JsonObject { ["config_write_error_code"] = code },
                ["message"] = message,
            },
            ["id"] = id.DeepClone(),
        }.ToJsonString();
}
