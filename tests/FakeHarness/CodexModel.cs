// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RegisterAI.FakeHarness;

/// <summary>A model of <c>codex mcp add</c>, <c>remove</c>, <c>list --json</c> and <c>get</c>. <see cref="AppServerModel"/> writes the same file.</summary>
internal static class CodexModel
{
    /// <summary>The keys this Codex does not know, with commas between them. It stores them and never prints them, as Codex 0.103 does with <c>default_tools_approval_mode</c>.</summary>
    public const string LacksVariable = "FAKEHARNESS_CODEX_LACKS";

    /// <summary>The <c>key=value</c> pairs, with commas between them, that a layer above the user's configuration sets for every server.</summary>
    public const string ManagedVariable = "FAKEHARNESS_CODEX_MANAGED";

    /// <summary>Codex's own file, so that a copy of it takes the servers to another home. The model writes JSON into it.</summary>
    public const string StateFile = "config.toml";

    /// <summary>In the order in which <c>codex mcp get</c> prints them.</summary>
    public static IReadOnlyList<string> SettingKeys { get; } = ["startup_timeout_sec", "tool_timeout_sec", "default_tools_approval_mode"];

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static ModelOutcome Run(IReadOnlyList<string> arguments, string workingDirectory, Func<string, string?> variable)
    {
        if (OpenHome(variable) is not { } home)
        {
            return HomeRefused(variable);
        }

        var servers = LoadServers(home);
        var (overrides, rest) = Overrides(arguments);

        // An override for a server that does not exist leaves a table with no command, which Codex 0.178 refuses.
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

            case ["mcp", "get", var name]:
                return servers[name] is { } shown
                    ? new ModelOutcome(0, Shown(name, shown, overrides, variable), string.Empty)
                    : new ModelOutcome(1, string.Empty, $"Error: No MCP server named '{name}' found.\n");

            case ["mcp", "remove", var name]:
                var removed = servers.Remove(name);
                SaveServers(home, servers);

                return new ModelOutcome(0, removed ? $"Removed global MCP server '{name}'.\n" : $"No MCP server named '{name}' found.\n", string.Empty);

            case ["mcp", "add", var name, ..]:
                return Add(servers, home, name, rest);

            default:
                return new ModelOutcome(2, string.Empty, "error: unrecognized subcommand\n");
        }
    }

    /// <summary>The home of a call, or null when <c>CODEX_HOME</c> names a folder that does not exist, which Codex refuses.</summary>
    public static string? OpenHome(Func<string, string?> variable)
    {
        var forced = variable("CODEX_HOME");
        var home = forced ?? Path.Combine(variable("USERPROFILE") ?? ".", ".codex");

        if (forced is not null && !Directory.Exists(forced))
        {
            return null;
        }

        _ = Directory.CreateDirectory(home);

        // A real run leaves tmp\arg0 at codex-cli 0.159, and tmp\arg0-windows at 0.178.
        _ = Directory.CreateDirectory(Path.Combine(home, "tmp", "arg0"));
        _ = Directory.CreateDirectory(Path.Combine(home, "tmp", "arg0-windows"));

        return home;
    }

    public static ModelOutcome HomeRefused(Func<string, string?> variable) =>
        new ModelOutcome(1, string.Empty, $"CODEX_HOME points to \"{variable("CODEX_HOME")}\", but that path does not exist\nError: failed to resolve CODEX_HOME\n");

    public static JsonObject LoadServers(string home)
    {
        var state = Path.Combine(home, StateFile);

        return File.Exists(state) ? JsonNode.Parse(File.ReadAllText(state))!.AsObject() : [];
    }

    public static void SaveServers(string home, JsonObject servers)
    {
        File.WriteAllText(Path.Combine(home, StateFile), servers.ToJsonString(Indented));
    }

    /// <summary>The <c>-c key=value</c> pairs at the start, and the arguments after them.</summary>
    public static (List<(string Key, string Value)> Overrides, List<string> Command) Overrides(IReadOnlyList<string> arguments)
    {
        var overrides = new List<(string Key, string Value)>();
        var index = 0;

        while (index + 1 < arguments.Count && arguments[index] is "-c" or "--config" && arguments[index + 1].IndexOf('=', StringComparison.Ordinal) is > 0 and var equals)
        {
            overrides.Add((arguments[index + 1][..equals], arguments[index + 1][(equals + 1)..]));
            index += 2;
        }

        return (overrides, [.. arguments.Skip(index)]);
    }

    public static HashSet<string> Lacks(Func<string, string?> variable) =>
        [.. (variable(LacksVariable) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    public static Dictionary<string, JsonNode> Managed(Func<string, string?> variable)
    {
        var managed = new Dictionary<string, JsonNode>(StringComparer.Ordinal);

        foreach (var pair in (variable(ManagedVariable) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var value = pair[(equals + 1)..];

            managed[pair[..equals]] = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? JsonValue.Create(number) : JsonValue.Create(value);
        }

        return managed;
    }

    /// <summary>The settings as Codex reads them. A startup timeout that is not set in seconds comes from its older key in milliseconds.</summary>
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

    private static ModelOutcome Add(JsonObject servers, string home, string name, List<string> arguments)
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

        // Codex 0.178 writes a new table, so every other key of the old one is gone. Codex 0.179 writes no args key when there are none.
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

    /// <summary>The text of <c>codex mcp get</c> at codex-cli 0.178.0-alpha.5: a setting only when it is set, and of a disabled entry only its name and that word.</summary>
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

    /// <summary>Codex prints a number of seconds without a fraction when it has none.</summary>
    private static string Printed(JsonNode value) =>
        value.GetValueKind() is JsonValueKind.Number
            ? value.GetValue<double>().ToString(CultureInfo.InvariantCulture)
            : value.GetValue<string>();
}
