// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.FakeClient;

/// <summary>What one invocation of a client printed and exited with.</summary>
/// <param name="ExitCode">The exit code.</param>
/// <param name="Output">What it wrote to stdout.</param>
/// <param name="Error">What it wrote to stderr.</param>
/// <param name="SleepMilliseconds">How long the process waits before exiting, to provoke a timeout.</param>
/// <param name="ReadsInput">Whether the process reads its input to the end before it answers, and exits <see cref="ClientModel.InputHeldSomething"/> when that held anything.</param>
/// <param name="Latin1">Whether it writes both streams in Latin-1, the way a program that writes in a code page of its own would, so that a letter beyond ASCII is not UTF-8.</param>
/// <param name="OutputBytes">Bytes it writes to stdout as they are, in hex, in place of <paramref name="Output"/>; each <c>|</c> sends what came before it and waits <see cref="ClientModel.BytesPause"/>.</param>
/// <param name="ErrorBytes">The same for stderr, in place of <paramref name="Error"/>.</param>
internal sealed record ModelOutcome(int ExitCode, string Output, string Error, int SleepMilliseconds = 0, bool ReadsInput = false, bool Latin1 = false, string? OutputBytes = null, string? ErrorBytes = null);

/// <summary>
/// A model of the two clients' MCP commands, close enough to the real ones that the
/// tool cannot tell them apart by what it asks: Claude Code's <c>mcp add</c> and
/// <c>mcp remove</c> edit the same JSON files the real client edits, and Codex's
/// <c>mcp add</c>, <c>remove</c>, <c>list --json</c>, <c>get</c> and <c>get --json</c>
/// keep their state in a file of the model's own, which <see cref="AppServerModel"/>
/// writes as <c>codex app-server</c>.
/// </summary>
/// <remarks>
/// <para>
/// The dialect is chosen by the executable's file name, <c>claude.exe</c> or
/// <c>codex.exe</c>, so one build serves both.
/// </para>
/// <para>
/// Variables steer it. <c>FAKECLIENT_SCRIPT</c> names a JSON file of rules,
/// <c>{"rules":[{"args":["mcp","list"],"exitCode":1,"stdout":"","stderr":"","sleepMs":0,"readsInput":false,"latin1":false,"stdoutBytes":null,"stderrBytes":null}]}</c>;
/// the first rule whose <c>args</c> begin the argument vector answers in place of the
/// model. <c>FAKECLIENT_LOG</c> names a file that gets one JSON line per invocation.
/// <c>FAKECLIENT_LOOK</c> names a file that gets each process's <see cref="FirstLook"/>,
/// and <c>FAKECLIENT_STARTS</c> asks for a <see cref="StandIn"/>.
/// <c>FAKECLIENT_CODEX_LACKS</c> names, comma-separated, the Codex keys the modelled
/// version does not know: it stores them and never prints them, as Codex 0.103 and
/// older do with <c>default_tools_approval_mode</c>. <c>FAKECLIENT_CODEX_MANAGED</c>
/// holds, comma-separated, <c>key=value</c> pairs that a layer above the user
/// configuration sets for every server. <c>FAKECLIENT_APPSERVER</c> is read by
/// <see cref="AppServerModel"/>.
/// </para>
/// </remarks>
internal static class ClientModel
{
    /// <summary>The variable naming the rules file.</summary>
    public const string ScriptVariable = "FAKECLIENT_SCRIPT";

    /// <summary>The variable naming the invocation log.</summary>
    public const string LogVariable = "FAKECLIENT_LOG";

    /// <summary>The variable naming the Codex keys the modelled version does not know.</summary>
    public const string LacksVariable = "FAKECLIENT_CODEX_LACKS";

    /// <summary>The variable holding the keys a layer above the user configuration sets.</summary>
    public const string ManagedVariable = "FAKECLIENT_CODEX_MANAGED";

    /// <summary>The exit code of a call that was told to read its input and found anything in it.</summary>
    public const int InputHeldSomething = 97;

    /// <summary>How long a <c>|</c> in a rule's bytes waits after sending what came before it, so that a reader gets the bytes in more than one read.</summary>
    public static TimeSpan BytesPause { get; } = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// The file the Codex model keeps its servers in, inside the home: config.toml, where
    /// the real Codex keeps them, written as TOML the way the real one writes them, with
    /// every other line of the file left as it was (<see cref="CodexToml"/>), so that a copy
    /// of it, or of a part of it, carries them to another home as the real file does.
    /// </summary>
    public const string CodexStateFile = "config.toml";

    /// <summary>The keys of a server's settings, in the order <c>codex mcp get</c> prints them.</summary>
    public static IReadOnlyList<string> SettingKeys { get; } = ["startup_timeout_sec", "tool_timeout_sec", "default_tools_approval_mode"];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Answers one invocation.</summary>
    /// <param name="executable">The executable's file name, which picks the dialect.</param>
    /// <param name="arguments">The argument vector.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <returns>What it printed and exited with.</returns>
    public static ModelOutcome Run(string executable, IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(variable);

        Log(executable, arguments, workingDirectory, variable);

        if (Scripted(arguments, variable) is { } scripted)
        {
            return scripted;
        }

        var name = Path.GetFileNameWithoutExtension(executable).ToUpperInvariant();

        return name switch
        {
            "CLAUDE" => Claude(arguments, workingDirectory, variable),
            "CODEX" => Codex(arguments, variable),
            _ => new ModelOutcome(9, string.Empty, $"The fake client does not know a client named '{executable}'.\n"),
        };
    }

    private static ModelOutcome Claude(IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable)
    {
        if (arguments is ["--version"])
        {
            return new ModelOutcome(0, "2.1.999 (Claude Code)\n", string.Empty);
        }

        if (arguments.Count < 3 || arguments[0] != "mcp" || arguments[1] is not ("add" or "remove"))
        {
            return new ModelOutcome(1, string.Empty, "error: unknown command\n");
        }

        // claude mcp add [options] <name> <command> [args...], where -e takes every
        // value up to the next option: a name written after -e is read as a value.
        var scope = "local";
        var environment = new JsonObject();
        var positional = new List<string>();

        for (var index = 2; index < arguments.Count; index++)
        {
            var argument = arguments[index];

            if (argument is "--")
            {
                positional.AddRange(arguments.Skip(index + 1));
                break;
            }

            if (argument is "-s" or "--scope")
            {
                scope = index + 1 < arguments.Count ? arguments[++index] : scope;
                continue;
            }

            if (argument is "-e" or "--env")
            {
                while (index + 1 < arguments.Count && !arguments[index + 1].StartsWith('-'))
                {
                    var pair = arguments[++index];
                    var equals = pair.IndexOf('=', StringComparison.Ordinal);

                    if (equals <= 0)
                    {
                        return new ModelOutcome(1, string.Empty, $"Invalid environment variable format: {pair}, environment variables should be added as: -e KEY1=value1 -e KEY2=value2\n");
                    }

                    environment[pair[..equals]] = pair[(equals + 1)..];
                }

                continue;
            }

            positional.Add(argument);
        }

        if (scope is not ("user" or "project"))
        {
            return new ModelOutcome(1, string.Empty, $"The fake client models user and project scope only, not '{scope}'.\n");
        }

        var file = scope is "user"
            ? Path.Combine(variable("CLAUDE_CONFIG_DIR") ?? variable("USERPROFILE") ?? workingDirectory, ".claude.json")
            : Path.Combine(workingDirectory, ".mcp.json");

        if (positional.Count is 0)
        {
            return new ModelOutcome(1, string.Empty, "error: missing required argument 'name'\n");
        }

        var name = positional[0];
        var root = File.Exists(file) ? JsonNode.Parse(File.ReadAllText(file))!.AsObject() : [];
        var servers = root["mcpServers"] as JsonObject;

        if (arguments[1] is "remove")
        {
            if (servers is null || !servers.Remove(name))
            {
                // Claude Code 2.1.288 words the two scopes differently.
                return new ModelOutcome(
                    1,
                    string.Empty,
                    scope is "project" ? $"No MCP server named \"{name}\" in .mcp.json\n" : $"No MCP server named \"{name}\" in {scope} scope\n");
            }

            File.WriteAllText(file, root.ToJsonString(Indented) + "\n");

            return new ModelOutcome(0, $"Removed MCP server {name} from {scope} config\nFile modified: {file}\n", string.Empty);
        }

        if (positional.Count < 2)
        {
            return new ModelOutcome(1, string.Empty, "error: missing required argument 'commandOrUrl'\n");
        }

        if (servers is not null && servers.ContainsKey(name))
        {
            return new ModelOutcome(1, string.Empty, $"MCP server {name} already exists in {scope} config\n");
        }

        if (servers is null)
        {
            servers = [];
            root["mcpServers"] = servers;
        }

        servers[name] = new JsonObject
        {
            ["type"] = "stdio",
            ["command"] = positional[1],
            ["args"] = new JsonArray([.. positional.Skip(2).Select(argument => (JsonNode)argument)]),
            ["env"] = environment,
        };

        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, root.ToJsonString(Indented) + "\n");

        return new ModelOutcome(
            0,
            $"Added stdio MCP server {name} with command: {positional[1]} {string.Join(' ', positional.Skip(2))} to {scope} config\nFile modified: {file}\n",
            string.Empty);
    }

    private static ModelOutcome Codex(IReadOnlyList<string> arguments, Func<string, string?> variable)
    {
        if (arguments is ["--version"])
        {
            return new ModelOutcome(0, "codex-cli 0.999.0\n", string.Empty);
        }

        if (OpenHome(variable) is not { } home)
        {
            return HomeRefused(variable);
        }

        JsonObject servers;

        try
        {
            servers = LoadServers(home);
        }
        catch (FormatException failure)
        {
            return LoadRefused(home, failure);
        }

        var (overrides, rest) = Overrides(arguments);

        // An override of a key in a server table that does not exist leaves a table
        // with no command, which Codex 0.178 refuses before it runs anything.
        foreach (var (key, _) in overrides)
        {
            if (key.Split('.') is ["mcp_servers", var named, _] && servers[named] is null)
            {
                return new ModelOutcome(1, string.Empty, $"Error: failed to load bootstrap configuration\n\nCaused by:\n    invalid transport\n    in `mcp_servers.{named}`\n");
            }
        }

        switch (rest)
        {
            case ["mcp", "list", "--json"]:
                return new ModelOutcome(0, new JsonArray([.. servers.Select(entry => Listed(entry.Key, entry.Value!, variable))]).ToJsonString(Indented) + "\n", string.Empty);

            case ["mcp", "get", var name, "--json"]:
                return servers[name] is { } found
                    ? new ModelOutcome(0, Listed(name, found, variable).ToJsonString(Indented) + "\n", string.Empty)
                    : new ModelOutcome(1, string.Empty, $"Error: No MCP server named '{name}' found.\n");

            case ["mcp", "get", var name]:
                return servers[name] is { } shown
                    ? new ModelOutcome(0, Shown(name, shown, overrides, variable), string.Empty)
                    : new ModelOutcome(1, string.Empty, $"Error: No MCP server named '{name}' found.\n");

            case ["mcp", "remove", var name]:
                var removed = servers.Remove(name);
                SaveServers(home, servers);

                return new ModelOutcome(0, removed ? $"Removed global MCP server '{name}'.\n" : $"No MCP server named '{name}' found.\n", string.Empty);

            case ["mcp", "add", var name, ..]:
                return CodexAdd(servers, home, name, rest);

            default:
                return new ModelOutcome(2, string.Empty, "error: unrecognized subcommand\n");
        }
    }

    /// <summary>
    /// The Codex home a call runs against, made when it is the default one, or null when
    /// <c>CODEX_HOME</c> names a folder that does not exist, which Codex refuses.
    /// </summary>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <returns>The home.</returns>
    public static string? OpenHome(Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);

        var forced = variable("CODEX_HOME");
        var home = forced ?? Path.Combine(variable("USERPROFILE") ?? ".", ".codex");

        if (forced is not null && !Directory.Exists(forced))
        {
            return null;
        }

        _ = Directory.CreateDirectory(home);

        // The residue a real run leaves in its home: tmp\arg0 at codex-cli 0.159, and
        // tmp\arg0-windows at 0.178. The model leaves both.
        _ = Directory.CreateDirectory(Path.Combine(home, "tmp", "arg0"));
        _ = Directory.CreateDirectory(Path.Combine(home, "tmp", "arg0-windows"));

        return home;
    }

    /// <summary>What Codex says when <c>CODEX_HOME</c> names a folder that does not exist.</summary>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <returns>The refusal.</returns>
    public static ModelOutcome HomeRefused(Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);

        return new ModelOutcome(1, string.Empty, $"CODEX_HOME points to \"{variable("CODEX_HOME")}\", but that path does not exist\nError: failed to resolve CODEX_HOME\n");
    }

    /// <summary>What Codex says when its config.toml does not parse.</summary>
    /// <param name="home">The home.</param>
    /// <param name="failure">Why it does not parse.</param>
    /// <returns>The refusal.</returns>
    public static ModelOutcome LoadRefused(string home, FormatException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        return new ModelOutcome(1, string.Empty, $"Error: error loading config.toml\n\nCaused by:\n    {Path.Combine(home, CodexStateFile)}: {failure.Message}\n");
    }

    /// <summary>The servers the Codex model holds in a home.</summary>
    /// <param name="home">The home.</param>
    /// <returns>The servers by name.</returns>
    /// <exception cref="FormatException">A server's table holds a line the model does not read.</exception>
    public static JsonObject LoadServers(string home)
    {
        var state = Path.Combine(home, CodexStateFile);

        return File.Exists(state) ? CodexToml.Servers(File.ReadAllText(state)) : [];
    }

    /// <summary>Saves the servers the Codex model holds in a home.</summary>
    /// <param name="home">The home.</param>
    /// <param name="servers">The servers by name.</param>
    public static void SaveServers(string home, JsonObject servers)
    {
        ArgumentNullException.ThrowIfNull(servers);

        var state = Path.Combine(home, CodexStateFile);

        File.WriteAllText(state, CodexToml.WithServers(File.Exists(state) ? File.ReadAllText(state) : string.Empty, servers));
    }

    /// <summary>The leading <c>-c key=value</c> pairs, and the arguments after them.</summary>
    /// <param name="arguments">The argument vector.</param>
    /// <returns>The overrides, and the command after them.</returns>
    public static (List<(string Key, string Value)> Overrides, List<string> Command) Overrides(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var overrides = new List<(string Key, string Value)>();
        var index = 0;

        while (index + 1 < arguments.Count && arguments[index] is "-c" or "--config" && arguments[index + 1].IndexOf('=', StringComparison.Ordinal) is > 0 and var equals)
        {
            overrides.Add((arguments[index + 1][..equals], arguments[index + 1][(equals + 1)..]));
            index += 2;
        }

        return (overrides, [.. arguments.Skip(index)]);
    }

    /// <summary>The keys the modelled version does not know.</summary>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <returns>The keys.</returns>
    public static HashSet<string> Lacks(Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);

        return [.. (variable(LacksVariable) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    /// <summary>The keys a layer above the user configuration sets, with their values.</summary>
    /// <param name="variable">Reads the environment it runs with.</param>
    /// <returns>The values by key, as JSON.</returns>
    public static Dictionary<string, JsonNode> Managed(Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);

        var managed = new Dictionary<string, JsonNode>(StringComparer.Ordinal);

        foreach (var pair in (variable(ManagedVariable) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var value = pair[(equals + 1)..];

            managed[pair[..equals]] = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? JsonValue.Create(number) : JsonValue.Create(value);
        }

        return managed;
    }

    /// <summary>A server's settings as Codex reads them: a managed layer over the user's, without the keys the version does not know, and the startup timeout from its older key in milliseconds when it is not set in seconds.</summary>
    private static Dictionary<string, JsonNode> Effective(JsonNode server, Func<string, string?> variable)
    {
        var lacks = Lacks(variable);
        var effective = new Dictionary<string, JsonNode>(StringComparer.Ordinal);

        foreach (var key in SettingKeys)
        {
            if (server[key] is { } value)
            {
                effective[key] = value.DeepClone();
            }
        }

        if (!effective.ContainsKey("startup_timeout_sec") && server["startup_timeout_ms"] is { } milliseconds)
        {
            effective["startup_timeout_sec"] = JsonValue.Create(milliseconds.GetValue<double>() / 1000);
        }

        foreach (var (key, value) in Managed(variable))
        {
            effective[key] = value.DeepClone();
        }

        foreach (var key in lacks)
        {
            _ = effective.Remove(key);
        }

        return effective;
    }

    private static ModelOutcome CodexAdd(JsonObject servers, string home, string name, List<string> arguments)
    {
        var environment = new JsonObject();
        var index = 3;

        for (; index < arguments.Count && arguments[index] is not "--"; index++)
        {
            if (arguments[index] is not "--env" || index + 1 >= arguments.Count)
            {
                return new ModelOutcome(2, string.Empty, $"error: unexpected argument '{arguments[index]}' found\n");
            }

            var pair = arguments[++index];
            var equals = pair.IndexOf('=', StringComparison.Ordinal);

            if (equals <= 0)
            {
                return new ModelOutcome(2, string.Empty, $"error: invalid value '{pair}' for '--env <KEY=VALUE>'\n");
            }

            environment[pair[..equals]] = pair[(equals + 1)..];
        }

        if (index + 1 >= arguments.Count)
        {
            return new ModelOutcome(2, string.Empty, "error: the following required arguments were not provided:\n  <COMMAND>...\n");
        }

        // A new table, as Codex 0.178 writes it: every other key the old one had is gone.
        // Codex 0.179 writes no args key for a command without arguments.
        servers[name] = new JsonObject
        {
            ["command"] = arguments[index + 1],
            ["args"] = arguments.Count > index + 2 ? new JsonArray([.. arguments.Skip(index + 2).Select(argument => (JsonNode)argument)]) : null,
            ["env"] = environment.Count > 0 ? environment : null,
        };

        SaveServers(home, servers);

        return new ModelOutcome(0, $"Added global MCP server '{name}'.\n", string.Empty);
    }

    private static JsonObject Listed(string name, JsonNode server, Func<string, string?> variable)
    {
        var effective = Effective(server, variable);

        return new()
        {
            ["name"] = name,
            ["enabled"] = server["enabled"]?.GetValue<bool>() ?? true,
            ["transport"] = new JsonObject
            {
                ["type"] = "stdio",
                ["command"] = server["command"]!.GetValue<string>(),
                ["args"] = server["args"]?.DeepClone() ?? new JsonArray(),
                ["env"] = server["env"]?.DeepClone(),
                ["env_vars"] = new JsonArray(),
                ["cwd"] = null,
            },
            ["startup_timeout_sec"] = effective.GetValueOrDefault("startup_timeout_sec")?.DeepClone(),
            ["tool_timeout_sec"] = effective.GetValueOrDefault("tool_timeout_sec")?.DeepClone(),
        };
    }

    /// <summary>
    /// What <c>codex mcp get &lt;name&gt;</c> prints as text at codex-cli 0.178.0-alpha.5:
    /// the name, then a line per property two spaces in, a setting only when it is set,
    /// and for a disabled entry only its name and the word.
    /// </summary>
    private static string Shown(string name, JsonNode server, List<(string Key, string Value)> overrides, Func<string, string?> variable)
    {
        var enabled = server["enabled"]?.GetValue<bool>() ?? true;

        foreach (var (key, value) in overrides)
        {
            if (key == $"mcp_servers.{name}.enabled")
            {
                enabled = value is "true";
            }
        }

        if (!enabled)
        {
            return $"{name} (disabled)\n";
        }

        var arguments = server["args"]?.AsArray().Select(argument => argument!.GetValue<string>()).ToList() ?? [];
        var environment = server["env"] is JsonObject variables && variables.Count > 0 ? string.Join(", ", variables.Select(pair => pair.Key + "=*****")) : "-";
        var text = new StringBuilder()
            .Append(name).Append('\n')
            .Append("  enabled: true\n")
            .Append("  transport: stdio\n")
            .Append("  command: ").Append(server["command"]!.GetValue<string>()).Append('\n')
            .Append("  args: ").Append(arguments.Count > 0 ? string.Join(' ', arguments) : "-").Append('\n')
            .Append("  cwd: -\n")
            .Append("  env: ").Append(environment).Append('\n');
        var effective = Effective(server, variable);

        foreach (var key in SettingKeys)
        {
            if (effective.GetValueOrDefault(key) is { } value)
            {
                _ = text.Append("  ").Append(key).Append(": ").Append(Printed(value)).Append('\n');
            }
        }

        return text.Append("  remove: codex mcp remove ").Append(name).Append('\n').ToString();
    }

    /// <summary>A value as Codex prints it: a number of seconds without a fraction when it has none, a word as it is.</summary>
    private static string Printed(JsonNode value) =>
        value.GetValueKind() is JsonValueKind.Number
            ? value.GetValue<double>().ToString(CultureInfo.InvariantCulture)
            : value.GetValue<string>();

    private static ModelOutcome? Scripted(IReadOnlyList<string> arguments, Func<string, string?> variable)
    {
        if (variable(ScriptVariable) is not { Length: > 0 } script || !File.Exists(script))
        {
            return null;
        }

        var rules = JsonNode.Parse(File.ReadAllText(script))!["rules"]!.AsArray();

        foreach (var rule in rules)
        {
            var prefix = rule!["args"]!.AsArray().Select(part => part!.GetValue<string>()).ToList();

            if (prefix.Count <= arguments.Count && prefix.SequenceEqual(arguments.Take(prefix.Count)))
            {
                return new ModelOutcome(
                    rule["exitCode"]?.GetValue<int>() ?? 0,
                    rule["stdout"]?.GetValue<string>() ?? string.Empty,
                    rule["stderr"]?.GetValue<string>() ?? string.Empty,
                    rule["sleepMs"]?.GetValue<int>() ?? 0,
                    rule["readsInput"]?.GetValue<bool>() ?? false,
                    rule["latin1"]?.GetValue<bool>() ?? false,
                    rule["stdoutBytes"]?.GetValue<string>(),
                    rule["stderrBytes"]?.GetValue<string>());
            }
        }

        return null;
    }

    /// <summary>Writes one invocation's line to the log <c>FAKECLIENT_LOG</c> names, if it names one.</summary>
    /// <param name="executable">The executable's file name.</param>
    /// <param name="arguments">The argument vector.</param>
    /// <param name="workingDirectory">Where it runs.</param>
    /// <param name="variable">Reads the environment it runs with.</param>
    public static void Log(string executable, IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(variable);

        if (variable(LogVariable) is not { Length: > 0 } log)
        {
            return;
        }

        var line = new JsonObject
        {
            ["exe"] = Path.GetFileName(executable),
            ["argv"] = new JsonArray([.. arguments.Select(argument => (JsonNode)argument)]),
            ["cwd"] = workingDirectory,
            ["codexHome"] = variable("CODEX_HOME"),
            ["claudeConfigDir"] = variable("CLAUDE_CONFIG_DIR"),
            ["at"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
        };

        File.AppendAllText(log, line.ToJsonString() + "\n");
    }
}
