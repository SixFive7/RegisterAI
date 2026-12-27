// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;

namespace RegisterAI.Harnesses.Codex;

/// <summary>OpenAI's Codex. Its command lists the entries as JSON, adds and removes them. Its app-server changes one in place.</summary>
internal sealed class CodexHarness : Harness
{
    private const string PackageFamily = "OpenAI.Codex_2p2nqsd0c76g0";

    private static readonly string[] Wrappers = ["servers", "mcp_servers", "mcpServers"];

    public override HarnessInfo Info { get; } = new(
        "codex",
        "Codex",
        "codex.exe",
        ("CODEX_HOME", ".codex"),
        "%CODEX_HOME%\\config.toml when that variable is set, else %USERPROFILE%\\.codex\\config.toml",
        [
            "the Codex desktop app's package OpenAI.Codex_2p2nqsd0c76g0, <install folder>\\app\\resources\\codex.exe",
            "the Codex desktop app's manifest, %LOCALAPPDATA%\\OpenAI\\Codex\\chrome-native-hosts-v2.json",
            "an npm global install, %APPDATA%\\npm\\node_modules\\@openai\\codex",
        ],
        "Codex does not pick up this change in a thread that is already open. Start a new thread to use it.")
    {
        Writing = "Codex keeps a server's approval and time limits in its entry, as default_tools_approval_mode, startup_timeout_sec and tool_timeout_sec. RegisterAI has Codex's own app-server write them, and reads them back.",
        ApprovalWords = ["auto", "prompt", "writes"],
        Settings = [Setting.StartupTimeout, Setting.ToolTimeout],
        KeepsStartPath = true,
        SwitchOn = "set enabled = true for it",
    };

    /// <summary>Windows is asked first: the desktop app's manifest can still name an older copy.</summary>
    public override IEnumerable<Place> Places(Machine machine)
    {
        yield return new($"in the Codex desktop app's package '{PackageFamily}'", machine.PackageFolders(PackageFamily).Select(folder => Path.Combine(folder, "app", "resources", "codex.exe")));

        var manifest = Path.Combine(machine.LocalAppData, "OpenAI", "Codex", "chrome-native-hosts-v2.json");

        yield return new($"in the app's manifest '{manifest}'", InManifest(manifest));

        var package = Path.Combine(machine.AppData, "npm", "node_modules", "@openai", "codex");

        yield return new($"under '{package}'", InPackage(package));
    }

    public override string ConfigFile(Machine machine) => Path.Combine(Info.HomeFolder(machine), "config.toml");

    public override async Task<Reading> ReadAsync(HarnessRun run)
    {
        if (run.Program is null)
        {
            return Reading.Unknown;
        }

        var listed = await run.RunAsync(["mcp", "list", "--json"]);

        return listed.Answered
            ? FromList(listed.Printed, run.Request.Name)
            : new Reading(null, $"What Codex has registered is not known: 'codex mcp list --json' {listed.Ending}{run.Saying(listed.Beside)}.");
    }

    public override Task<Held> ReadSettingsAsync(HarnessRun run, Entry entry) => CodexSettings.ReadAsync(run);

    public override async Task<HarnessResult?> RewriteAsync(HarnessRun run, EntryView before) =>
        await new CodexWriter(this, run).RewriteAsync(before);

    public override Task<HarnessResult> ApplySettingsAsync(HarnessRun run, HarnessResult result) => new CodexWriter(this, run).ApplySettingsAsync(result);

    /// <summary>Reads the entry from 'codex mcp list --json': a list, or an object with the list under one of the known names.</summary>
    public static Reading FromList(string json, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            JsonElement? servers = root.ValueKind is JsonValueKind.Array ? root : null;

            if (root.ValueKind is JsonValueKind.Object)
            {
                foreach (var wrapper in Wrappers)
                {
                    if (root.TryGetProperty(wrapper, out var wrapped) && wrapped.ValueKind is JsonValueKind.Array)
                    {
                        servers = wrapped;
                        break;
                    }
                }
            }

            if (servers is not { } list)
            {
                return new Reading(null, "'codex mcp list --json' printed JSON without a list of servers, so what Codex has registered is not known.");
            }

            foreach (var server in list.EnumerateArray())
            {
                if (server.ValueKind is JsonValueKind.Object
                    && server.TryGetProperty("name", out var listed)
                    && listed.ValueKind is JsonValueKind.String
                    && string.Equals(listed.GetString(), name, StringComparison.Ordinal))
                {
                    return new Reading(Listed(server), null);
                }
            }

            return Reading.Nothing;
        }
        catch (Exception failure) when (failure is JsonException or InvalidOperationException)
        {
            return new Reading(null, $"'codex mcp list --json' did not print readable JSON ({Json.Why(failure)}), so what Codex has registered is not known.");
        }
    }

    private static Entry Listed(JsonElement server) =>
        Entries.FromJson(server.TryGetProperty("transport", out var transport) && transport.ValueKind is JsonValueKind.Object ? transport : server) with
        {
            Enabled = server.TryGetProperty("enabled", out var enabled) && enabled.ValueKind is JsonValueKind.True or JsonValueKind.False ? enabled.GetBoolean() : null,
            DisabledReason = Entries.Text(server, "disabled_reason") is { } reason and not "unknown" ? reason : null,
        };

    /// <summary>The paths the desktop app's manifest names. Finder decides whether one can be started.</summary>
    private static IEnumerable<string> InManifest(string manifest)
    {
        using var document = Entries.Open(manifest);

        foreach (var entry in document.RootElement.GetProperty("entries").EnumerateArray())
        {
            if (entry.ValueKind is JsonValueKind.Object && entry.TryGetProperty("paths", out var paths) && paths.ValueKind is JsonValueKind.Object && Entries.Text(paths, "codexCliPath") is { } file)
            {
                yield return file;
            }
        }
    }

    private static IEnumerable<string> InPackage(string package)
    {
        foreach (var file in Directory.EnumerateFiles(package, "codex.exe", SearchOption.AllDirectories))
        {
            yield return file;
        }
    }
}
