// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.FakeClient;

/// <summary>
/// A model of <c>codex app-server</c> as far as RegisterAI talks to it: one JSON message
/// per line without a <c>jsonrpc</c> member, <c>initialize</c> first, then
/// <c>config/value/write</c>, <c>config/batchWrite</c> and <c>config/read</c> on the
/// servers the Codex model of <see cref="ClientModel"/> keeps. It answers the way
/// codex-cli 0.178.0-alpha.5 does, measured 2026-12-15: a request before
/// <c>initialize</c> is refused with <c>Not initialized</c>, a write into a server that
/// does not exist or of a value the key does not take is refused with code -32600 and
/// leaves the servers as they were, a value of null removes the key, and a method it
/// does not have is answered with code -32600 and the words <c>unknown variant</c>. A
/// batch is checked whole before any of it is written, so one edit it refuses leaves the
/// file as it was, as codex-cli 0.179.0-alpha.5.1 does, measured 2026-12-21; and with
/// <c>includeLayers</c>, <c>config/read</c> answers each layer's own table, the user's as
/// the file holds it.
/// </summary>
/// <remarks>
/// <para>
/// <c>FAKECLIENT_APPSERVER</c> makes it misbehave: <c>absent</c> exits at once the way a
/// Codex without the subcommand does, taking the word for a prompt and finding no
/// terminal; <c>no-value-write</c> does not have <c>config/value/write</c>, and
/// <c>no-batch-write</c> does not have <c>config/batchWrite</c>; <c>refuse-batch</c>
/// refuses every batch with a message that repeats the variables it was sent, with their
/// values, the most a refusal could echo of what it was sent; <c>ignore-batch</c> answers a batch as taken and writes
/// none of it; <c>crash-after-batch</c> writes a batch and exits 101 before it answers; <c>silent</c> never answers; <c>stuck</c> does not even
/// read its input, so the end of it does not end the process; <c>crash</c> answers
/// <c>initialize</c> and a read, and exits 101 at the first write; <c>crash-quote-config</c> does
/// the same with the error a TOML parse error prints, quoting the last line of its config.toml, which
/// for an entry with variables holds one of their values; <c>noisy</c> prints a line that is not JSON before each answer, the
/// way a warning written to its output would arrive; <c>latin1</c> does what <c>noisy</c>
/// does with a letter beyond ASCII in the warning, and writes its output in Latin-1, so
/// that the warning is not UTF-8; <c>warn-stuck</c> writes such a warning to stderr, in
/// Latin-1, and then does what <c>stuck</c> does; <c>hold</c> keeps one of the files it
/// leaves in its home open until <see cref="Release"/>, which only a model in the test's
/// own process can be asked to do.
/// </para>
/// <para>
/// At its start it leaves what the real one leaves in its home, measured 2026-12-21 at
/// codex-cli 0.179.0-alpha.5.1 in fresh scratch homes: its state databases with their
/// <c>-shm</c> and <c>-wal</c> files, an installation id, a sandbox log and the system
/// skills, 73 or 74 files in a tree four folders deep, which stay after it exits.
/// </para>
/// <para>
/// Unless it is started with <c>-c features.plugins=false</c>, it syncs Codex's curated
/// plugins at its start, the way the real one does: it takes the sync's lock under
/// <c>.tmp</c> in the home, and the fake client's process starts a stand-in for the git
/// the real sync starts, which inherits the app-server's handles and holds them for
/// <see cref="PluginSyncHold"/> after the app-server is gone. Measured at codex-cli
/// 0.178.0-alpha.5 on 2026-12-15: in each of 4 starts without the override that git was
/// still running 45 s after the app-server exited.
/// </para>
/// </remarks>
internal sealed class AppServerModel
{
    /// <summary>The variable that makes it misbehave.</summary>
    public const string ModeVariable = "FAKECLIENT_APPSERVER";

    /// <summary>
    /// The variable naming a folder where each start writes what its home held before it
    /// wrote anything there: <c>&lt;n&gt;.listing</c>, every entry of the home with its path
    /// in the home, one a line, and <c>&lt;n&gt;.config.toml</c>, a copy of its config.toml.
    /// </summary>
    public const string HomesVariable = "FAKECLIENT_APPSERVER_HOMES";

    /// <summary>The argument the fake client's process starts its stand-in for the plugin sync's git with.</summary>
    public const string StandInArgument = "--fake-plugin-sync-git";

    private static readonly List<FileStream> Held = [];

    /// <summary>JSON written the way a Rust program writes it, with nothing escaped beyond what JSON needs.</summary>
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

    /// <summary>
    /// How long the stand-in for the plugin sync's git holds the handles it inherited:
    /// longer than the suite gives one run of the tool, so a run it holds open fails on
    /// that budget, and it ends by itself after that.
    /// </summary>
    public static TimeSpan PluginSyncHold { get; } = TimeSpan.FromMinutes(2);

    /// <summary>Whether it started the plugin sync, which it does unless plugins are switched off for it.</summary>
    public bool PluginSync { get; }

    /// <summary>The files a start leaves in the home, as paths inside it: a few of each kind the real one leaves.</summary>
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

    /// <summary>Closes the files a model started with <c>hold</c> kept open.</summary>
    public static void Release()
    {
        lock (Held)
        {
            foreach (var stream in Held)
            {
                stream.Dispose();
            }

            Held.Clear();
        }
    }

    /// <summary>Whether it has closed its output and exited.</summary>
    public bool Ended { get; private set; }

    /// <summary>The Codex home it runs in.</summary>
    public string Home { get; }

    /// <summary>Its exit code once its input ends or it ends by itself.</summary>
    public int ExitCode { get; private set; }

    /// <summary>What it wrote to stderr.</summary>
    public string Error => _error.ToString();

    /// <summary>Whether it never answers.</summary>
    public bool Silent => _mode is "silent" or "stuck" or "warn-stuck";

    /// <summary>Whether it does not read its input either, so only something that ends the process ends it.</summary>
    public bool Stuck => _mode is "stuck" or "warn-stuck";

    /// <summary>The warning it writes to stderr first, in Latin-1, or null.</summary>
    public string? Warning => _mode is "warn-stuck" ? "WARN codex_core::config: unknown feature key in config: caf\u00E9\n" : null;

    /// <summary>Whether it writes its output in Latin-1.</summary>
    public bool Latin1 => _mode is "latin1";

    /// <summary>
    /// Starts it for one invocation, or returns what the invocation printed and exited
    /// with when it does not start.
    /// </summary>
    /// <param name="executable">The executable's file name.</param>
    /// <param name="arguments">The argument vector.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <param name="refused">What it printed and exited with, when it did not start.</param>
    /// <returns>The app-server, or null.</returns>
    public static AppServerModel? Start(string executable, IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable, out ModelOutcome? refused)
    {
        ArgumentNullException.ThrowIfNull(variable);

        ClientModel.Log(executable, arguments, workingDirectory, variable);

        var mode = variable(ModeVariable) ?? string.Empty;

        if (mode is "absent")
        {
            refused = new ModelOutcome(1, string.Empty, "Error: stdin is not a terminal\n");
            return null;
        }

        // Before the model's own files go into the home, which opening it does.
        if (variable(HomesVariable) is { Length: > 0 } homes && variable("CODEX_HOME") is { } given && Directory.Exists(given))
        {
            Record(given, homes);
        }

        if (ClientModel.OpenHome(variable) is not { } home)
        {
            refused = ClientModel.HomeRefused(variable);
            return null;
        }

        try
        {
            _ = ClientModel.LoadServers(home);
        }
        catch (FormatException failure)
        {
            refused = ClientModel.LoadRefused(home, failure);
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

        if (mode is "hold")
        {
            lock (Held)
            {
                Held.Add(new FileStream(Path.Combine(home, Residue[1]), FileMode.Open, FileAccess.ReadWrite, FileShare.None));
            }
        }

        var pluginSync = !ClientModel.Overrides(arguments).Overrides.Contains(("features.plugins", "false"));

        if (pluginSync)
        {
            var lockFile = Path.Combine(Directory.CreateDirectory(Path.Combine(home, ".tmp")).FullName, "plugins.sync.lock");
            File.WriteAllText(lockFile, string.Empty);
        }

        return new AppServerModel(home, mode, variable, pluginSync);
    }

    /// <summary>Writes what a home holds, as <see cref="HomesVariable"/> says.</summary>
    private static void Record(string home, string homes)
    {
        var index = Directory.CreateDirectory(homes).EnumerateFiles("*.listing").Count();
        var entries = Directory.EnumerateFileSystemEntries(home, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(home, path))
            .Order(StringComparer.Ordinal);

        File.WriteAllLines(Path.Combine(homes, string.Create(CultureInfo.InvariantCulture, $"{index}.listing")), entries);

        var config = Path.Combine(home, ClientModel.CodexStateFile);

        if (File.Exists(config))
        {
            File.Copy(config, Path.Combine(homes, string.Create(CultureInfo.InvariantCulture, $"{index}.config.toml")));
        }
    }

    /// <summary>Whether an invocation of the Codex dialect starts the app-server.</summary>
    /// <param name="executable">The executable's file name.</param>
    /// <param name="arguments">The argument vector.</param>
    /// <returns>Whether it does.</returns>
    public static bool IsAppServer(string executable, IReadOnlyList<string> arguments) =>
        Path.GetFileNameWithoutExtension(executable).Equals("codex", StringComparison.OrdinalIgnoreCase)
        && ClientModel.Overrides(arguments).Command is ["app-server", ..];

    /// <summary>The lines it writes in answer to one line of input.</summary>
    /// <param name="line">The line, without its line feed.</param>
    /// <returns>The lines, each without its line feed.</returns>
    public IReadOnlyList<string> Answer(string line)
    {
        var answer = Answered(line);

        return answer.Count is 0 ? answer : _mode switch
        {
            "noisy" => ["WARN codex_core::config: unknown feature key in config: plugins", .. answer],
            "latin1" => ["WARN codex_core::config: unknown feature key in config: caf\u00E9", .. answer],
            _ => answer,
        };
    }

    /// <summary>Its answer to one line of input, before <c>noisy</c> or <c>latin1</c> adds to it.</summary>
    private IReadOnlyList<string> Answered(string line)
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
            "config/read" => true,
            _ => false,
        };

        if (!known)
        {
            return [Refusal(id, $"Invalid request: unknown variant `{method}`, expected one of `initialize`, `thread/start`, `config/read`", null)];
        }

        if (_mode is "crash" && method is not "config/read")
        {
            Ended = true;
            ExitCode = 101;
            _ = _error.Append("thread 'main' panicked at app-server/src/config.rs:1:1:\nthe fake app-server was told to crash\n");

            return [];
        }

        // The file's last line, which for an entry with variables holds one of their values,
        // quoted the way a TOML parse error quotes the line it stopped at.
        if (_mode is "crash-quote-config" && method is not "config/read")
        {
            var file = Path.Combine(Home, ClientModel.CodexStateFile);
            var lines = File.Exists(file) ? File.ReadAllLines(file).Where(line => line.Length > 0).ToArray() : [];

            Ended = true;
            ExitCode = 101;
            _ = _error.Append($"TOML parse error at line {lines.Length}, column 1\n  |\n{lines.Length} | {lines.LastOrDefault()}\n  | ^\n");

            return [];
        }

        var parameters = message["params"] as JsonObject ?? [];
        var answered = method switch
        {
            "config/read" => Read(id),
            "config/batchWrite" => Batch(id, parameters),
            _ => Write(id, parameters),
        };

        // A batch it wrote and then crashed on has no answer.
        return answered is null ? [] : [answered];
    }

    /// <summary>Its input has ended: it exits.</summary>
    public void EndOfInput() => Ended = true;

    private string Write(JsonNode id, JsonObject parameters)
    {
        var servers = ClientModel.LoadServers(Home);

        if (Check(servers, parameters) is { } refused)
        {
            return Refusal(id, refused, "configValidationError");
        }

        var key = Apply(servers, parameters);

        ClientModel.SaveServers(Home, servers);

        return Result(id, Written(servers, ClientModel.Managed(_variable).ContainsKey(key)));
    }

    /// <summary>Writes every edit of a batch, or none of them when one is refused; null when it crashed before it answered.</summary>
    private string? Batch(JsonNode id, JsonObject parameters)
    {
        var servers = ClientModel.LoadServers(Home);
        var edits = (parameters["edits"] as JsonArray ?? []).Select(edit => edit as JsonObject ?? []).ToList();

        // The values it was sent first, so that a cut does not take them away, escaped the
        // way Codex's own messages quote a string: a backslash before each double quote and
        // each backslash, and nothing else.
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
            managed |= ClientModel.Managed(_variable).ContainsKey(Apply(servers, edit));
        }

        ClientModel.SaveServers(Home, servers);

        if (_mode is "crash-after-batch")
        {
            Ended = true;
            ExitCode = 101;
            _ = _error.Append("thread 'main' panicked at app-server/src/config.rs:1:1:\nthe fake app-server was told to crash after the batch\n");

            return null;
        }

        return Result(id, Written(servers, managed));
    }

    /// <summary>
    /// What the configuration holds: the merged view, and with it the layers, of which the
    /// user's is the file as it is, without a key the model keeps as null.
    /// </summary>
    private string Read(JsonNode id)
    {
        var servers = ClientModel.LoadServers(Home);
        var file = new JsonObject();

        foreach (var (name, server) in servers)
        {
            file[name] = server is JsonObject table
                ? new JsonObject([.. table.Where(pair => pair.Value is not null).Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value!.DeepClone()))])
                : server?.DeepClone();
        }

        return Result(id, new JsonObject
        {
            ["config"] = new JsonObject { ["mcp_servers"] = file.DeepClone() },
            ["origins"] = new JsonObject(),
            ["layers"] = new JsonArray(
                new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "sessionFlags" },
                    ["version"] = "sha256:0",
                    ["config"] = new JsonObject { ["features"] = new JsonObject { ["plugins"] = false } },
                    ["disabledReason"] = null,
                },
                new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "user", ["file"] = Path.Combine(Home, ClientModel.CodexStateFile), ["profile"] = null },
                    ["version"] = Version(servers),
                    ["config"] = new JsonObject { ["mcp_servers"] = file },
                    ["disabledReason"] = null,
                }),
        });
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

        return value is not null && !ClientModel.Lacks(_variable).Contains(key) && Invalid(key, value) is { } invalid
            ? $"Invalid configuration: {invalid}\nin `mcp_servers.{name}.{key}`\n"
            : null;
    }

    /// <summary>Writes one edit that was checked, and returns its key.</summary>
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
        ["filePath"] = Path.Combine(Home, ClientModel.CodexStateFile),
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
