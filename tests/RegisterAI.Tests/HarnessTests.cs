// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The engine with two harnesses that exist here alone: one that gives only what every
/// harness has to give, so the default bodies answer for the rest, and one that writes its
/// file and is started through another program.
/// </summary>
internal sealed class HarnessTests
{
    /// <summary>
    /// A harness with four members and a spelling of its own for a variable is registered,
    /// kept, rewritten and unregistered. The variable's value is in what runs, and in nothing
    /// that is shown, though its option is not --env.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AHarnessThatGivesOnlyWhatItMustIsRegisteredAndUnregistered()
    {
        using var bench = Bench.Create("sample");
        var sample = Sample(bench);

        var added = await RunAsync(bench, sample, "register", "--env", "TOKEN=s3cret-value", "--", bench.Server, "--stdio");
        var ran = added.Results[0].Ran.Single().Argv;

        await Assert.That(added.ExitCode).IsEqualTo(0);
        await Assert.That(added.Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(string.Join(' ', bench.Runner.Calls.Single().Arguments)).IsEqualTo($"mcp add -e TOKEN=s3cret-value demo -- {bench.Server} --stdio");
        await Assert.That(string.Join(' ', ran.Skip(1))).IsEqualTo($"mcp add -e TOKEN=<redacted> demo -- {bench.Server} --stdio");
        await Assert.That(added.Results[0].Manual).StartsWith("sample mcp add -e 'TOKEN=<value>' demo -- ");
        await Assert.That(added.Results[0].Said).IsEqualTo("added with <redacted>");
        await Assert.That(added.Results[0].Advice.Single()).IsEqualTo(new AdviceItem("restart-session", sample.Info.AfterChange));
        await Assert.That(added.Results[0].After.State).IsEqualTo(State.Ours);
        await Assert.That(added.Results[0].After.Held).IsEqualTo(Held.Nothing);

        var kept = await RunAsync(bench, sample, "register", "--", bench.Server, "--stdio");
        var replaced = await RunAsync(bench, sample, "register", "--replace", "--", bench.Server);
        var removed = await RunAsync(bench, sample, "unregister", "--", bench.Server);

        await Assert.That(kept.Results[0].Action).IsEqualTo(Change.None);
        await Assert.That(replaced.Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(removed.Results[0].Action).IsEqualTo(Change.Removed);
        await Assert.That(removed.Results[0].Manual).IsEqualTo("sample mcp remove demo");
        await Assert.That(string.Join(' ', bench.Runner.Verbs)).IsEqualTo("add remove add remove");
    }

    /// <summary>
    /// A harness for which RegisterAI knows no approval says so when the call asks for one,
    /// and the entry without it is no success; taking away what is not there is.
    /// </summary>
    /// <param name="option">The word asked for, or null.</param>
    /// <param name="exitCode">The exit code.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(null, 0)]
    [Arguments("unset", 0)]
    [Arguments("approve", 6)]
    public async Task AnApprovalAHarnessHasNoWayForIsSaid(string? option, int exitCode)
    {
        using var bench = Bench.Create("sampleapproval");
        string[] asked = option is null ? [] : ["--tool-approval", option];

        var run = await RunAsync(bench, Sample(bench), "register", [.. asked, "--", bench.Server]);
        var told = run.Results[0].Advice.Where(advice => advice.Code is "settings-not-set").Select(advice => advice.Text).ToList();

        await Assert.That(run.ExitCode).IsEqualTo(exitCode);
        await Assert.That(run.Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(told.Count).IsEqualTo(option is null ? 0 : 1);
        await Assert.That(run.Results[0].Error).IsEqualTo(exitCode is 6 ? "RegisterAI knows no way to approve a server's tools in Sample, so --tool-approval changed nothing there." : null);
    }

    /// <summary>
    /// Without a program the file is still read, and a write is refused with every place that
    /// was looked in. A batch file of the harness's name is passed over there.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AHarnessThatIsNotFoundIsReadAndNotWritten()
    {
        using var bench = Bench.Create("samplemissing");
        var sample = Sample(bench);
        var folder = Path.Combine(bench.Machine.AppData, "npm", "node_modules", "sample", "bin");

        File.Delete(Path.Combine(bench.Harnesses, "sample.exe"));

        var status = await RunAsync(bench, sample, "status", "--", bench.Server);
        var register = await RunAsync(bench, sample, "register", "--", bench.Server);

        await Assert.That(status.ExitCode).IsEqualTo(0);
        await Assert.That(status.Results[0].Before.State).IsEqualTo(State.Absent);
        await Assert.That(register.ExitCode).IsEqualTo(5);
        await Assert.That(register.Results[0].Error).IsEqualTo(
            $"sample.exe was not found on PATH, in '{Path.Combine(bench.Profile, ".local", "bin")}' or in '{folder}', so nothing was run for Sample. Install it, or name it with --harness-exe sample=<path>.");
        await Assert.That(bench.Runner.Calls).IsEmpty();
    }

    /// <summary>
    /// A harness found as a batch file is started as the program and the script it names,
    /// with the variables of every call and those of this one, which win.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AHarnessFoundAsABatchFileIsStartedAsWhatItNames()
    {
        using var bench = Bench.Create("filedlaunch");
        var filed = Filed(bench);
        var shim = Path.Combine(bench.Harnesses, "filed.cmd");

        var status = await RunAsync(bench, filed, "status", "--", bench.Server);
        var call = bench.Runner.Calls.Single();

        await Assert.That(status.Results[0].HarnessPath).IsEqualTo(shim);
        await Assert.That(call.Executable).IsEqualTo(Path.Combine(bench.Harnesses, "node.exe"));
        await Assert.That(string.Join(' ', call.Arguments)).IsEqualTo(Path.Combine(bench.Harnesses, "filed.js") + " check");
        await Assert.That(call.Environment["FILED_MODE"]).IsEqualTo("always");
        await Assert.That(call.Environment["FILED_CALL"]).IsEqualTo("this one");
        await Assert.That(string.Join(' ', status.Results[0].Ran.Single().Argv)).IsEqualTo($"{call.Executable} {string.Join(' ', call.Arguments)}");

        // One that names nothing that can be started is passed over, and named by the call it is refused.
        File.Delete(Path.ChangeExtension(shim, ".js"));

        var plain = Bench.Parse("status", "--name", "demo");
        var named = plain with { HarnessExecutables = new Dictionary<Harness, string> { [filed] = shim } };

        await Assert.That(Finder.Locate(filed, plain, bench.Machine)).IsNull();
        await Assert.That(Finder.NotFound(filed, plain, bench.Machine)).Contains($" Passed over: '{shim}', which has no script beside it. ");
        await Assert.That(Finder.Locate(filed, named, bench.Machine)).IsNull();
        await Assert.That(Finder.NotFound(filed, named, bench.Machine)).IsEqualTo($"--harness-exe names '{shim}', which has no script beside it, so what Filed has registered is not known.");
    }

    /// <summary>
    /// A harness whose file RegisterAI writes is not removed from first, has no line to do it by
    /// hand, and needs the time of one write. What it says went wrong counts, also when the
    /// entry reads back as asked.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AFileThatIsWrittenHereIsReplacedInOneWrite()
    {
        using var bench = Bench.Create("filedwrite");
        var filed = Filed(bench);
        var clock = new StoppedClock();

        bench.Clock = clock;

        var added = await RunAsync(bench, filed, "register", "--", bench.Server);
        var replaced = await RunAsync(bench, filed, "register", "--replace", "--", bench.Server, "--stdio");

        await Assert.That(added.Results[0].Action).IsEqualTo(Change.Added);
        await Assert.That(added.Results[0].Manual).IsNull();
        await Assert.That(added.Results[0].After.Held.ToolApproval).IsEqualTo("approve");
        await Assert.That(added.Results[0].After.Held.Settings!.StartupTimeout).IsEqualTo(60);
        await Assert.That(replaced.Results[0].Action).IsEqualTo(Change.Replaced);
        await Assert.That(replaced.Results[0].After.Entry!.Arguments).IsEquivalentTo(["--stdio"]);

        filed.Problem = "It changed again right after it was written.";

        var unsure = await RunAsync(bench, filed, "register", "--replace", "--", bench.Server);

        await Assert.That(unsure.ExitCode).IsEqualTo(1);
        await Assert.That(unsure.Results[0].Error).IsEqualTo(filed.Problem);
        await Assert.That(unsure.Results[0].After.Entry!.Arguments).IsEmpty();

        // The read before it takes all but 2 of the 30 seconds.
        bench.Runner.Answer = _ =>
        {
            clock.Pass(28);

            return new RunOutcome(0, string.Empty, false, null) { Printed = string.Empty };
        };

        var late = await RunAsync(bench, filed, "register", "--replace", "--", bench.Server, "--late");

        await Assert.That(late.Results[0].Error).IsEqualTo(
            $"'{late.Results[0].Config}' was not written: writing the entry again needs 3 s, and 2 s of the run's --timeout of 30 s was left. Nothing was changed. Run it again with a larger --timeout.");
        await Assert.That(late.Results[0].Ran.Count).IsEqualTo(1);
    }

    /// <summary>
    /// Once the caller's entry is taken out, one a person made elsewhere in the harness can be
    /// what it shows under the name. The caller's is gone, and the result shows the other.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task AnEntrySomebodyElseMadeElsewhereMayShowOnceTheCallersIsGone()
    {
        using var bench = Bench.Create("filedelsewhere");
        var filed = Filed(bench);

        _ = await RunAsync(bench, filed, "register", "--", bench.Server);
        filed.Elsewhere = @"D:\Other\demo-mcp.exe";

        var removed = await RunAsync(bench, filed, "unregister", "--", bench.Server);

        await Assert.That(removed.ExitCode).IsEqualTo(0);
        await Assert.That(removed.Results[0].Action).IsEqualTo(Change.Removed);
        await Assert.That(removed.Results[0].After.State).IsEqualTo(State.Foreign);

        _ = await RunAsync(bench, filed, "register", "--take-over", "--", bench.Server);
        filed.Elsewhere = bench.Server;

        var left = await RunAsync(bench, filed, "unregister", "--", bench.Server);

        await Assert.That(left.ExitCode).IsEqualTo(1);
        await Assert.That(left.Results[0].Error).IsEqualTo($"'{left.Results[0].Config}' was written, but the entry still reads as ours naming '{bench.Server}'.");
    }

    private static Task<EngineResult> RunAsync(Bench bench, Harness harness, string verb, params string[] rest)
    {
        string[] which = verb is "status" ? [] : ["--harness", "all"];

        return Engine.RunAsync(Bench.Parse([verb, "--name", "demo", .. which, .. rest]) with { Harnesses = [harness] }, bench.Machine);
    }

    /// <summary>The sample harness, installed on the bench's PATH, with a stand-in for its two commands.</summary>
    private static SampleHarness Sample(Bench bench)
    {
        var sample = new SampleHarness();
        var file = sample.ConfigFile(bench.Machine);

        File.WriteAllText(Path.Combine(bench.Harnesses, "sample.exe"), "the stand-in answers for it");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        bench.Runner.Answer = arguments =>
        {
            var line = arguments.SkipWhile(argument => argument is not "--").Skip(1).ToList();
            var variables = arguments.Where((_, index) => index > 0 && arguments[index - 1] is "-e").Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]);
            var servers = arguments[1] is "remove" ? [] : new JsonObject
            {
                ["demo"] = new JsonObject { ["command"] = line[0], ["args"] = JsonSerializer.SerializeToNode(line.Skip(1)), ["env"] = JsonSerializer.SerializeToNode(variables) },
            };
            var said = string.Join(' ', variables.Values.Prepend("added with"));

            File.WriteAllText(file, new JsonObject { ["mcpServers"] = servers }.ToJsonString());

            return new RunOutcome(0, said, false, null) { Printed = said };
        };

        return sample;
    }

    /// <summary>The harness whose file is written, installed on the bench's PATH.</summary>
    private static FiledHarness Filed(Bench bench)
    {
        var filed = new FiledHarness();

        foreach (var name in new[] { "filed.cmd", "filed.js", "node.exe" })
        {
            File.WriteAllText(Path.Combine(bench.Harnesses, name), "the stand-in answers for it");
        }

        _ = Directory.CreateDirectory(Path.GetDirectoryName(filed.ConfigFile(bench.Machine))!);
        bench.Runner.Answer = _ => new RunOutcome(0, string.Empty, false, null) { Printed = string.Empty };

        return filed;
    }
}
