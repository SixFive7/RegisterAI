// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Json.Nodes;
using RegisterAI.FakeHarness;
using RegisterAI.Harnesses;
using RegisterAI.Harnesses.ClaudeCode;
using RegisterAI.Harnesses.Codex;
using RegisterAI.Harnesses.DeepSeek;

namespace RegisterAI.Tests.Support;

/// <summary>Answers for the harnesses in the tests' own process, codex app-server included, with files in the scratch folder. It records every call.</summary>
internal sealed class ModelRunner(IReadOnlyDictionary<string, string?> variables) : IRunner, IConverser
{
    /// <summary>Every call in order, a conversation included.</summary>
    public List<(string Executable, List<string> Arguments, string Directory, Dictionary<string, string> Environment)> Calls { get; } = [];

    /// <summary>The lines that were sent in each conversation.</summary>
    public List<List<string>> Conversations { get; } = [];

    /// <summary>Gives an outcome in place of the model's, or null to let the model answer.</summary>
    public Func<IReadOnlyList<string>, RunOutcome?>? Answer { get; set; }

    /// <summary>The time that the last command or conversation was given.</summary>
    public TimeSpan Budget { get; private set; }

    /// <summary>The outcome of every conversation, in place of the model's.</summary>
    public RunOutcome? Talked { get; set; }

    public bool Throws { get; set; }

    /// <summary>Runs after the talk and before the app-server exits, with the Codex home: what another program can do meanwhile.</summary>
    public Action<string>? DuringTalk { get; set; }

    public List<string> Verbs => [.. Calls.Select(call => CodexModel.Overrides(call.Arguments).Command switch
    {
        ["app-server", ..] => "app-server",
        [_, var verb, ..] => verb,
        _ => "?",
    })];

    public Task<RunOutcome> RunAsync(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, TimeSpan budget)
    {
        Budget = budget;
        Calls.Add((executable, [.. arguments], workingDirectory, new Dictionary<string, string>(environment, StringComparer.OrdinalIgnoreCase)));

        if (Throws)
        {
            throw new InvalidOperationException("The fake runner was asked to fail the way a harness that cannot be started does.");
        }

        if (Answer?.Invoke(arguments) is { } scripted)
        {
            return Task.FromResult(scripted);
        }

        var outcome = HarnessModel.Run(
            executable,
            arguments,
            workingDirectory,
            name => environment.TryGetValue(name, out var forced) ? forced : variables.GetValueOrDefault(name));

        return Task.FromResult(new RunOutcome(outcome.ExitCode, (outcome.Output + outcome.Error).Trim(), false, null) { Printed = outcome.Output.Trim() });
    }

    public async Task<RunOutcome> ConverseAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        TimeSpan budget,
        Func<IConversation, CancellationToken, Task> talk)
    {
        Budget = budget;
        Calls.Add((executable, [.. arguments], workingDirectory, new Dictionary<string, string>(environment, StringComparer.OrdinalIgnoreCase)));

        if (Throws)
        {
            throw new InvalidOperationException("The fake runner was asked to fail the way a harness that cannot be started does.");
        }

        if (Talked is { } scripted)
        {
            return scripted;
        }

        var server = AppServerModel.Start(
            arguments,
            name => environment.TryGetValue(name, out var forced) ? forced : variables.GetValueOrDefault(name),
            out var refused);

        if (server is null)
        {
            return new RunOutcome(refused!.ExitCode, (refused.Output + refused.Error).Trim(), false, null) { Printed = string.Empty };
        }

        var conversation = new ModelConversation(server);
        Conversations.Add(conversation.Sent);

        using (var limit = new CancellationTokenSource(budget))
        {
            try
            {
                await talk(conversation, limit.Token).WaitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                return new RunOutcome(null, server.Error.Trim(), true, null) { Printed = string.Empty };
            }
        }

        DuringTalk?.Invoke(server.Home);
        server.EndOfInput();

        return new RunOutcome(server.ExitCode, server.Error.Trim(), false, null) { Printed = string.Empty, NotUtf8 = server.Latin1 };
    }
}

/// <summary>Each line is answered at once. A read with nothing to read waits, as on a pipe.</summary>
internal sealed class ModelConversation(AppServerModel server) : IConversation
{
    private readonly Queue<string> _pending = new();

    public List<string> Sent { get; } = [];

    public Task<bool> SendAsync(string line, CancellationToken cancellationToken)
    {
        if (server.Ended)
        {
            return Task.FromResult(false);
        }

        Sent.Add(line);

        foreach (var answer in server.Answer(line))
        {
            _pending.Enqueue(answer);
        }

        return Task.FromResult(true);
    }

    public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
    {
        if (_pending.TryDequeue(out var line))
        {
            // Such a line is not UTF-8, which ends the talk.
            return server.Latin1 && !Ascii.IsValid(line) ? null : line;
        }

        if (server.Ended)
        {
            return null;
        }

        // A real app-server keeps its output open, so the read waits until the budget ends it.
        await Task.Delay(Timeout.Infinite, cancellationToken);

        return null;
    }
}

/// <summary>A clock that stands still until a test moves it.</summary>
internal sealed class StoppedClock : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public void Pass(double seconds) => _ticks += TimeSpan.FromSeconds(seconds).Ticks;
}

/// <summary>
/// A machine in the scratch folder: a profile, Claude Code and Codex on its PATH, a folder that the caller owns
/// with a server in it, and the model that answers for the harnesses.
/// </summary>
internal sealed class Bench : IDisposable
{
    private Bench(string label)
    {
        Scratch = Scratch.Create(label);
        Profile = Directory.CreateDirectory(Scratch.In("profile")).FullName;
        Harnesses = Directory.CreateDirectory(Scratch.In("harnesses")).FullName;
        Root = Directory.CreateDirectory(Scratch.In("apps", "Demo")).FullName;
        Server = Path.Combine(Root, "demo-mcp.exe");
        File.WriteAllText(Server, "a server");
        VersionResources.LinkClaudeCode(Path.Combine(Harnesses, "claude.exe"));
        File.WriteAllText(Path.Combine(Harnesses, "codex.exe"), "the model answers for it");

        Variables = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["USERPROFILE"] = Profile,
            ["PATH"] = Harnesses,
        };

        foreach (var (variable, folder) in HarnessList.All.Select(harness => harness.Info.Home))
        {
            Variables[variable] = Directory.CreateDirectory(Path.Combine(Profile, folder)).FullName;
        }

        Runner = new ModelRunner(Variables);
    }

    public static ClaudeCodeHarness Claude { get; } = HarnessList.All.OfType<ClaudeCodeHarness>().Single();

    public static CodexHarness Codex { get; } = HarnessList.All.OfType<CodexHarness>().Single();

    public static DeepSeekHarness DeepSeek { get; } = HarnessList.All.OfType<DeepSeekHarness>().Single();

    public Scratch Scratch { get; }

    public string Profile { get; }

    /// <summary>The folder on PATH that the fake harnesses are in.</summary>
    public string Harnesses { get; }

    /// <summary>The folder that the caller owns, for --owned-root.</summary>
    public string Root { get; }

    public string Server { get; }

    public Dictionary<string, string?> Variables { get; }

    public List<string> NewProgramPath { get; } = [];

    /// <summary>The texts in the registry, by HKLM or HKCU, key and name.</summary>
    public Dictionary<string, string> Registry { get; } = [];

    /// <summary>The install folders of Store apps, by package family name.</summary>
    public Dictionary<string, List<string>> PackageFolders { get; } = [];

    public ModelRunner Runner { get; }

    /// <summary>What a test holds open until the bench goes.</summary>
    public List<IDisposable> Held { get; } = [];

    public TimeProvider Clock { get; set; } = TimeProvider.System;

    public Machine Machine => new()
    {
        Variable = name => Variables.GetValueOrDefault(name),
        Profile = Profile,
        LocalAppData = Path.Combine(Profile, "AppData", "Local"),
        AppData = Path.Combine(Profile, "AppData", "Roaming"),
        NewProgramPath = () => NewProgramPath,
        PackageFolders = family => PackageFolders.GetValueOrDefault(family) ?? [],
        ProgramFiles = Scratch.In("programs"),
        Temporary = Directory.CreateDirectory(Scratch.In("temporary")).FullName,
        RegistryText = (machine, key, value) => Registry.GetValueOrDefault($"{(machine ? "HKLM" : "HKCU")}\\{key}\\{value}"),
        Runner = Runner,
        Converser = Runner,
        Clock = Clock,
    };

    public string ClaudeUserFile => Path.Combine(Variables["CLAUDE_CONFIG_DIR"]!, ".claude.json");

    public string ClaudeSettingsFile => Path.Combine(Variables["CLAUDE_CONFIG_DIR"]!, "settings.json");

    /// <summary>Approves demo in Claude Code's settings, as an earlier register would have.</summary>
    public void ApproveInClaude() =>
        File.WriteAllText(ClaudeSettingsFile, "{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n");

    public static Bench Create(string label) => new(label);

    public static Request Parse(params string[] arguments) =>
        CommandLine.Parse(arguments) is { Outcome: Outcome.Run, Request: { } request }
            ? request
            : throw new InvalidOperationException($"Not a runnable command line: {string.Join(' ', arguments)}");

    /// <summary>Runs a command line through the engine, and checks the texts for a person in the results.</summary>
    public Task<EngineResult> RunAsync(params string[] arguments) => PersonText.CheckedAsync(Engine.RunAsync(Parse(arguments), Machine));

    /// <summary>Stops the clock, and lets this many seconds pass in the first call of the verb. The model still answers every call.</summary>
    public void Spend(string verb, double seconds)
    {
        var clock = new StoppedClock();

        Clock = clock;
        Runner.Answer = _ =>
        {
            if (Runner.Verbs[^1] == verb && Runner.Verbs.Count(each => each == verb) is 1)
            {
                clock.Pass(seconds);
            }

            return null;
        };
    }

    public static void WriteClaudeEntry(string file, string command, string[]? arguments = null, JsonObject? extra = null)
    {
        var entry = new JsonObject
        {
            ["type"] = "stdio",
            ["command"] = command,
            ["args"] = new JsonArray([.. (arguments ?? []).Select(argument => (JsonNode)argument)]),
            ["env"] = new JsonObject(),
        };

        foreach (var (key, value) in extra ?? [])
        {
            entry[key] = value?.DeepClone();
        }

        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, new JsonObject { ["mcpServers"] = new JsonObject { ["demo"] = entry } }.ToJsonString());
    }

    /// <summary>Adds an entry through the model itself, as somebody else would have, so that it is not among the runner's calls.</summary>
    public void WriteCodexEntry(string home, string command)
    {
        var outcome = CodexModel.Run(["mcp", "add", "demo", "--", command], Profile, name => name is "CODEX_HOME" ? home : Variables.GetValueOrDefault(name));

        if (outcome.ExitCode is not 0)
        {
            throw new InvalidOperationException(outcome.Error);
        }
    }

    public string DeepSeekFile => Path.Combine(Variables["DSH_HOME"]!, "cordis.patch.yml");

    /// <summary>A bench has DeepSeek Harness only when a test asks for it.</summary>
    public void InstallDeepSeek()
    {
        FakeHarnesses.LayOutDeepSeek(Harnesses);
        File.WriteAllText(Path.Combine(Harnesses, "node.exe"), "the model answers for it");
    }

    public string CodexHome => Variables["CODEX_HOME"]!;

    /// <summary>Changes the entry as a person who edits config.toml would. A null takes the key out.</summary>
    public static void SetCodexKeys(string home, params (string Key, JsonNode? Value)[] settings)
    {
        var servers = CodexModel.LoadServers(home);
        var server = servers["demo"]!.AsObject();

        foreach (var (key, value) in settings)
        {
            if (value is null)
            {
                _ = server.Remove(key);
            }
            else
            {
                server[key] = value.DeepClone();
            }
        }

        CodexModel.SaveServers(home, servers);
    }

    /// <summary>The keys of the entry beside its command, arguments and variables, with their values as JSON.</summary>
    public Dictionary<string, string> CodexKeys() =>
        CodexModel.LoadServers(CodexHome)["demo"] is JsonObject server
            ? server.Where(pair => pair.Key is not ("command" or "args" or "env")).ToDictionary(pair => pair.Key, pair => pair.Value?.ToJsonString() ?? "null", StringComparer.Ordinal)
            : [];

    public void Dispose()
    {
        Held.ForEach(held => held.Dispose());
        Scratch.Dispose();
    }
}
