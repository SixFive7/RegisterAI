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

/// <summary>
/// The in-process fake: the harness model answers every call the engine makes, against
/// files in the test's scratch folder, and every call is recorded. It also stands in for
/// <c>codex app-server</c>, through <see cref="AppServerModel"/>.
/// </summary>
/// <param name="variables">The environment the harnesses see, before a call's own variables.</param>
internal sealed class ModelRunner(IReadOnlyDictionary<string, string?> variables) : IRunner, IConverser
{
    /// <summary>Every call, a conversation included, in order.</summary>
    public List<(string Executable, List<string> Arguments, string Directory, Dictionary<string, string> Environment)> Calls { get; } = [];

    /// <summary>The lines sent in each conversation with the app-server, in order.</summary>
    public List<List<string>> Conversations { get; } = [];

    /// <summary>An answer that replaces the model's for the calls it returns one for.</summary>
    public Func<IReadOnlyList<string>, RunOutcome?>? Answer { get; set; }

    /// <summary>What every conversation comes to in place of the model's.</summary>
    public RunOutcome? Talked { get; set; }

    /// <summary>Whether every call throws, the way a runner fails when a harness cannot be started.</summary>
    public bool Throws { get; set; }

    /// <summary>
    /// What a test does after a conversation's talk and before its app-server exits, with
    /// the home it runs in: what another program could do meanwhile.
    /// </summary>
    public Action<string>? DuringTalk { get; set; }

    /// <summary>The verb of each call: add, remove, list, get or app-server.</summary>
    public List<string> Verbs => [.. Calls.Select(call => CodexModel.Overrides(call.Arguments).Command switch
    {
        ["app-server", ..] => "app-server",
        [_, var verb, ..] => verb,
        _ => "?",
    })];

    /// <inheritdoc/>
    public Task<RunOutcome> RunAsync(string executable, IReadOnlyList<string> arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment, TimeSpan budget)
    {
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

    /// <inheritdoc/>
    public async Task<RunOutcome> ConverseAsync(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment,
        TimeSpan budget,
        Func<IConversation, CancellationToken, Task> talk)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(talk);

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

/// <summary>A conversation with the app-server model, in process: each line sent is answered at once, and a read with nothing to read waits the way a pipe does.</summary>
/// <param name="server">The model.</param>
internal sealed class ModelConversation(AppServerModel server) : IConversation
{
    private readonly Queue<string> _pending = new();

    /// <summary>Every line sent, in order.</summary>
    public List<string> Sent { get; } = [];

    /// <inheritdoc/>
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

    /// <inheritdoc/>
    public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
    {
        if (_pending.TryDequeue(out var line))
        {
            // A line in Latin-1 with a letter beyond ASCII is not UTF-8, and ends the talk.
            return server.Latin1 && !Ascii.IsValid(line) ? null : line;
        }

        if (server.Ended)
        {
            return null;
        }

        // A real app-server with nothing to say keeps its output open, so the read
        // waits until the budget ends it.
        await Task.Delay(Timeout.Infinite, cancellationToken);

        return null;
    }
}

/// <summary>A clock that stands still until a test moves it.</summary>
internal sealed class StoppedClock : TimeProvider
{
    private long _ticks;

    /// <inheritdoc/>
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc/>
    public override long GetTimestamp() => _ticks;

    /// <summary>Lets time pass.</summary>
    /// <param name="seconds">How much.</param>
    public void Pass(double seconds) => _ticks += TimeSpan.FromSeconds(seconds).Ticks;
}

/// <summary>
/// A scratch machine for the decision tests: a profile, both fake harnesses on its PATH,
/// an owned root holding a server, and the model answering for the harnesses.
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

    /// <summary>Claude Code, as the list holds it.</summary>
    public static ClaudeCodeHarness Claude { get; } = HarnessList.All.OfType<ClaudeCodeHarness>().Single();

    /// <summary>Codex, as the list holds it.</summary>
    public static CodexHarness Codex { get; } = HarnessList.All.OfType<CodexHarness>().Single();

    /// <summary>DeepSeek Harness, as the list holds it.</summary>
    public static DeepSeekHarness DeepSeek { get; } = HarnessList.All.OfType<DeepSeekHarness>().Single();

    /// <summary>The scratch folder.</summary>
    public Scratch Scratch { get; }

    /// <summary>The profile folder.</summary>
    public string Profile { get; }

    /// <summary>The folder both fake harnesses sit in, which is on PATH.</summary>
    public string Harnesses { get; }

    /// <summary>The caller's owned root.</summary>
    public string Root { get; }

    /// <summary>A server file under the owned root.</summary>
    public string Server { get; }

    /// <summary>The environment the engine and the harnesses see.</summary>
    public Dictionary<string, string?> Variables { get; }

    /// <summary>The PATH a new program would get.</summary>
    public List<string> NewProgramPath { get; } = [];

    /// <summary>The texts in the registry, by <c>HKLM</c> or <c>HKCU</c>, key and name: none unless a test adds them.</summary>
    public Dictionary<string, string> Registry { get; } = [];

    /// <summary>The Store app's install folders by package family name: none unless a test adds them.</summary>
    public Dictionary<string, List<string>> PackageFolders { get; } = [];

    /// <summary>The fake harness runner.</summary>
    public ModelRunner Runner { get; }

    /// <summary>What a test holds open until the bench goes.</summary>
    public List<IDisposable> Held { get; } = [];

    /// <summary>What the engine reads the time from: the machine's own clock unless a test gives another.</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>The machine handed to the engine.</summary>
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

    /// <summary>Claude Code's user configuration file.</summary>
    public string ClaudeUserFile => Path.Combine(Variables["CLAUDE_CONFIG_DIR"]!, ".claude.json");

    /// <summary>Claude Code's user settings file, which holds the approval of a server's tools.</summary>
    public string ClaudeSettingsFile => Path.Combine(Variables["CLAUDE_CONFIG_DIR"]!, "settings.json");

    /// <summary>Writes the approval register writes for <c>demo</c> into Claude Code's user settings, as a register before would have.</summary>
    public void ApproveInClaude() =>
        File.WriteAllText(ClaudeSettingsFile, "{\n  \"permissions\": {\n    \"allow\": [\n      \"mcp__demo__*\"\n    ]\n  }\n}\n");

    /// <summary>Creates a bench.</summary>
    /// <param name="label">A word that says which test made it.</param>
    /// <returns>The bench.</returns>
    public static Bench Create(string label) => new(label);

    /// <summary>Parses a command line the way the executable does.</summary>
    /// <param name="arguments">The command line.</param>
    /// <returns>The request.</returns>
    public static Request Parse(params string[] arguments) =>
        CommandLine.Parse(arguments) is { Outcome: Outcome.Run, Request: { } request }
            ? request
            : throw new InvalidOperationException($"Not a runnable command line: {string.Join(' ', arguments)}");

    /// <summary>Runs a command line through the engine, and checks what the results say to a person.</summary>
    /// <param name="arguments">The command line.</param>
    /// <returns>The results.</returns>
    public Task<EngineResult> RunAsync(params string[] arguments) => PersonText.CheckedAsync(Engine.RunAsync(Parse(arguments), Machine));

    /// <summary>Writes an entry into a Claude Code configuration file, the way the harness writes one.</summary>
    /// <param name="file">The file.</param>
    /// <param name="command">The command.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="extra">Further properties for the entry.</param>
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

    /// <summary>Registers an entry with the Codex model directly, as somebody else would have.</summary>
    /// <param name="home">The Codex home.</param>
    /// <param name="command">The command.</param>
    public void WriteCodexEntry(string home, string command)
    {
        var outcome = CodexModel.Run(["mcp", "add", "demo", "--", command], Profile, name => name is "CODEX_HOME" ? home : Variables.GetValueOrDefault(name));

        if (outcome.ExitCode is not 0)
        {
            throw new InvalidOperationException(outcome.Error);
        }
    }

    /// <summary>DeepSeek Harness's file in the person's home folder.</summary>
    public string DeepSeekFile => Path.Combine(Variables["DSH_HOME"]!, "cordis.patch.yml");

    /// <summary>Puts DeepSeek Harness on the PATH, which a bench has only when a test asks for it.</summary>
    public void InstallDeepSeek()
    {
        FakeHarnesses.LayOutDeepSeek(Harnesses);
        File.WriteAllText(Path.Combine(Harnesses, "node.exe"), "the model answers for it");
    }

    /// <summary>The Codex user home.</summary>
    public string CodexHome => Variables["CODEX_HOME"]!;

    /// <summary>Sets keys of the Codex model's entry directly, as a person editing config.toml would, null to remove one.</summary>
    /// <param name="home">The Codex home.</param>
    /// <param name="settings">The keys and their values.</param>
    public static void SetCodexKeys(string home, params (string Key, JsonNode? Value)[] settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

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

    /// <summary>The keys the Codex model's entry holds, beside its command, arguments and environment.</summary>
    /// <returns>The keys and their values as JSON.</returns>
    public Dictionary<string, string> CodexKeys() =>
        CodexModel.LoadServers(CodexHome)["demo"] is JsonObject server
            ? server.Where(pair => pair.Key is not ("command" or "args" or "env")).ToDictionary(pair => pair.Key, pair => pair.Value?.ToJsonString() ?? "null", StringComparer.Ordinal)
            : [];

    /// <inheritdoc/>
    public void Dispose()
    {
        Held.ForEach(held => held.Dispose());
        Scratch.Dispose();
    }
}
