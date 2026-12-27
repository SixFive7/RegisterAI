// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.Json.Nodes;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The engine with a harness that exists here alone and gives only what every harness has to
/// give, so the default bodies answer for the rest.
/// </summary>
internal sealed class HarnessTests
{
    /// <summary>
    /// A harness with four members and a spelling of its own for a variable is registered,
    /// kept, rewritten and unregistered. The variable's value is in what runs, and in nothing
    /// that is shown, though its option is not --env.
    /// </summary>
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
        await Assert.That(added.Results[0].Manual).StartsWith("sample mcp add -e 'TOKEN=<value>' demo '--' ");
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
        await Assert.That(run.Results[0].Error).IsEqualTo(exitCode is 6 ? "RegisterAI knows no way to approve a server's tools in Sample, so it left that as it was." : null);
    }

    /// <summary>
    /// Where RegisterAI sets no time limit in a harness, the result says so in a call for all
    /// that asks for one, and the entry without it is a success, because the caller cannot know
    /// which harness that is.
    /// </summary>
    [Test]
    public async Task ATimeLimitAHarnessDoesNotHaveIsSaidInACallForAll()
    {
        using var bench = Bench.Create("samplelimit");
        var sample = Sample(bench);
        string[] limits = ["--startup-timeout", "unset", "--tool-timeout", "600"];

        foreach (var step in new string[][] { ["--dry-run"], [], [], ["--replace"] })
        {
            var run = await RunAsync(bench, sample, "register", [.. limits, .. step, "--", bench.Server]);

            await Assert.That(run.ExitCode).IsEqualTo(0);
            await Assert.That(run.Results[0].Error).IsNull();
            await Assert.That(run.Results[0].Advice.Single(advice => advice.Code is "settings-not-set").Text).IsEqualTo("RegisterAI sets no time limit in Sample for one call of a tool.");
        }
    }

    /// <summary>
    /// Without a program the file is still read, and a write is refused with every place that
    /// was looked in. A batch file of the harness's name is passed over there.
    /// </summary>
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
            $"sample.exe was not found on PATH, in '{Path.Combine(bench.Profile, ".local", "bin")}' or in '{folder}', so nothing was run for Sample.");
        await Assert.That(bench.Runner.Calls).IsEmpty();
    }

    /// <summary>A home folder that is not a full path is found from the folder the harness is started in, so that the file read is the file written.</summary>
    [Test]
    public async Task ARelativeHomeFolderIsTheOneTheHarnessFinds()
    {
        using var bench = Bench.Create("relativehome");

        foreach (var harness in HarnessList.All)
        {
            bench.Variables[harness.Info.Home.Variable] = "moved";

            await Assert.That(Path.GetDirectoryName(harness.ConfigFile(bench.Machine))).IsEqualTo(Path.Combine(bench.Profile, "moved"));
        }
    }

    private static Task<EngineResult> RunAsync(Bench bench, Harness harness, string verb, params string[] rest) =>
        PersonText.CheckedAsync(Engine.RunAsync(Bench.Parse([verb, "--name", "demo", .. rest]) with { Harnesses = [harness] }, bench.Machine));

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
}
