// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.FakeClient;
using RegisterAI.Tests.Harness;

namespace RegisterAI.Tests;

/// <summary>
/// How RegisterAI starts a client and what becomes of it: the job it is in, what reaches
/// it and what does not, and who lives on when RegisterAI ends. The published executable
/// does the starting, so what is measured is what a caller gets.
/// </summary>
/// <remarks>
/// No test here says that anything was fast. A wait ends with <see cref="Tool.Budget"/>,
/// and a process that has to outlive something runs for minutes past it.
/// </remarks>
internal sealed class ClientStartTests
{
    /// <summary>Kill on job close and silent breakaway, and nothing else.</summary>
    private const uint JobLimits = 0x2000 | 0x1000;

    /// <summary>The folder a user-scope call runs in: the profile Windows names, which no variable moves.</summary>
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// Arguments that a start through a shell, a wrong quoting or a wrong encoding would
    /// change: an empty one, blanks of every kind, quotes, backslashes before a quote and
    /// at the end, and the characters cmd.exe and PowerShell read as their own.
    /// </summary>
    private static readonly string[] Awkward =
    [
        "", " ", "two words", " outer blanks ", "tab\there", "line\nbreak", "\u00A0", "a\u2003b",
        "say \"hi\"", "\"", "\"\"", "\\", "\\\\", "trailing\\", "two words trailing\\", "two words trailing\\\\",
        "a\\\"b", "a \\\\\" b", @"\\server\share\x y\", "%PATH%", "%", "100% sure", "^&|<>()!", "$env:PATH", "`", "'single quotes'",
        "D\u00EBmo", "\u65E5\u672C\u8A9E", "\uD83D\uDE00", "--", "-c", "--flag=a b", "a=b;c,d",
    ];

    /// <summary>
    /// Every client RegisterAI starts, for a read, a write and the conversation with
    /// app-server alike, is in a job from its own first look, with exactly the two limits;
    /// it has a console of its own, which has no window; and the only handles it was
    /// given are its three standard ones, although RegisterAI itself was given more.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task EveryClientStartsInAJobWithTwoLimitsAndHoldsOnlyItsThreeHandles()
    {
        using var scratch = Scratch.Create("start-job");
        using var planted = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");
        var handle = (long)planted.ClientSafePipeHandle.DangerousGetHandle();

        sandbox[FirstLook.Variable] = look;

        // The control: a client started the ordinary way is given everything its starter
        // may hand on, the planted handle included, and the look sees that.
        _ = await Child.RunAsync(fakes.Codex, ["mcp", "list", "--json"], Tool.Budget, environment: sandbox);

        var ordinary = (await Look.ReadAsync(look)).Single();

        await Assert.That(ordinary.Inheritable).Contains(handle);
        await Assert.That(ordinary.JobLimits).IsNotEqualTo(JobLimits);

        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--client", "all", "--scope", "user", "--codex-tool-timeout", "700", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        var clients = (await Look.ReadAsync(look)).Skip(1).ToList();

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(string.Join(" | ", clients.Select(client => string.Join(' ', client.Arguments.Where(argument => argument is "add" or "list" or "get" or "app-server")))))
            .IsEqualTo("add | list | add | list | get | app-server | get");

        foreach (var client in clients)
        {
            await Assert.That(client.JobLimits).IsEqualTo(JobLimits);
            await Assert.That(client.OnConsole).IsEqualTo(1u);
            await Assert.That(client.Standard.Distinct().Count()).IsEqualTo(3);
            await Assert.That(string.Join(' ', client.Inheritable.Order())).IsEqualTo(string.Join(' ', client.Standard.Order()));
        }
    }

    /// <summary>
    /// RegisterAI ended from outside while a client runs takes that client along, and a
    /// process the client started lives on: for a command that hangs, and for an
    /// app-server that does not even read its input, so that the end of its input is not
    /// what ends it.
    /// </summary>
    /// <param name="call">The call during which RegisterAI is ended.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("list")]
    [Arguments("app-server")]
    public async Task AClientDiesWithRegisterAIAndWhatItStartedLivesOn(string call)
    {
        using var scratch = Scratch.Create("start-ended");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");
        var left = scratch.In("left-behind.json");

        sandbox[FirstLook.Variable] = look;
        sandbox[StandIn.Variable] = call + "|" + left;

        if (call is "list")
        {
            sandbox[ClientModel.ScriptVariable] = await ScriptAsync(scratch, new JsonObject { ["args"] = new JsonArray("mcp", "list"), ["sleepMs"] = (int)StandIn.Hold.TotalMilliseconds });
        }
        else
        {
            sandbox[AppServerModel.ModeVariable] = "stuck";
        }

        using var tool = Tool.Start(sandbox, ["register", "--name", "demo", "--client", "codex", "--scope", "user", "--codex-tool-timeout", "700", "--timeout", "3600", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        using var standIn = await OtherProcess.LeftBehindAsync(left, fakes.Codex);
        using var client = OtherProcess.Open((await Look.ReadAsync(look))[^1].Pid, fakes.Codex);

        await Assert.That((await Look.ReadAsync(look))[^1].Arguments).Contains(call);
        await Assert.That(client.Running).IsTrue();

        await tool.KillAsync();

        await Assert.That(await client.EndedAsync()).IsTrue();
        await Assert.That(standIn.Running).IsTrue();
    }

    /// <summary>
    /// RegisterAI that runs to its own end leaves alone what a client started, after a
    /// command and after the conversation with app-server alike, and the run is the same
    /// as without it.
    /// </summary>
    /// <param name="call">The call that leaves a process behind.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("list")]
    [Arguments("app-server")]
    public async Task WhatAClientStartedLivesOnWhenRegisterAIIsDone(string call)
    {
        using var scratch = Scratch.Create("start-done");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var left = scratch.In("left-behind.json");

        sandbox[StandIn.Variable] = call + "|" + left;

        using var tool = Tool.Start(sandbox, ["register", "--name", "demo", "--client", "codex", "--scope", "user", "--codex-tool-timeout", "700", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        using var standIn = await OtherProcess.LeftBehindAsync(left, fakes.Codex);
        var run = await tool.EndAsync(Tool.Budget);

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
        await Assert.That(ResultText.Codex(result.GetProperty("after"))).IsEqualTo("approve - 700");
        await Assert.That(standIn.Running).IsTrue();
    }

    /// <summary>
    /// A process that a client left behind with the client's own output in its hands holds
    /// up neither the run nor the end of RegisterAI's output. What that client printed is
    /// not in the document; its exit code is, and the entry is read back.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AProcessThatHoldsAClientsOutputHoldsNothingUp()
    {
        using var scratch = Scratch.Create("start-holding");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var left = scratch.In("left-behind.json");

        sandbox[StandIn.Variable] = "add|" + left + "|holding";

        using var tool = Tool.Start(sandbox, ["register", "--name", "demo", "--client", "codex", "--scope", "user", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        using var standIn = await OtherProcess.LeftBehindAsync(left, fakes.Codex);
        var run = await tool.EndAsync(Tool.Budget);

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(run.TimedOut).IsFalse();
        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
        await Assert.That(result.GetProperty("ran")[1].GetProperty("exitCode").GetInt32()).IsEqualTo(0);
        await Assert.That(standIn.Running).IsTrue();
    }

    /// <summary>
    /// A program the suite starts while a client's start holds the client's ends of its
    /// pipes as inheritable gets none of them: its start waits until they are closed, and
    /// the client's output ends when the client does. The suite's starts hand their program
    /// every handle this process may hand on, so one made inside that moment would hold the
    /// client's output open for as long as it runs, and the reading would give up after
    /// <see cref="ClientProcess.AfterTheEnd"/> with nothing read: seen on 2026-12-21 in 3
    /// of 40 runs beside such starts, which no thread of the pool waited on.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AProgramStartedBesideAClientsStartHoldsNoneOfItsPipes()
    {
        using var scratch = Scratch.Create("start-beside");
        var fakes = FakeClients.Install(scratch);
        var environment = Tool.Sandbox(scratch).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        var script = scratch.In("script.json");
        var beside = new StrongBox<Task<RunningChild>?>();
        var startedInside = false;

        environment[ClientModel.ScriptVariable] = script;
        await File.WriteAllTextAsync(script, new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["args"] = new JsonArray("mcp", "list"), ["exitCode"] = 0, ["stdout"] = "Demo\n" }) }.ToJsonString());

        // The stand-in holds whatever it inherited for minutes. It is started from another
        // thread, as a test beside this one starts its programs, and given a second to start
        // while the client's ends can be inherited; a start that waits for them to close
        // takes the whole second and starts after. A bounded wait never runs the start on
        // this thread, which holds the lock and would enter it again.
        ClientProcess.Watch.Value = new ClientProcess.StartWatch
        {
            WhileInheritable = () =>
            {
                beside.Value = Task.Run(() => Child.Start(fakes.Codex, [AppServerModel.StandInArgument]));
                startedInside = beside.Value.Wait(TimeSpan.FromSeconds(1));
            },
        };

        try
        {
            var ran = await new ProcessRunner().RunAsync(fakes.Codex, ["mcp", "list"], scratch.Folder, environment, Tool.Budget);

            await Assert.That(beside.Value is not null).IsTrue();
            await Assert.That(startedInside).IsFalse();
            await Assert.That(ran.Printed).IsEqualTo("Demo");
            await Assert.That(ran.Output).IsEqualTo("Demo");
        }
        finally
        {
            ClientProcess.Watch.Value = null;

            if (beside.Value is { } started)
            {
                (await started).Dispose();
            }
        }
    }

    /// <summary>
    /// Every argument reaches the client as it was given, and the command line Windows
    /// holds for the client is the one an ordinary start with the same argument list
    /// makes, to the character.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task EveryArgumentReachesTheClientUnchanged()
    {
        using var scratch = Scratch.Create("start arguments");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");

        sandbox[FirstLook.Variable] = look;

        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--client", "codex", "--scope", "user", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe", .. Awkward]);
        var add = (await Look.ReadAsync(look)).Single(client => client.Arguments is ["mcp", "add", ..]);

        using (var document = Tool.Document(run))
        {
            await Assert.That(run.ExitCode).IsEqualTo(0);
            await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("action").GetString()).IsEqualTo("added");
        }

        await Assert.That(Quoted(add.Arguments)).IsEqualTo(Quoted(["mcp", "add", "demo", "--", @"C:\Apps\Demo\demo-mcp.exe", .. Awkward]));

        _ = await Child.RunAsync(fakes.Codex, add.Arguments, Tool.Budget, environment: sandbox);

        await Assert.That(add.CommandLine).IsEqualTo((await Look.ReadAsync(look))[^1].CommandLine);
    }

    /// <summary>
    /// A batch file named with <c>--client-exe</c> is a usage error, and nothing is started:
    /// cmd.exe would change the arguments on the way, and what the file starts would leave
    /// the client's job. The extension counts in capitals as well, and with the dot after it
    /// that Windows drops from a name. The error names the file and says to name the
    /// program it runs.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task ABatchFileNamedWithClientExeIsAUsageErrorAndNothingIsStarted()
    {
        using var scratch = Scratch.Create("start-batch");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");
        var folder = Path.GetDirectoryName(fakes.Codex)!;

        string[][] verbs = [["status"], ["register", "--", @"C:\Apps\R&D\demo.exe"]];

        sandbox[FirstLook.Variable] = look;

        foreach (var (client, file, named) in new[]
        {
            ("codex", "codex.cmd", "codex.cmd"),
            ("codex", "codex.bat", "codex.bat"),
            ("codex", "CODEX2.CMD", "CODEX2.CMD"),
            ("codex", "codex3.cmd", "codex3.cmd."),
            ("claude-code", "claude.cmd", "claude.cmd"),
        })
        {
            var given = Path.Combine(folder, named);

            await File.WriteAllTextAsync(Path.Combine(folder, file), $"@\"%~dp0{(client is "codex" ? "codex" : "claude")}.exe\" %*\r\n");

            foreach (var verb in verbs)
            {
                var run = await Tool.RunAsync(sandbox, [verb[0], "--name", "demo", "--client", client, "--scope", "user", "--client-exe", client + "=" + given, .. verb[1..]]);

                using var document = Tool.Document(run);

                await Assert.That(run.ExitCode).IsEqualTo(2);
                await Assert.That(document.RootElement.GetProperty("error").GetString())
                    .IsEqualTo($"--client-exe {client}= '{given}' is a batch file, which RegisterAI does not run: cmd.exe would change the arguments on the way, and what the file starts would not end with RegisterAI. Name the program it runs.");
                await Assert.That(document.RootElement.GetProperty("results").GetArrayLength()).IsEqualTo(0);
            }
        }

        await Assert.That(File.Exists(look)).IsFalse();
    }

    /// <summary>
    /// The client's environment is RegisterAI's own, and for a Codex project entry the
    /// same with <c>CODEX_HOME</c> changed and nothing else. It runs in the profile
    /// folder at either scope, but for the app-server that writes a project entry's
    /// settings: that one runs in the scratch home holding the copy of the project's
    /// config.toml, which is its <c>CODEX_HOME</c>, so that no folder around it is read as
    /// a project of its own.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheClientGetsRegisterAIsEnvironmentWithOneVariableChanged()
    {
        using var scratch = Scratch.Create("start-environment");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");
        var project = Directory.CreateDirectory(scratch.In("repo")).FullName;

        sandbox[FirstLook.Variable] = look;
        sandbox["DEMO_VALUE"] = "d\u00EBmo = \"x\" %PATH%";

        // What an ordinary start hands on, with CODEX_HOME as RegisterAI gets it and as a
        // project entry needs it.
        _ = await Child.RunAsync(fakes.Codex, ["mcp", "list", "--json"], Tool.Budget, environment: sandbox);
        _ = await Child.RunAsync(fakes.Codex, ["mcp", "list", "--json"], Tool.Budget, environment: new Dictionary<string, string?>(sandbox) { ["CODEX_HOME"] = Path.Combine(project, ".codex") });

        var user = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--client", "codex", "--scope", "user", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        var before = (await Look.ReadAsync(look)).Count;
        var projectRun = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--client", "codex", "--scope", "project", "--project", project, .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        var looks = await Look.ReadAsync(look);

        await Assert.That(user.ExitCode).IsEqualTo(0);
        await Assert.That(projectRun.ExitCode).IsEqualTo(0);
        await Assert.That(before).IsGreaterThan(2);
        await Assert.That(looks.Count).IsGreaterThan(before);
        await Assert.That(looks[0].Environment["CODEX_HOME"]).IsNotEqualTo(looks[1].Environment["CODEX_HOME"]);
        await Assert.That(looks[0].Environment.ContainsKey("DEMO_VALUE")).IsTrue();
        await Assert.That(looks.Skip(before).Count(inScratchHome)).IsEqualTo(1);

        for (var index = 2; index < looks.Count; index++)
        {
            if (index >= before && inScratchHome(looks[index]))
            {
                var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(looks[index].Directory)))[..16];

                await Assert.That(Differences(looks[index].Environment, looks[1].Environment)).IsEqualTo("CODEX_HOME");
                await Assert.That(looks[index].Environment["CODEX_HOME"]).IsEqualTo(digest);
                await Assert.That(Path.GetDirectoryName(looks[index].Directory)).IsEqualTo(sandbox["TEMP"]);
                await Assert.That(Path.GetFileName(looks[index].Directory)).StartsWith("registerai-codex-");
                continue;
            }

            await Assert.That(Differences(looks[index].Environment, looks[index < before ? 0 : 1].Environment)).IsEmpty();
            await Assert.That(looks[index].Directory).IsEqualTo(Profile);
        }

        static bool inScratchHome(Look look) => look.Arguments.Contains("app-server");
    }

    /// <summary>
    /// A client's standard input is at its end from the start: a client that reads it to
    /// the end before it answers gets nothing and goes on.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AClientThatReadsItsInputFindsTheEndOfIt()
    {
        using var scratch = Scratch.Create("start-input");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);

        sandbox[ClientModel.ScriptVariable] = await ScriptAsync(scratch, new JsonObject { ["args"] = new JsonArray("mcp", "list"), ["stdout"] = "[]\n", ["readsInput"] = true });

        var run = await Tool.RunAsync(sandbox, ["status", "--name", "demo", "--client", "codex", .. fakes.Arguments]);

        using var document = Tool.Document(run);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("state").GetString()).IsEqualTo("absent");
    }

    /// <summary>
    /// What a client prints arrives whole from both of its streams, as UTF-8, however much
    /// it is, with the client's own exit code. Each stream here is many times what a pipe
    /// holds, so a stream that was read only after the other would stop the client.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WhatAClientPrintsArrivesWholeFromBothStreams()
    {
        using var scratch = Scratch.Create("start-output");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var output = string.Concat(Enumerable.Repeat("D\u00EBmo \u65E5\u672C\u8A9E ", 20000)) + "end of output";
        var error = string.Concat(Enumerable.Repeat("\u00E9rror \uD83D\uDE00 ", 20000)) + "end of error";

        sandbox[ClientModel.ScriptVariable] = await ScriptAsync(scratch, new JsonObject { ["args"] = new JsonArray("mcp", "add"), ["exitCode"] = 5, ["stdout"] = output, ["stderr"] = error });

        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--client", "codex", "--scope", "user", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(result.GetProperty("ran")[1].GetProperty("exitCode").GetInt32()).IsEqualTo(5);
        await Assert.That(result.GetProperty("said").GetString() == output + "\n" + error).IsTrue();
    }

    /// <summary>
    /// Output that is not UTF-8 makes the command that printed it a failed one, reported
    /// where a failure of that command is reported, and RegisterAI goes on: the entries'
    /// read is unreadable and the run refused, a write failed, the settings' read leaves
    /// them not known, and the conversation stops at that line, so its settings are not
    /// set. Each message names the client. What was printed is read to its end, more than
    /// a pipe holds, with U+FFFD for what is not UTF-8.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task OutputThatIsNotUtf8IsAFailureOfTheCommandThatPrintedIt()
    {
        using var scratch = Scratch.Create("start-not-utf8");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var script = scratch.In("script.json");
        var many = string.Concat(Enumerable.Repeat("D\u00EBmo ", 30000));
        var file = scratch.In("demo-mcp.exe");
        string[] codex = ["--name", "demo", "--client", "codex", "--scope", "user", .. fakes.Arguments];
        string[] server = ["--", file];

        // The runs' results, after a script that answers one command in Latin-1.
        async Task<(int ExitCode, JsonElement Result)> run(string[] arguments, params string[] command)
        {
            await File.WriteAllTextAsync(script, new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["args"] = new JsonArray([.. command.Select(part => JsonValue.Create(part))]), ["stdout"] = many, ["stderr"] = "caf\u00E9\n", ["latin1"] = true }) }.ToJsonString());

            var done = await Tool.RunAsync(sandbox, arguments);
            using var document = Tool.Document(done);
            var results = document.RootElement.GetProperty("results");

            await Assert.That(results.GetArrayLength()).IsEqualTo(1).Because(done.Output);

            return (done.ExitCode, results[0].Clone());
        }

        await File.WriteAllTextAsync(file, "a server");
        sandbox[ClientModel.ScriptVariable] = script;

        var (listed, list) = await run(["status", .. codex], "mcp", "list");

        await Assert.That(listed).IsEqualTo(4);
        await Assert.That(list.GetProperty("state").GetString()).IsEqualTo("unreadable");
        await Assert.That(list.GetProperty("error").GetString()!).StartsWith("'codex mcp list --json' printed output that is not UTF-8, saying: D\uFFFDmo D\uFFFDmo");
        await Assert.That(list.GetProperty("error").GetString()!).EndsWith(", so what Codex has registered is not known.");

        foreach (var (client, arguments) in new[] { ("codex.exe", codex), ("claude.exe", [.. codex.Select(part => part is "codex" ? "claude-code" : part)]) })
        {
            var (wrote, add) = await run(["register", .. arguments, .. server], "mcp", "add");

            await Assert.That(wrote).IsEqualTo(1);
            await Assert.That(add.GetProperty("action").GetString()).IsEqualTo("failed");
            await Assert.That(add.GetProperty("error").GetString()).IsEqualTo($"{client} printed output that is not UTF-8 while writing the entry. What it printed is in 'said'.");
            await Assert.That(add.GetProperty("said").GetString() == many.Replace('\u00EB', '\uFFFD').Trim() + "\ncaf\uFFFD").IsTrue();
        }

        sandbox.Remove(ClientModel.ScriptVariable);

        var (registered, _) = await run(["register", .. codex, .. server], "none");

        await Assert.That(registered).IsEqualTo(0);

        sandbox[ClientModel.ScriptVariable] = script;

        var (read, get) = await run(["status", .. codex, .. server], "-c", "mcp_servers.demo.enabled=true", "mcp", "get");

        await Assert.That(read).IsEqualTo(0);
        await Assert.That(get.GetProperty("state").GetString()).IsEqualTo("ours");
        await Assert.That(ResultText.Codex(get)).StartsWith("unread: 'codex mcp get demo' printed output that is not UTF-8, saying: D\uFFFDmo");

        sandbox.Remove(ClientModel.ScriptVariable);
        sandbox[AppServerModel.ModeVariable] = "latin1";

        var (talked, talk) = await run(["register", .. codex, "--codex-tool-timeout", "700", .. server], "none");

        await Assert.That(talked).IsEqualTo(0);
        await Assert.That(talk.GetProperty("action").GetString()).IsEqualTo("none");
        await Assert.That(ResultText.Ran(talk)).IsEqualTo("list get app-server get");
        await Assert.That(ResultText.Codex(talk.GetProperty("after"))).IsEqualTo("approve - -");
        await Assert.That(ResultText.Advice(talk, "codex-settings-not-set")).IsEqualTo(
            "Codex did not take this setting for the entry, which is registered as it reads: tool_timeout_sec asked 700, reads not set: 'codex app-server' printed output that is not UTF-8.");
    }

    /// <summary>
    /// A client's standard output is UTF-8 or it is not, whatever mark it starts with: a
    /// UTF-8 mark at the very start is skipped, and a mark for UTF-16, at the start or in a
    /// later read, is two bytes that are not UTF-8, so the command failed. Its standard
    /// error decides nothing and is said as it is, a mark at its start skipped and U+FFFD for
    /// each byte that is not UTF-8. What a reading parses is the standard output alone.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AMarkMakesNoOutputAnotherEncodingAndStandardErrorDecidesNothing()
    {
        using var scratch = Scratch.Create("start-marks");
        var fakes = FakeClients.Install(scratch);
        var environment = Tool.Sandbox(scratch).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        var script = scratch.In("script.json");
        var seen = new List<string>();
        var meant = new List<string>();

        static string hex(string text, Encoding encoding) => Convert.ToHexString(encoding.GetBytes(text));

        environment[ClientModel.ScriptVariable] = script;

        // The bytes each command writes to its two streams, in hex with a '|' where it
        // pauses, then whether it printed UTF-8, what it printed and what it said.
        foreach (var (output, error, utf8, printed, said) in new (string, string?, bool, string, string)[]
        {
            (hex("Demo\n", Encoding.UTF8), null, true, "Demo", "Demo"),
            ("EFBBBF" + hex("Demo\n", Encoding.UTF8), null, true, "Demo", "Demo"),
            ("EFBBBF44EB6D6F0A", null, false, "D\uFFFDmo", "D\uFFFDmo"),
            ("FFFE" + hex("Demo", Encoding.Unicode), null, false, "\uFFFD\uFFFDD\0e\0m\0o\0", "\uFFFD\uFFFDD\0e\0m\0o\0"),
            ("FEFF" + hex("Demo", Encoding.BigEndianUnicode), null, false, "\uFFFD\uFFFD\0D\0e\0m\0o", "\uFFFD\uFFFD\0D\0e\0m\0o"),
            ("7B|FFFE" + hex("Demo", Encoding.Unicode), null, false, "{\uFFFD\uFFFDD\0e\0m\0o\0", "{\uFFFD\uFFFDD\0e\0m\0o\0"),
            ("5B5D", "EFBBBF" + hex("warn\n", Encoding.UTF8), true, "[]", "[]\nwarn"),
            ("5B5D", "636166E90A", true, "[]", "[]\ncaf\uFFFD"),
            ("5B5D", "FFFE" + hex("hi", Encoding.Unicode), true, "[]", "[]\n\uFFFD\uFFFDh\0i\0"),
        })
        {
            await File.WriteAllTextAsync(script, new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["args"] = new JsonArray("mcp", "list"), ["exitCode"] = 0, ["stdoutBytes"] = output, ["stderrBytes"] = error }) }.ToJsonString());

            var ran = await new ProcessRunner().RunAsync(fakes.Codex, ["mcp", "list"], scratch.Folder, environment, Tool.Budget);

            seen.Add(Quoted([output, error ?? "-", ran.Succeeded ? "succeeded" : "failed", ran.NotUtf8 ? "not UTF-8" : "UTF-8", ran.Printed, ran.Output]));
            meant.Add(Quoted([output, error ?? "-", utf8 ? "succeeded" : "failed", utf8 ? "UTF-8" : "not UTF-8", printed, said]));
        }

        await Assert.That(string.Join('\n', seen)).IsEqualTo(string.Join('\n', meant));
    }

    /// <summary>
    /// A conversation's output ends at its first line that is not UTF-8, and not a line
    /// before it, also when that line came in the same read as the lines before it. A line
    /// is not UTF-8 when it holds U+FFFD for a byte that was not, a sequence its own line
    /// feed cuts off among them; a U+FFFD the client wrote is a character like any other.
    /// Once the output has ended it stays ended. A UTF-8 mark at the very start is skipped,
    /// and a mark for UTF-16 is not UTF-8.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AConversationEndsAtItsFirstLineThatIsNotUtf8AndNotBefore()
    {
        using var scratch = Scratch.Create("start-lines");
        var fakes = FakeClients.Install(scratch);
        var environment = Tool.Sandbox(scratch).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        var script = scratch.In("script.json");
        var seen = new List<string>();
        var meant = new List<string>();

        static string hex(string text, Encoding encoding) => Convert.ToHexString(encoding.GetBytes(text));

        environment[ClientModel.ScriptVariable] = script;

        // The bytes each client writes in one go, then whether they were UTF-8 and the
        // lines the talk gets before the end.
        foreach (var (output, utf8, lines) in new (string, bool, string[])[]
        {
            (hex("line1\nD", Encoding.UTF8) + "EB" + hex("mo\nline3\n", Encoding.UTF8), false, ["line1"]),
            (hex("line1\nD", Encoding.UTF8) + "C3" + hex("\nline3\n", Encoding.UTF8), false, ["line1"]),
            (hex("line1\n", Encoding.UTF8) + "EFBFBD" + hex("\nline3\n", Encoding.UTF8), true, ["line1", "\uFFFD", "line3"]),
            ("EFBBBF" + hex("line1\nline2\n", Encoding.UTF8), true, ["line1", "line2"]),
            ("FFFE" + hex("line1\n", Encoding.Unicode), false, []),
        })
        {
            await File.WriteAllTextAsync(script, new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["args"] = new JsonArray("mcp", "list"), ["exitCode"] = 0, ["stdoutBytes"] = output }) }.ToJsonString());

            var received = new List<string>();
            var outcome = await new ProcessConverser().ConverseAsync(
                fakes.Codex,
                ["mcp", "list"],
                scratch.Folder,
                environment,
                Tool.Budget,
                async (conversation, token) =>
                {
                    // On past the end, to see that it stays there.
                    for (var ends = 0; ends < 3 && received.Count < 10;)
                    {
                        var line = await conversation.ReceiveAsync(token);

                        received.Add(line ?? "(end)");
                        ends += line is null ? 1 : 0;
                    }
                });

            seen.Add(Quoted([output, outcome.NotUtf8 ? "not UTF-8" : "UTF-8", .. received]));
            meant.Add(Quoted([output, utf8 ? "UTF-8" : "not UTF-8", .. lines, "(end)", "(end)", "(end)"]));
        }

        await Assert.That(string.Join('\n', seen)).IsEqualTo(string.Join('\n', meant));
    }

    /// <summary>
    /// What a client writes to its standard error fails none of its commands and answers
    /// none of RegisterAI's questions, and it is said as it is. A list that warns there, in
    /// UTF-8 or not, reads as the list it printed; a get that writes a line there that looks
    /// like one of its settings is read from its standard output; and an app-server that
    /// warns there in Latin-1 and then says nothing did not answer in time.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task WhatAClientWritesToItsStandardErrorFailsNothingAndAnswersNothing()
    {
        using var scratch = Scratch.Create("start-stderr");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var script = scratch.In("script.json");
        var file = scratch.In("demo-mcp.exe");
        var warning = "WARN codex_core::config: unknown feature key in config: caf\u00E9\n";
        string[] codex = ["--name", "demo", "--client", "codex", "--scope", "user", .. fakes.Arguments];

        // The run's one result, after a script that answers one command with this output
        // and this error.
        async Task<(int ExitCode, JsonElement Result)> run(string[] arguments, string[] command, string output, string error, bool latin1)
        {
            await File.WriteAllTextAsync(script, new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["args"] = new JsonArray([.. command.Select(part => JsonValue.Create(part))]), ["stdout"] = output, ["stderr"] = error, ["latin1"] = latin1 }) }.ToJsonString());

            var done = await Tool.RunAsync(sandbox, arguments);
            using var document = Tool.Document(done);
            var results = document.RootElement.GetProperty("results");

            await Assert.That(results.GetArrayLength()).IsEqualTo(1).Because(done.Output);

            return (done.ExitCode, results[0].Clone());
        }

        await File.WriteAllTextAsync(file, "a server");
        sandbox[ClientModel.ScriptVariable] = script;

        // Each arm as one line, so that a failure shows all of them.
        var seen = new List<string>();
        var meant = new List<string>();

        foreach (var latin1 in new[] { false, true })
        {
            var (listed, list) = await run(["status", .. codex], ["mcp", "list"], "[]\n", warning, latin1);

            seen.Add(Quoted([$"list, {(latin1 ? "Latin-1" : "UTF-8")}", list.GetProperty("state").GetString()!, list.GetProperty("error").ToString(), $"exit {listed}"]));
            meant.Add(Quoted([$"list, {(latin1 ? "Latin-1" : "UTF-8")}", "absent", string.Empty, "exit 0"]));
        }

        sandbox.Remove(ClientModel.ScriptVariable);

        var (registered, _) = await run(["register", .. codex, "--codex-tool-timeout", "700", "--", file], ["none"], string.Empty, string.Empty, latin1: false);

        await Assert.That(registered).IsEqualTo(0);

        sandbox[ClientModel.ScriptVariable] = script;

        var shown = $"demo\n  enabled: true\n  transport: stdio\n  command: {file}\n  args: -\n  cwd: -\n  env: -\n  tool_timeout_sec: 700\n  default_tools_approval_mode: approve\n  remove: codex mcp remove demo\n";
        var (read, get) = await run(["status", .. codex, "--", file], ["-c", "mcp_servers.demo.enabled=true", "mcp", "get"], shown, "WARN codex_core::config: an older value is ignored:\n  tool_timeout_sec: 5\n", latin1: false);

        seen.Add(Quoted(["get", ResultText.Codex(get), $"exit {read}"]));
        meant.Add(Quoted(["get", "approve - 700", "exit 0"]));

        sandbox.Remove(ClientModel.ScriptVariable);
        sandbox[AppServerModel.ModeVariable] = "warn-stuck";

        var (talked, talk) = await run(["register", .. codex, "--codex-tool-timeout", "800", "--timeout", "10", "--", file], ["none"], string.Empty, string.Empty, latin1: false);

        seen.Add(Quoted(["app-server", ResultText.Advice(talk, "codex-settings-not-set") ?? "no advice", $"exit {talked}"]));
        meant.Add(Quoted(["app-server", "Codex did not take this setting for the entry, which is registered as it reads: tool_timeout_sec asked 800, reads not known: 'codex app-server' did not answer in time and was stopped, saying: WARN codex_core::config: unknown feature key in config: caf\uFFFD.", "exit 0"]));

        await Assert.That(string.Join('\n', seen)).IsEqualTo(string.Join('\n', meant));
    }

    /// <summary>
    /// A read in a conversation ends with its token while the client runs on and says
    /// nothing, and the conversation goes on from there: its input is ended, and the
    /// client exits by itself.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AReadThatWaitsEndsWithItsToken()
    {
        using var scratch = Scratch.Create("start-token");
        var fakes = FakeClients.Install(scratch);
        var environment = Tool.Sandbox(scratch).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        var ended = false;

        environment[AppServerModel.ModeVariable] = "silent";

        var outcome = await new ProcessConverser().ConverseAsync(
            fakes.Codex,
            CodexAppServer.Arguments,
            scratch.Folder,
            environment,
            TimeSpan.FromHours(1),
            async (conversation, whole) =>
            {
                using var own = CancellationTokenSource.CreateLinkedTokenSource(whole);
                own.CancelAfter(TimeSpan.FromMilliseconds(300));

                try
                {
                    _ = await conversation.ReceiveAsync(own.Token).WaitAsync(Tool.Budget, CancellationToken.None);
                }
                catch (OperationCanceledException)
                {
                    ended = true;
                }
            });

        await Assert.That(ended).IsTrue();
        await Assert.That(outcome.TimedOut).IsFalse();
        await Assert.That(outcome.ExitCode).IsEqualTo(0);
    }

    /// <summary>
    /// A start that fails says what an ordinary start of the same file says, in Windows'
    /// own words, for a command and for a conversation: a file that is not there, one this
    /// account may not run or may not read, one somebody holds open for himself, a folder
    /// to run in that is not there, and a command line longer than Windows takes. A file
    /// that is not a program is never handed to Windows, by RegisterAI or by this test:
    /// <see cref="AFileThatIsNotAWindowsProgramIsNeverHandedToWindows"/> holds that.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AStartThatFailsSaysWhatAnOrdinaryStartSays()
    {
        using var scratch = Scratch.Create("start-fails");
        var folder = Directory.CreateDirectory(scratch.In("clients")).FullName;

        string file(string name)
        {
            var path = Path.Combine(folder, name);
            File.Copy(FakeClients.Executable, path);

            return path;
        }

        var held = file("held.exe");
        var program = file("program.exe");

        await using var holding = new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        foreach (var (executable, directory, arguments) in new[]
        {
            (Path.Combine(folder, "missing.exe"), folder, Array.Empty<string>()),
            (Deny(file("no-execute.exe"), FileSystemRights.ExecuteFile), folder, []),
            (Deny(file("no-read.exe"), FileSystemRights.ReadData), folder, []),
            (held, folder, []),
            (program, Path.Combine(folder, "missing"), []),
            (program, folder, [new string('x', 40000)]),
        })
        {
            var expected = Ordinary(executable, directory, arguments);
            var ran = await new ProcessRunner().RunAsync(executable, arguments, directory, new Dictionary<string, string>(), Tool.Budget);
            var talked = await new ProcessConverser().ConverseAsync(executable, arguments, directory, new Dictionary<string, string>(), Tool.Budget, (_, _) => Task.CompletedTask);

            await Assert.That(ran).IsEqualTo(RunOutcome.NotStarted(expected));
            await Assert.That(talked).IsEqualTo(RunOutcome.NotStarted(expected));
        }
    }

    /// <summary>
    /// A batch file and a file that is not a Windows program are refused before Windows is
    /// asked for them, for a command and for a conversation: cmd.exe would read a batch
    /// file's arguments a second time, and for a file that is not a program Windows may put
    /// up its dialog for a 16-bit application and wait for a person. A program starts with
    /// <c>MZ</c> and has <c>PE\0\0</c> where the four bytes at 0x3C point. Refused are a
    /// shell script where npm keeps Claude Code until its install script has run, a text
    /// file, an empty file, a DOS header that points at a 16-bit header and one that points
    /// past the end, a batch file named by its main stream and by a name that keeps its dot,
    /// and a batch file by name, in capitals and with the dot Windows drops. A program and an
    /// app execution alias, which cannot be opened to be read, get as far as the ask. Every
    /// ask here is counted and not made, so none of these files reaches Windows, also where
    /// the refusal is missing.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AFileThatIsNotAWindowsProgramIsNeverHandedToWindows()
    {
        using var scratch = Scratch.Create("start-not-a-program");
        var folder = Directory.CreateDirectory(scratch.In("clients")).FullName;
        var program = Path.Combine(folder, "program.exe");
        var batch = Encoding.ASCII.GetBytes("@echo off\r\nexit /b 7\r\n");

        // A name that ends with a dot can only be made, and removed, past Windows' own
        // reading of the path.
        var kept = @"\\?\" + Path.Combine(folder, "kept.cmd") + ".";

        File.Copy(FakeClients.Executable, program);
        await File.WriteAllBytesAsync(kept, batch);

        async Task<string> write(string name, byte[] bytes)
        {
            var path = Path.Combine(folder, name);
            await File.WriteAllBytesAsync(path, bytes);

            return path;
        }

        // A DOS header whose four bytes at 0x3C point at what follows it, or past the end.
        static byte[] dos(uint pointer, string after)
        {
            var header = new byte[64];
            header[0] = (byte)'M';
            header[1] = (byte)'Z';
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x3C), pointer);

            return [.. header, .. Encoding.ASCII.GetBytes(after)];
        }

        // One start of each kind, with the asks of Windows it got to, counted and not made.
        async Task<(string? Failure, string Starts, RunOutcome Ran, RunOutcome Talked)> start(string executable)
        {
            var watch = new ClientProcess.StartWatch { OnlyCounts = true };
            ClientProcess.Watch.Value = watch;

            try
            {
                using var client = ClientProcess.Start(executable, [], folder, new Dictionary<string, string>(), out var failure);
                var ran = await new ProcessRunner().RunAsync(executable, [], folder, new Dictionary<string, string>(), Tool.Budget);
                var talked = await new ProcessConverser().ConverseAsync(executable, [], folder, new Dictionary<string, string>(), Tool.Budget, (_, _) => Task.CompletedTask);

                return (failure, string.Join(' ', watch.Starts.Select(job => job ? "job" : "alone")), ran, talked);
            }
            finally
            {
                ClientProcess.Watch.Value = null;
            }
        }

        try
        {
            var refusals = new List<(string File, string Said)>();

            foreach (var file in new[]
            {
                await write("claude.exe", Encoding.ASCII.GetBytes("#!/bin/sh\nexec node \"$(dirname \"$0\")/../cli.js\" \"$@\"\n")),
                await write("text.exe", Encoding.ASCII.GetBytes("not a program")),
                await write("empty.exe", []),
                await write("sixteen.exe", dos(64, "NE\0\0")),
                await write("short.exe", dos(4096, "PE\0\0")),
                await write("stream.cmd", batch) + "::$DATA",
                kept,
            })
            {
                refusals.Add((file, $"'{file}' is not a Windows program."));
            }

            foreach (var file in new[] { await write("codex.cmd", batch), await write("CODEX2.BAT", batch), await write("codex3.cmd", batch) + "." })
            {
                refusals.Add((file, $"'{file}' is a batch file, which RegisterAI does not start: cmd.exe would change the arguments on the way."));
            }

            foreach (var (file, said) in refusals)
            {
                var (failure, starts, ran, talked) = await start(file);

                await Assert.That(starts).IsEmpty();
                await Assert.That(failure).IsEqualTo(said);
                await Assert.That(ran).IsEqualTo(RunOutcome.NotStarted(said));
                await Assert.That(talked).IsEqualTo(RunOutcome.NotStarted(said));
            }

            await Assert.That((await start(program)).Starts).IsEqualTo("job job job");
            await Assert.That((await start(AppAliases.PowerShell())).Starts).IsEqualTo("job job job");
        }
        finally
        {
            File.Delete(kept);
        }
    }

    /// <summary>
    /// An app execution alias, which Windows refuses to start into a job, is started
    /// without the job list: the program behind it answers. The client here is a console
    /// program that does not know the call, so what comes back is its own refusal.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnAppExecutionAliasIsStartedAndTheProgramBehindItAnswers()
    {
        using var scratch = Scratch.Create("start-alias");
        var alias = AppAliases.Require();

        var run = await Tool.RunAsync(Tool.Sandbox(scratch), "status", "--name", "demo", "--client", "codex", "--client-exe", "codex=" + alias);

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(result.GetProperty("state").GetString()).IsEqualTo("unreadable");
        await Assert.That(result.GetProperty("error").GetString()!).StartsWith("'codex mcp list --json' exited ");
    }

    /// <summary>
    /// A client started through an app execution alias joins the job right after its
    /// start: from its own look it is in a job with exactly the two limits, and it ends
    /// when the job closes, which is what RegisterAI's end does to the job. The client is
    /// PowerShell, told to write down what it sees and then to wait for ten minutes.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AClientStartedThroughAnAliasJoinsTheJobAndEndsWithIt()
    {
        using var scratch = Scratch.Create("start-alias-job");
        var alias = AppAliases.PowerShell();
        var seen = scratch.In("seen.txt");
        var script = string.Join("; ",
            "$kernel = Add-Type -PassThru -Namespace Look -Name Job -MemberDefinition '[DllImport(\"kernel32.dll\")] public static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result); [DllImport(\"kernel32.dll\")] public static extern bool QueryInformationJobObject(IntPtr job, int informationClass, byte[] information, int length, IntPtr returned);'",
            "$in = $false",
            "$null = $kernel::IsProcessInJob([IntPtr]::new(-1), [IntPtr]::Zero, [ref]$in)",
            "$limits = [byte[]]::new(144)",
            "$flags = if ($in -and $kernel::QueryInformationJobObject([IntPtr]::Zero, 9, $limits, 144, [IntPtr]::Zero)) { [BitConverter]::ToUInt32($limits, 16) } else { 0 }",
            $"Set-Content -LiteralPath '{seen}.partial' -Value \"$PID $flags $([Environment]::ProcessPath)\"",
            $"Move-Item -LiteralPath '{seen}.partial' -Destination '{seen}'",
            "Start-Sleep -Seconds 600");

        var client = ClientProcess.Start(alias, ["-NoProfile", "-NonInteractive", "-Command", script], scratch.Folder, new Dictionary<string, string>(), out var failure);

        await Assert.That(failure).IsNull();

        using (client)
        {
            using (var limit = new CancellationTokenSource(Tool.Budget))
            {
                while (!File.Exists(seen))
                {
                    await Task.Delay(50, limit.Token);
                }
            }

            var look = (await File.ReadAllTextAsync(seen)).Trim().Split(' ', 3);
            using var started = OtherProcess.Open(int.Parse(look[0], CultureInfo.InvariantCulture), look[2]);

            await Assert.That(uint.Parse(look[1], CultureInfo.InvariantCulture)).IsEqualTo(JobLimits);

            client!.Dispose();

            await Assert.That(await started.EndedAsync()).IsTrue();
        }
    }

    /// <summary>
    /// A start refused with access denied is tried again without the job only when the
    /// file itself is not denied. An app execution alias, which Windows refuses to start
    /// into a job, is tried again; a file this account may not run or may not read is not,
    /// so its failure keeps its meaning. What is counted is each ask of Windows for a
    /// client, with whether the job came with it, because a start Windows refused leaves
    /// nothing to see from outside.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task OnlyAFileThisAccountMayRunIsTriedAgainWithoutTheJob()
    {
        using var scratch = Scratch.Create("start-denied-or-alias");
        var fakes = FakeClients.Install(scratch);
        var folder = Path.GetDirectoryName(fakes.Codex)!;
        var sandbox = Tool.Sandbox(scratch).ToDictionary(pair => pair.Key, pair => pair.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        string file(string name)
        {
            var path = Path.Combine(folder, name);
            File.Copy(FakeClients.Executable, path);

            return path;
        }

        // The asks of Windows for one start, and whether it started. A client that did is
        // let go of when it has ended.
        async Task<(string Starts, bool Started)> start(string executable, params string[] arguments)
        {
            var watch = new ClientProcess.StartWatch();
            ClientProcess.Watch.Value = watch;

            try
            {
                using var client = ClientProcess.Start(executable, arguments, scratch.Folder, sandbox, out _);
                using var limit = new CancellationTokenSource(Tool.Budget);

                if (client is not null)
                {
                    _ = await client.EndAsync(limit.Token);
                }

                return (string.Join(' ', watch.Starts.Select(job => job ? "job" : "alone")), client is not null);
            }
            finally
            {
                ClientProcess.Watch.Value = null;
            }
        }

        var noExecute = Deny(file("no-execute.exe"), FileSystemRights.ExecuteFile);
        var noRead = Deny(file("no-read.exe"), FileSystemRights.ReadData);

        await Assert.That(ClientProcess.IsDenied(noExecute)).IsTrue();
        await Assert.That(ClientProcess.IsDenied(noRead)).IsTrue();
        await Assert.That(ClientProcess.IsDenied(AppAliases.Require())).IsFalse();
        await Assert.That(ClientProcess.IsDenied(file("program.exe"))).IsFalse();
        await Assert.That(ClientProcess.IsDenied(Path.Combine(folder, "missing.exe"))).IsFalse();

        await Assert.That(await start(noExecute)).IsEqualTo(("job", false));
        await Assert.That(await start(noRead)).IsEqualTo(("job", false));
        await Assert.That(await start(Path.Combine(folder, "missing.exe"))).IsEqualTo(("job", false));
        await Assert.That(await start(fakes.Codex, "--version")).IsEqualTo(("job", true));
        await Assert.That(await start(AppAliases.PowerShell(), "-NoProfile", "-NonInteractive", "-Command", "exit 3")).IsEqualTo(("job alone", true));
    }

    /// <summary>
    /// A job that cannot be made starts no client, and the failure says so with Windows'
    /// own reason, whatever that is: access denied as well, which a start would take for an
    /// app execution alias. The refusal is planted in place of the job before the first
    /// start, and for an alias also before its second.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AJobThatCannotBeMadeStartsNoClientAndSaysSo()
    {
        using var scratch = Scratch.Create("start-no-job");
        var program = Path.Combine(Directory.CreateDirectory(scratch.In("clients")).FullName, "program.exe");
        var alias = AppAliases.PowerShell();
        var sandbox = Tool.Sandbox(scratch).ToDictionary(pair => pair.Key, pair => pair.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);

        File.Copy(FakeClients.Executable, program);

        foreach (var (executable, refusals, starts) in new (string, int[], string)[]
        {
            (program, [5], string.Empty),
            (program, [8], string.Empty),
            (alias, [5], string.Empty),
            (alias, [0, 5], "job"),
        })
        {
            var watch = new ClientProcess.StartWatch();

            foreach (var refusal in refusals)
            {
                watch.JobRefusals.Enqueue(refusal);
            }

            ClientProcess.Watch.Value = watch;

            try
            {
                var client = ClientProcess.Start(executable, ["-NoProfile", "-NonInteractive", "-Command", "exit 3"], scratch.Folder, sandbox, out var failure);

                // A client that did start ends by itself, and is let go of once it has.
                if (client is not null)
                {
                    using (client)
                    using (var limit = new CancellationTokenSource(Tool.Budget))
                    {
                        _ = await client.EndAsync(limit.Token);
                    }
                }

                await Assert.That(client).IsNull();
                await Assert.That(failure).IsEqualTo($"RegisterAI could not make the job that ends '{executable}' with it. {Marshal.GetPInvokeErrorMessage(refusals[^1])}");
                await Assert.That(string.Join(' ', watch.Starts.Select(job => job ? "job" : "alone"))).IsEqualTo(starts);
            }
            finally
            {
                ClientProcess.Watch.Value = null;
            }
        }
    }

    /// <summary>
    /// A client named with <c>--client-exe</c> that this account may not run is reported as
    /// that, in the words an ordinary start gives.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AClientThisAccountMayNotRunIsReportedAsThat()
    {
        using var scratch = Scratch.Create("start-denied");
        var fakes = FakeClients.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);

        _ = Deny(fakes.Codex, FileSystemRights.ExecuteFile);

        var run = await Tool.RunAsync(sandbox, ["status", "--name", "demo", "--client", "codex", .. fakes.Arguments]);

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(result.GetProperty("state").GetString()).IsEqualTo("unreadable");
        await Assert.That(result.GetProperty("error").GetString())
            .IsEqualTo($"'codex mcp list --json' could not be started: {Ordinary(fakes.Codex, Profile, [])}, so what Codex has registered is not known.");
    }

    /// <summary>What an ordinary start of a file that cannot be started says.</summary>
    private static string Ordinary(string executable, string directory, string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Child.Utf8,
            WorkingDirectory = directory,
        };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            // As every start in the suite, which hands its program every handle it may.
            lock (ClientProcess.InheritableEnds)
            {
                using var process = Process.Start(start);
            }
        }
        catch (Win32Exception failure)
        {
            return failure.Message;
        }

        throw new InvalidOperationException($"'{executable}' started.");
    }

    /// <summary>Takes a right on a file away from everybody, this account included.</summary>
    private static string Deny(string file, FileSystemRights right)
    {
        var info = new FileInfo(file);
        var rules = info.GetAccessControl();

        rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), right, AccessControlType.Deny));
        info.SetAccessControl(rules);

        return file;
    }

    /// <summary>Writes the fake client's script with one rule.</summary>
    private static async Task<string> ScriptAsync(Scratch scratch, JsonObject rule)
    {
        var script = scratch.In("script.json");
        await File.WriteAllTextAsync(script, new JsonObject { ["rules"] = new JsonArray(rule) }.ToJsonString());

        return script;
    }

    /// <summary>A list as one line of JSON, so a failure shows every character.</summary>
    private static string Quoted(IEnumerable<string> values) => JsonSerializer.Serialize(values);

    /// <summary>The names of the variables two environments do not agree on.</summary>
    private static string Differences(IReadOnlyDictionary<string, string> one, IReadOnlyDictionary<string, string> other) =>
        string.Join(' ', one.Keys.Union(other.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(name => one.GetValueOrDefault(name) != other.GetValueOrDefault(name))
            .Order(StringComparer.OrdinalIgnoreCase));
}
