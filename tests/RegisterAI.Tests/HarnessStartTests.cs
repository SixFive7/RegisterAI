// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.FakeHarness;
using RegisterAI.Harnesses.Codex;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// How RegisterAI starts a harness, and what becomes of that harness when RegisterAI ends. No test here measures
/// speed: a wait that ends in vain fails only after Tool.Budget.
/// </summary>
internal sealed class HarnessStartTests
{
    /// <summary>Kill on job close, and a breakaway for a process that asks for one.</summary>
    private const uint JobLimits = 0x2000 | BreakawayOk;

    private const uint BreakawayOk = 0x800;

    /// <summary>The folder that RegisterAI runs every harness in: the profile that Windows names, whatever USERPROFILE says.</summary>
    private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Arguments that a shell, a wrong quoting or a wrong encoding would change.</summary>
    private static readonly string[] Awkward =
    [
        "", " ", "two words", " outer blanks ", "tab\there", "line\nbreak", "\u00A0", "a\u2003b",
        "say \"hi\"", "\"", "\"\"", "\\", "\\\\", "trailing\\", "two words trailing\\", "two words trailing\\\\",
        "a\\\"b", "a \\\\\" b", @"\\server\share\x y\", "%PATH%", "%", "100% sure", "^&|<>()!", "$env:PATH", "`", "'single quotes'",
        "D\u00EBmo", "\u65E5\u672C\u8A9E", "\uD83D\uDE00", "--", "-c", "--flag=a b", "a=b;c,d",
    ];

    /// <summary>OnConsole counts the processes on the harness's console. With 1 it has a console of its own, which has no window.</summary>
    [Test]
    public async Task EveryHarnessStartsInTheJobAndWithoutAWindow()
    {
        using var scratch = Scratch.Create("start-job");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");

        sandbox[FirstLook.Variable] = look;

        // The control: a harness that the tests start themselves is in no such job.
        _ = await Child.RunAsync(fakes.Codex, ["mcp", "list", "--json"], Tool.Budget, environment: sandbox);

        await Assert.That((await Look.ReadAsync(look)).Single().JobLimits).IsNotEqualTo(JobLimits);

        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        var harnesses = (await Look.ReadAsync(look)).Skip(1).ToList();

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(string.Join(" | ", harnesses.Select(harness => string.Join(' ', harness.Arguments.Where(argument => argument is "add" or "list" or "get" or "app-server")))))
            .IsEqualTo("add | list | add | list | get | app-server | get");

        foreach (var harness in harnesses)
        {
            await Assert.That(harness.JobLimits).IsEqualTo(JobLimits);
            await Assert.That(harness.OnConsole).IsEqualTo(1u);
        }
    }

    /// <summary>The stuck app-server does not read its input, so the end of that input is not what ends it.</summary>
    [Test]
    [Arguments("list")]
    [Arguments("app-server")]
    public async Task AHarnessAndWhatItStartedEndWithARegisterAIThatIsEnded(string call)
    {
        using var scratch = Scratch.Create("start-ended");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");
        var left = scratch.In("left-behind.json");

        sandbox[FirstLook.Variable] = look;
        sandbox[StandIn.Variable] = call + "|" + left;

        if (call is "list")
        {
            sandbox[HarnessModel.ScriptVariable] = await ScriptAsync(scratch, new JsonObject { ["args"] = new JsonArray("mcp", "list"), ["sleepMs"] = (int)StandIn.Hold.TotalMilliseconds });
        }
        else
        {
            sandbox[AppServerModel.ModeVariable] = "stuck";
        }

        using var tool = Tool.Start(sandbox, ["register", "--name", "demo", "--harness", "codex", "--tool-timeout", "700", "--timeout", "3600", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        using var standIn = await OtherProcess.LeftBehindAsync(left, fakes.Codex);
        using var harness = OtherProcess.Open((await Look.ReadAsync(look))[^1].Pid, fakes.Codex);

        await Assert.That((await Look.ReadAsync(look))[^1].Arguments).Contains(call);
        await Assert.That(harness.Running).IsTrue();
        await Assert.That(standIn.Running).IsTrue();

        await tool.KillAsync();

        await Assert.That(await harness.EndedAsync()).IsTrue();
        await Assert.That(await standIn.EndedAsync()).IsTrue();
    }

    /// <summary>
    /// What lives on holds none of the pipes that RegisterAI was given, neither its output nor another handle of
    /// its caller. It may still start a process outside the job.
    /// </summary>
    [Test]
    [Arguments("list")]
    [Arguments("app-server")]
    public async Task WhatAHarnessStartedLivesOnWhenRegisterAIIsDone(string call)
    {
        using var scratch = Scratch.Create("start-done");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var left = scratch.In("left-behind.json");

        sandbox[StandIn.Variable] = call + "|" + left;

        using var beside = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var tool = Tool.Start(sandbox, ["register", "--name", "demo", "--harness", "codex", "--tool-timeout", "700", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        beside.DisposeLocalCopyOfClientHandle();

        using var standIn = await OtherProcess.LeftBehindAsync(left, fakes.Codex);
        var run = await tool.EndAsync(Tool.Budget);

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
        await Assert.That(ResultText.Settings(result.GetProperty("after"))).IsEqualTo("approve - 700");
        await Assert.That(await beside.ReadAsync(new byte[1]).AsTask().WaitAsync(Tool.Budget)).IsEqualTo(0);

        await File.WriteAllTextAsync(left + StandIn.Ask, string.Empty);

        await Assert.That((await Look.WaitAsync(left + StandIn.Later)).JobLimits).IsEqualTo(BreakawayOk);
        await Assert.That(standIn.Running).IsTrue();
    }

    /// <summary>A write whose output is held by a process it left behind counts by its exit code.</summary>
    [Test]
    public async Task AProcessThatHoldsAHarnessesOutputHoldsNothingUp()
    {
        var (exitCode, result) = await RegisterWhileHeldAsync("add");

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(result.GetProperty("action").GetString()).IsEqualTo("added");
        await Assert.That(result.GetProperty("ran")[1].GetProperty("exitCode").GetInt32()).IsEqualTo(0);
        await Assert.That(result.GetProperty("said").GetString()!).StartsWith("(its output could not be read to its end, because a process it started still holds it)");
    }

    /// <summary>The output can be incomplete, so what is registered is not known, although the command exited 0.</summary>
    [Test]
    public async Task AReadingWhoseOutputIsHeldIsNoAnswer()
    {
        var (exitCode, result) = await RegisterWhileHeldAsync("list");

        await Assert.That(exitCode).IsEqualTo(4);
        await Assert.That(ResultText.Ran(result)).IsEqualTo("list");
        await Assert.That(result.GetProperty("error").GetString())
            .IsEqualTo("What Codex has registered is not known: 'codex mcp list --json' exited 0, saying: (its output could not be read to its end, because a process it started still holds it). Nothing was changed.");
    }

    [Test]
    public async Task EveryArgumentReachesTheHarnessUnchanged()
    {
        using var scratch = Scratch.Create("start arguments");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");

        sandbox[FirstLook.Variable] = look;

        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe", .. Awkward]);
        var add = (await Look.ReadAsync(look)).Single(harness => harness.Arguments is ["mcp", "add", ..]);

        using (var document = Tool.Document(run))
        {
            await Assert.That(run.ExitCode).IsEqualTo(0);
            await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("action").GetString()).IsEqualTo("added");
        }

        await Assert.That(Quoted(add.Arguments)).IsEqualTo(Quoted(["mcp", "add", "demo", "--", @"C:\Apps\Demo\demo-mcp.exe", .. Awkward]));
    }

    /// <summary>Windows drops a dot at the end of a name, so codex3.cmd with a dot behind it is a batch file too.</summary>
    [Test]
    public async Task ABatchFileNamedWithHarnessExeIsAUsageErrorAndNothingIsStarted()
    {
        using var scratch = Scratch.Create("start-batch");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");
        var folder = Path.GetDirectoryName(fakes.Codex)!;

        string[][] verbs = [["status"], ["register", "--", @"C:\Apps\R&D\demo.exe"]];

        sandbox[FirstLook.Variable] = look;

        foreach (var (harness, file, named) in new[]
        {
            ("codex", "codex.cmd", "codex.cmd"),
            ("codex", "codex.bat", "codex.bat"),
            ("codex", "CODEX2.CMD", "CODEX2.CMD"),
            ("codex", "codex3.cmd", "codex3.cmd."),
            ("claude-code", "claude.cmd", "claude.cmd"),
        })
        {
            var given = Path.Combine(folder, named);

            await File.WriteAllTextAsync(Path.Combine(folder, file), $"@\"%~dp0{(harness is "codex" ? "codex" : "claude")}.exe\" %*\r\n");

            foreach (var verb in verbs)
            {
                var run = await Tool.RunAsync(sandbox, [verb[0], "--name", "demo", "--harness", harness, "--harness-exe", harness + "=" + given, .. verb[1..]]);

                using var document = Tool.Document(run);

                await Assert.That(run.ExitCode).IsEqualTo(2);
                await Assert.That(document.RootElement.GetProperty("error").GetString())
                    .IsEqualTo($"--harness-exe {harness}= '{given}' is a batch file, which RegisterAI does not start: cmd.exe would change the arguments on the way. Name the program it runs.");
                await Assert.That(document.RootElement.GetProperty("results").GetArrayLength()).IsEqualTo(0);
            }
        }

        await Assert.That(File.Exists(look)).IsFalse();
    }

    [Test]
    public async Task TheHarnessGetsRegisterAIsEnvironmentUnchanged()
    {
        using var scratch = Scratch.Create("start-environment");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var look = scratch.In("look.jsonl");

        sandbox[FirstLook.Variable] = look;
        sandbox["DEMO_VALUE"] = "d\u00EBmo = \"x\" %PATH%";

        // The environment as an ordinary start hands it on, to compare with.
        _ = await Child.RunAsync(fakes.Codex, ["mcp", "list", "--json"], Tool.Budget, environment: sandbox);

        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        var looks = await Look.ReadAsync(look);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(looks.Count).IsGreaterThan(2);
        await Assert.That(looks[0].Environment.ContainsKey("DEMO_VALUE")).IsTrue();
        await Assert.That(looks.Skip(1).Count(item => item.Arguments.Contains("app-server"))).IsEqualTo(1);

        foreach (var later in looks.Skip(1))
        {
            await Assert.That(Differences(later.Environment, looks[0].Environment)).IsEmpty();
            await Assert.That(later.Directory).IsEqualTo(Profile);
        }
    }

    [Test]
    public async Task AHarnessThatReadsItsInputFindsTheEndOfIt()
    {
        using var scratch = Scratch.Create("start-input");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);

        sandbox[HarnessModel.ScriptVariable] = await ScriptAsync(scratch, new JsonObject { ["args"] = new JsonArray("mcp", "list"), ["stdout"] = "[]\n", ["readsInput"] = true });

        var run = await Tool.RunAsync(sandbox, ["status", "--name", "demo", "--harness", "codex", .. fakes.Arguments]);

        using var document = Tool.Document(run);

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(document.RootElement.GetProperty("results")[0].GetProperty("state").GetString()).IsEqualTo("absent");
    }

    /// <summary>Each stream is many times what a pipe holds, so a stream that was read only after the other would stop the harness.</summary>
    [Test]
    public async Task WhatAHarnessPrintsArrivesWholeFromBothStreams()
    {
        using var scratch = Scratch.Create("start-output");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var output = string.Concat(Enumerable.Repeat("D\u00EBmo \u65E5\u672C\u8A9E ", 20000)) + "end of output";
        var error = string.Concat(Enumerable.Repeat("\u00E9rror \uD83D\uDE00 ", 20000)) + "end of error";

        sandbox[HarnessModel.ScriptVariable] = await ScriptAsync(scratch, new JsonObject { ["args"] = new JsonArray("mcp", "add"), ["exitCode"] = 5, ["stdout"] = output, ["stderr"] = error });

        var run = await Tool.RunAsync(sandbox, ["register", "--name", "demo", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(run.ExitCode).IsEqualTo(1);
        await Assert.That(result.GetProperty("ran")[1].GetProperty("exitCode").GetInt32()).IsEqualTo(5);
        await Assert.That(result.GetProperty("said").GetString() == output + "\n" + error).IsTrue();
    }

    /// <summary>
    /// Each failure is told where a failure of that command belongs. The output is longer than a pipe holds, and
    /// U+FFFD stands for each byte that is not UTF-8.
    /// </summary>
    [Test]
    public async Task OutputThatIsNotUtf8IsAFailureOfTheCommandThatPrintedIt()
    {
        using var scratch = Scratch.Create("start-not-utf8");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var many = string.Concat(Enumerable.Repeat("D\u00EBmo ", 30000));
        var file = Scratch.Write(scratch.In("demo-mcp.exe"));
        string[] codex = ["--name", "demo", "--harness", "codex", .. fakes.Arguments];
        string[] server = ["--", file];

        async Task<(int ExitCode, JsonElement Result)> run(string[] arguments, params string[] command) =>
            await RunAsync(scratch, sandbox, arguments, new JsonObject { ["args"] = Texts(command), ["stdout"] = many, ["stderr"] = "caf\u00E9\n", ["latin1"] = true });

        var (listed, list) = await run(["status", .. codex], "mcp", "list");

        await Assert.That(listed).IsEqualTo(4);
        await Assert.That(list.GetProperty("state").GetString()).IsEqualTo("unreadable");
        await Assert.That(list.GetProperty("error").GetString()).IsEqualTo("What Codex has registered is not known: 'codex mcp list --json' printed output that is not UTF-8, saying: caf\uFFFD.");

        foreach (var (harness, arguments) in new[] { ("codex.exe", codex), ("claude.exe", [.. codex.Select(part => part is "codex" ? "claude-code" : part)]) })
        {
            var (wrote, add) = await run(["register", .. arguments, .. server], "mcp", "add");

            await Assert.That(wrote).IsEqualTo(1);
            await Assert.That(add.GetProperty("action").GetString()).IsEqualTo("failed");
            await Assert.That(add.GetProperty("error").GetString()).IsEqualTo($"{harness} printed output that is not UTF-8 while writing the entry, saying: {add.GetProperty("said").GetString()![..300]} (cut).");
            await Assert.That(add.GetProperty("said").GetString() == many.Replace('\u00EB', '\uFFFD').Trim() + "\ncaf\uFFFD").IsTrue();
        }

        var (registered, _) = await RunAsync(scratch, sandbox, ["register", .. codex, .. server]);

        await Assert.That(registered).IsEqualTo(0);

        var (read, get) = await run(["status", .. codex, .. server], "-c", "mcp_servers.demo.enabled=true", "mcp", "get");

        await Assert.That(read).IsEqualTo(6);
        await Assert.That(get.GetProperty("state").GetString()).IsEqualTo("ours");
        await Assert.That(ResultText.Settings(get)).StartsWith("unread: 'codex mcp get demo' printed output that is not UTF-8, saying: caf\uFFFD.");

        sandbox[AppServerModel.ModeVariable] = "latin1";

        var (talked, talk) = await RunAsync(scratch, sandbox, ["register", .. codex, "--tool-timeout", "700", .. server]);

        await Assert.That(talked).IsEqualTo(6);
        await Assert.That(talk.GetProperty("action").GetString()).IsEqualTo("none");
        await Assert.That(ResultText.Ran(talk)).IsEqualTo("list get app-server get");
        await Assert.That(ResultText.Settings(talk.GetProperty("after"))).IsEqualTo("approve - -");
        await Assert.That(ResultText.Advice(talk, "settings-not-set")).IsEqualTo(
            "Codex did not take this setting for the entry: tool_timeout_sec should be 700 and is not set: 'codex app-server' printed output that is not UTF-8. The server itself is registered.");
    }

    /// <summary>
    /// A UTF-8 mark at the start of a stream is skipped, and a UTF-16 mark is two bytes that are not UTF-8. On
    /// standard error those do not make the command fail.
    /// </summary>
    [Test]
    public async Task AMarkMakesNoOutputAnotherEncodingAndStandardErrorDecidesNothing()
    {
        using var scratch = Scratch.Create("start-marks");
        var fakes = FakeHarnesses.Install(scratch);
        var environment = Tool.Sandbox(scratch).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        var script = scratch.In("script.json");
        var seen = new List<string>();
        var meant = new List<string>();

        static string hex(string text, Encoding encoding) => Convert.ToHexString(encoding.GetBytes(text));

        environment[HarnessModel.ScriptVariable] = script;

        // The bytes for the two streams are in hex, with a '|' for a pause.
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
    /// A line that is not UTF-8 ends the output for good, also when it came in the same read as the lines before
    /// it. A U+FFFD that the harness wrote itself is a character like any other.
    /// </summary>
    [Test]
    public async Task AConversationEndsAtItsFirstLineThatIsNotUtf8AndNotBefore()
    {
        using var scratch = Scratch.Create("start-lines");
        var fakes = FakeHarnesses.Install(scratch);
        var environment = Tool.Sandbox(scratch).ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.OrdinalIgnoreCase);
        var script = scratch.In("script.json");
        var seen = new List<string>();
        var meant = new List<string>();

        static string hex(string text, Encoding encoding) => Convert.ToHexString(encoding.GetBytes(text));

        environment[HarnessModel.ScriptVariable] = script;

        // The harness writes the bytes in one go. The lines are what the talk gets of them.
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
                    // Reads on past the end, to see that it stays there.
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
    /// A list with a warning there is read as usual, a line there that looks like a setting is not read, and an
    /// app-server that only warns did not answer.
    /// </summary>
    [Test]
    public async Task WhatAHarnessWritesToItsStandardErrorFailsNothingAndAnswersNothing()
    {
        using var scratch = Scratch.Create("start-stderr");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var file = Scratch.Write(scratch.In("demo-mcp.exe"));
        var warning = "WARN codex_core::config: unknown feature key in config: caf\u00E9\n";
        string[] codex = ["--name", "demo", "--harness", "codex", .. fakes.Arguments];

        async Task<(int ExitCode, JsonElement Result)> run(string[] arguments, string[] command, string output, string error, bool latin1) =>
            await RunAsync(scratch, sandbox, arguments, new JsonObject { ["args"] = Texts(command), ["stdout"] = output, ["stderr"] = error, ["latin1"] = latin1 });

        // One line for each call, so that a failure shows all of them.
        var seen = new List<string>();
        var meant = new List<string>();

        foreach (var latin1 in new[] { false, true })
        {
            var (listed, list) = await run(["status", .. codex], ["mcp", "list"], "[]\n", warning, latin1);

            seen.Add(Quoted([$"list, {(latin1 ? "Latin-1" : "UTF-8")}", list.GetProperty("state").GetString()!, list.GetProperty("error").ToString(), $"exit {listed}"]));
            meant.Add(Quoted([$"list, {(latin1 ? "Latin-1" : "UTF-8")}", "absent", string.Empty, "exit 0"]));
        }

        var (registered, _) = await RunAsync(scratch, sandbox, ["register", .. codex, "--tool-timeout", "700", "--", file]);

        await Assert.That(registered).IsEqualTo(0);

        var shown = $"demo\n  enabled: true\n  transport: stdio\n  command: {file}\n  args: -\n  cwd: -\n  env: -\n  tool_timeout_sec: 700\n  default_tools_approval_mode: approve\n  remove: codex mcp remove demo\n";
        var (read, get) = await run(["status", .. codex, "--", file], ["-c", "mcp_servers.demo.enabled=true", "mcp", "get"], shown, "WARN codex_core::config: an older value is ignored:\n  tool_timeout_sec: 5\n", latin1: false);

        seen.Add(Quoted(["get", ResultText.Settings(get), $"exit {read}"]));
        meant.Add(Quoted(["get", "approve - 700", "exit 0"]));

        sandbox[AppServerModel.ModeVariable] = "warn-stuck";

        var (talked, talk) = await RunAsync(scratch, sandbox, ["register", .. codex, "--tool-timeout", "800", "--timeout", "10", "--", file]);

        seen.Add(Quoted(["app-server", ResultText.Advice(talk, "settings-not-set") ?? "no advice", $"exit {talked}"]));
        meant.Add(Quoted(["app-server", "RegisterAI could not confirm this setting for the entry: tool_timeout_sec should be 800 and is not known: 'codex app-server' did not answer in time and was stopped, saying: WARN codex_core::config: unknown feature key in config: caf\uFFFD. The server itself is registered.", "exit 6"]));

        await Assert.That(string.Join('\n', seen)).IsEqualTo(string.Join('\n', meant));
    }

    /// <summary>The harness says nothing and runs on. The conversation goes on after the read, and the harness exits by itself when its input ends.</summary>
    [Test]
    public async Task AReadThatWaitsEndsWithItsToken()
    {
        using var scratch = Scratch.Create("start-token");
        var fakes = FakeHarnesses.Install(scratch);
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

    /// <summary>The numbers are the error codes of Windows, whose own text is the reason.</summary>
    [Test]
    public async Task AStartThatFailsSaysWhy()
    {
        using var scratch = Scratch.Create("start-fails");
        var folder = Directory.CreateDirectory(scratch.In("harnesses")).FullName;

        string file(string name)
        {
            var path = Path.Combine(folder, name);
            File.Copy(FakeHarnesses.Executable, path);

            return path;
        }

        var held = file("held.exe");
        var program = file("program.exe");

        await using var holding = new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        foreach (var (executable, directory, arguments, reason) in new[]
        {
            (Path.Combine(folder, "missing.exe"), folder, Array.Empty<string>(), 2),
            (Deny(file("no-execute.exe"), FileSystemRights.ExecuteFile), folder, [], 5),
            (Deny(file("no-read.exe"), FileSystemRights.ReadData), folder, [], 5),
            (held, folder, [], 32),
            (program, Path.Combine(folder, "missing"), [], 267),
            (program, folder, [new string('x', 40000)], 206),
        })
        {
            var expected = RunOutcome.NotStarted($"An error occurred trying to start process '{executable}' with working directory '{directory}'. {Marshal.GetPInvokeErrorMessage(reason)}");
            var ran = await new ProcessRunner().RunAsync(executable, arguments, directory, new Dictionary<string, string>(), Tool.Budget);
            var talked = await new ProcessConverser().ConverseAsync(executable, arguments, directory, new Dictionary<string, string>(), Tool.Budget, (_, _) => Task.CompletedTask);

            await Assert.That(ran).IsEqualTo(expected);
            await Assert.That(talked).IsEqualTo(expected);
        }
    }

    /// <summary>
    /// Windows can open a dialog for a file that is no program, so RegisterAI first looks for MZ at the start and
    /// for PE and two zero bytes where the four bytes at 0x3C point. The first file is the shell script that npm
    /// keeps as claude.exe until Claude Code's install script has run.
    /// </summary>
    [Test]
    public async Task AFileThatIsNotAWindowsProgramIsRefused()
    {
        using var scratch = Scratch.Create("start-not-a-program");
        var folder = Directory.CreateDirectory(scratch.In("harnesses")).FullName;
        var program = Path.Combine(folder, "program.exe");
        var batch = Encoding.ASCII.GetBytes("@echo off\r\nexit /b 7\r\n");

        // Only a path that starts with \\?\ can make and remove a name that ends in a dot.
        var kept = @"\\?\" + Path.Combine(folder, "kept.cmd") + ".";

        File.Copy(FakeHarnesses.Executable, program);
        await File.WriteAllBytesAsync(kept, batch);

        async Task<string> write(string name, byte[] bytes)
        {
            var path = Path.Combine(folder, name);
            await File.WriteAllBytesAsync(path, bytes);

            return path;
        }

        // A DOS header whose four bytes at 0x3C are this pointer, with this text behind it.
        static byte[] dos(uint pointer, string after)
        {
            var header = new byte[64];
            header[0] = (byte)'M';
            header[1] = (byte)'Z';
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x3C), pointer);

            return [.. header, .. Encoding.ASCII.GetBytes(after)];
        }

        try
        {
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
                await Assert.That(HarnessProcess.Refusal(file)).IsEqualTo($"'{file}' is not a Windows program.");
            }

            foreach (var file in new[] { await write("codex.cmd", batch), await write("CODEX2.BAT", batch), await write("codex3.cmd", batch) + "." })
            {
                var said = $"'{file}' is a batch file, which RegisterAI does not start: cmd.exe would change the arguments on the way.";
                var ran = await new ProcessRunner().RunAsync(file, [], folder, new Dictionary<string, string>(), Tool.Budget);

                await Assert.That(HarnessProcess.Refusal(file)).IsEqualTo(said);
                await Assert.That(ran).IsEqualTo(RunOutcome.NotStarted(said));
            }

            await Assert.That(HarnessProcess.Refusal(program)).IsNull();
        }
        finally
        {
            File.Delete(kept);
        }
    }

    [Test]
    public async Task AHarnessThisAccountMayNotRunIsReportedAsThat()
    {
        using var scratch = Scratch.Create("start-denied");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);

        _ = Deny(fakes.Codex, FileSystemRights.ExecuteFile);

        var run = await Tool.RunAsync(sandbox, ["status", "--name", "demo", "--harness", "codex", .. fakes.Arguments]);

        using var document = Tool.Document(run);
        var result = document.RootElement.GetProperty("results")[0];

        await Assert.That(result.GetProperty("state").GetString()).IsEqualTo("unreadable");
        await Assert.That(result.GetProperty("error").GetString())
            .IsEqualTo($"What Codex has registered is not known: 'codex mcp list --json' could not be started: An error occurred trying to start process '{fakes.Codex}' with working directory '{Profile}'. {Marshal.GetPInvokeErrorMessage(5).TrimEnd('.')}.");
    }

    /// <summary>Denies everybody a right on a file, this account included.</summary>
    private static string Deny(string file, FileSystemRights right)
    {
        var info = new FileInfo(file);
        var rules = info.GetAccessControl();

        rules.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), right, AccessControlType.Deny));
        info.SetAccessControl(rules);

        return file;
    }

    /// <summary>Registers with Codex while a process that this command of it left behind holds the command's output.</summary>
    private static async Task<(int ExitCode, JsonElement Result)> RegisterWhileHeldAsync(string call)
    {
        using var scratch = Scratch.Create("start-held");
        var fakes = FakeHarnesses.Install(scratch);
        var sandbox = Tool.Sandbox(scratch);
        var left = scratch.In("left-behind.json");

        sandbox[StandIn.Variable] = call + "|" + left + "|holding";

        using var tool = Tool.Start(sandbox, ["register", "--name", "demo", "--harness", "codex", .. fakes.Arguments, "--", @"C:\Apps\Demo\demo-mcp.exe"]);
        using var standIn = await OtherProcess.LeftBehindAsync(left, fakes.Codex);
        var run = await tool.EndAsync(Tool.Budget);

        await Assert.That(run.TimedOut).IsFalse();
        await Assert.That(standIn.Running).IsTrue();

        return (run.ExitCode, Only(run));
    }

    /// <summary>One run for one harness, with a rule for what the fake answers to one command.</summary>
    private static async Task<(int ExitCode, JsonElement Result)> RunAsync(Scratch scratch, Dictionary<string, string?> sandbox, string[] arguments, JsonObject? rule = null)
    {
        sandbox[HarnessModel.ScriptVariable] = rule is null ? null : await ScriptAsync(scratch, rule);

        var run = await Tool.RunAsync(sandbox, arguments);

        return (run.ExitCode, Only(run));
    }

    private static JsonElement Only(ChildResult run)
    {
        using var document = Tool.Document(run);

        return document.RootElement.GetProperty("results").EnumerateArray().Single().Clone();
    }

    private static JsonArray Texts(string[] texts) => [.. texts.Select(text => JsonValue.Create(text))];

    /// <summary>Writes a script for the fake harness that has one rule.</summary>
    private static async Task<string> ScriptAsync(Scratch scratch, JsonObject rule)
    {
        var script = scratch.In("script.json");
        await File.WriteAllTextAsync(script, new JsonObject { ["rules"] = new JsonArray(rule) }.ToJsonString());

        return script;
    }

    /// <summary>One line of JSON, so that a failure shows every character.</summary>
    private static string Quoted(IEnumerable<string> values) => JsonSerializer.Serialize(values);

    /// <summary>The names of the variables that differ.</summary>
    private static string Differences(IReadOnlyDictionary<string, string> one, IReadOnlyDictionary<string, string> other) =>
        string.Join(' ', one.Keys.Union(other.Keys, StringComparer.OrdinalIgnoreCase)
            .Where(name => one.GetValueOrDefault(name) != other.GetValueOrDefault(name))
            .Order(StringComparer.OrdinalIgnoreCase));
}
