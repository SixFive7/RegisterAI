// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.RegularExpressions;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>The command line as the published executable answers it.</summary>
internal sealed partial class ContractTests
{
    /// <summary>Command lines that are not understood, and the verb that the error names.</summary>
    public static IEnumerable<Func<(string[] Arguments, string? Verb)>> UsageErrors()
    {
        yield return () => (["frobnicate"], null);
        yield return () => (["--version", "extra"], null);
        yield return () => (["help", "frobnicate"], "help");
        yield return () => (["status"], "status");
        yield return () => (["status", "--name", "bad name"], "status");
        yield return () => (["status", "--name", "demo", "--harness", "cursor"], "status");
        yield return () => (["status", "--name", "demo", "--scope=user"], "status");
        yield return () => (["status", "--name", "demo", "--except-harness", "codex"], "status");
        yield return () => (["unregister", "--name", "demo", "--except-harness", "codex"], "unregister");
        yield return () => (["register", "--name", "demo", "--except-harness", "cursor", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--except-harness", "all", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--except-harness", "claude-code", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "all", "--except-harness", "claude-code", "--", "x.exe"], "register");
        yield return () => (["status", "--name", "demo", "--replace"], "status");
        yield return () => (["status", "--name", "demo", "--timeout", "0"], "status");
        yield return () => (["status", "--name", "demo", "--timeout", "3601"], "status");
        yield return () => (["status", "--name", "demo", "--owned-root", "relative"], "status");
        yield return () => (["status", "--name", "demo", "--owned-root", @"\\server"], "status");
        yield return () => (["status", "--name", "demo", "stray"], "status");
        yield return () => (["status", "--name", "demo", "--name", "again"], "status");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--env", "1BAD=x", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--env", "DEMO=one", "--env", "demo=two", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--harness-exe", "cursor=" + @"C:\Tools\cursor.exe", "--", "x.exe"], "register");
        yield return () => (["unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--take-over"], "unregister");

        yield return () => (["register", "--name", "demo", "--harness", "codex", "--tool-approval", "never", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--tool-approval", "Approve", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--startup-timeout", "0", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--startup-timeout", "86401", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--tool-timeout", "1.5", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--tool-timeout", "60s", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--tool-timeout", "600", "--tool-timeout", "700", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--tool-approval", "prompt", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--tool-timeout", "600", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--tool-approval", "prompt", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--tool-approval", "prompt", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--tool-approval", "approve", "--tool-approval", "unset", "--", "x.exe"], "register");
        yield return () => (["status", "--name", "demo", "--tool-approval", "approve"], "status");
        yield return () => (["unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--tool-approval", "unset"], "unregister");

        yield return () => (["status", "--name", "demo", "--tool-timeout", "600"], "status");
        yield return () => (["unregister", "--name", "demo", "--harness", "codex", "--tool-timeout", "600"], "unregister");
        yield return () => (["describe", "--name", "demo"], "describe");
        yield return () => (["license", "--", "x"], "license");
    }

    [Test]
    public async Task VersionPrintsTheVersionAndNothingElse()
    {
        using var scratch = Scratch.Create("version");
        var run = await Tool.RunAsync(Tool.Sandbox(scratch), "--version");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(VersionLine().IsMatch(run.Output)).IsTrue();
        var stamped = System.Diagnostics.FileVersionInfo.GetVersionInfo(Published.Require()).ProductVersion;
        await Assert.That(run.Output).IsEqualTo(stamped + "\n");
        await Assert.That(run.Error).IsEmpty();

        using var describe = Tool.Document(await Tool.RunAsync(Tool.Sandbox(scratch), "describe"));

        await Assert.That(describe.RootElement.GetProperty("version").GetString()).IsEqualTo(stamped);
    }

    [Test]
    [MethodDataSource(nameof(UsageErrors))]
    public async Task EveryUsageErrorIsOneJsonDocumentWithExitCode2((string[] Arguments, string? Verb) row)
    {
        using var scratch = Scratch.Create("usage");
        // A fault in the parser must not start a harness that is installed on this machine.
        var arguments = row.Arguments;
        if (row.Verb is "status" or "register" or "unregister")
        {
            arguments = [arguments[0], .. FakeHarnesses.Install(scratch).Arguments, .. arguments[1..]];
        }

        var run = await Tool.RunAsync(Tool.Sandbox(scratch), arguments);

        await Assert.That(run.ExitCode).IsEqualTo(2);

        using var document = Tool.Document(run);
        var root = document.RootElement;

        await Assert.That(root.GetProperty("exitCode").GetInt32()).IsEqualTo(2);
        await Assert.That(root.GetProperty("error").GetString()).IsNotNull().And.IsNotEmpty();
        await Assert.That(root.GetProperty("verb").GetString()).IsEqualTo(row.Verb);
        await Assert.That(root.GetProperty("results").GetArrayLength()).IsEqualTo(0);
    }

    [Test]
    public async Task HelpAndDescribeAgree()
    {
        using var scratch = Scratch.Create("agree");
        var sandbox = Tool.Sandbox(scratch);
        var help = await Tool.RunAsync(sandbox, "help");
        var described = await Tool.RunAsync(sandbox, "describe");

        await Assert.That(help.ExitCode).IsEqualTo(0);
        await Assert.That(described.ExitCode).IsEqualTo(0);

        using var document = Tool.Document(described);
        var root = document.RootElement;
        var text = help.Output;
        var sections = Sections(text);

        foreach (var verb in root.GetProperty("verbs").EnumerateArray())
        {
            var name = verb.GetProperty("name").GetString()!;

            await Assert.That(sections["VERBS"]).Contains("  " + name + " ");
            await Assert.That(Collapse(sections["VERBS"])).Contains(name + " " + verb.GetProperty("summary").GetString());
            await Assert.That(Collapse(sections["USAGE"])).Contains(Collapse(verb.GetProperty("usage").GetString()!));

            foreach (var option in verb.GetProperty("options").EnumerateArray())
            {
                var line = OptionLine(option);
                var nameOfOption = option.GetProperty("name").GetString();
                var repeatable = nameOfOption is "--env" or "--owned-root" or "--harness" or "--except-harness" or "--harness-exe";

                await Assert.That(option.GetProperty("repeatable").GetBoolean()).IsEqualTo(repeatable).Because(line);

                // An option too long for the column ends its own line.
                await Assert.That(sections["OPTIONS"].Replace("\n", " \n", StringComparison.Ordinal)).Contains("  " + line + " ");
            }
        }

        // The other way round: describe has every option of the help.
        var describedOptions = root.GetProperty("verbs").EnumerateArray()
            .SelectMany(verb => verb.GetProperty("options").EnumerateArray())
            .Select(option => option.GetProperty("name").GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (Match listed in OptionInHelp().Matches(sections["OPTIONS"]))
        {
            await Assert.That(describedOptions).Contains(listed.Groups[1].Value);
        }

        await Assert.That(OptionInHelp().Count(sections["OPTIONS"])).IsEqualTo(describedOptions.Count);

        foreach (var (section, property) in new[] { ("STATES", "states"), ("ACTIONS", "actions"), ("ADVICE", "advice") })
        {
            var words = root.GetProperty(property).EnumerateArray().Select(word => word.GetProperty("name").GetString()!).ToList();

            await Assert.That(words.Count).IsGreaterThan(0);

            foreach (var word in words)
            {
                await Assert.That(sections[section]).Contains("  " + word + " ");
            }

            await Assert.That(WordInSection().Count(sections[section])).IsEqualTo(words.Count);
        }

        foreach (var code in root.GetProperty("exitCodes").EnumerateArray())
        {
            await Assert.That(sections["EXIT CODES"]).Contains("  " + code.GetProperty("code").GetInt32() + "  " + code.GetProperty("meaning").GetString());
        }

        await Assert.That(root.GetProperty("schema").GetInt32()).IsEqualTo(1);
        await Assert.That(root.GetProperty("output").GetProperty("$schema").GetString()).IsEqualTo("https://json-schema.org/draft/2020-12/schema");
    }

    [Test]
    public async Task HelpIsTextAndNoArgumentsIsAUsageExit()
    {
        using var scratch = Scratch.Create("help");
        var sandbox = Tool.Sandbox(scratch);

        var full = await Tool.RunAsync(sandbox, "help");
        var none = await Tool.RunAsync(sandbox);
        var verb = await Tool.RunAsync(sandbox, "register", "--help");
        var named = await Tool.RunAsync(sandbox, "help", "register");

        await Assert.That(full.ExitCode).IsEqualTo(0);
        await Assert.That(none.ExitCode).IsEqualTo(2);
        await Assert.That(none.Output).IsEqualTo(full.Output);
        await Assert.That(full.Output).StartsWith("RegisterAI ");
        await Assert.That(verb.ExitCode).IsEqualTo(0);
        await Assert.That(verb.Output).IsEqualTo(named.Output);
        await Assert.That(verb.Output).StartsWith("registerai register --name <server>");
        await Assert.That(verb.Output).Contains("--take-over");
        await Assert.That(verb.Output).DoesNotContain("STATES");
        await Assert.That(full.OutputBytes.Contains((byte)'\r')).IsFalse();
    }

    [Test]
    public async Task LicensePrintsTheLicenseFile()
    {
        using var scratch = Scratch.Create("license");
        var run = await Tool.RunAsync(Tool.Sandbox(scratch), "license");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Output).IsEqualTo(await File.ReadAllTextAsync(Path.Combine(RepositoryTree.Root, "LICENSE")));
    }

    /// <summary>Stdin is held open, so a call that reads it would wait until its time is over.</summary>
    [Test]
    public async Task StdinIsNeverRead()
    {
        using var scratch = Scratch.Create("stdin");
        var fakes = FakeHarnesses.Install(scratch);

        foreach (var arguments in new[] { new[] { "describe" }, ["status", "--name", "demo", .. fakes.Arguments], ["frobnicate"] })
        {
            var run = await Child.RunAsync(Published.Require(), arguments, TimeSpan.FromSeconds(30), environment: Tool.Sandbox(scratch), holdInputOpen: true);

            await Assert.That(run.TimedOut).IsFalse();
        }
    }

    /// <summary>The arguments are shown as they were given, an empty one included, and of a variable only the name.</summary>
    [Test]
    public async Task ADryRunReportsTheServersArgumentsInOrder()
    {
        using var scratch = Scratch.Create("arrives");

        string[] tail =
        [
            @"C:\Apps\De mo\the server's\d" + "\u00EB" + "mo-mcp.exe",
            "${LOCALAPPDATA}/Demo/demo-mcp.exe",
            "%USERNAME%",
            "a&b",
            "say \"hi\"",
            string.Empty,
            @"C:\Apps\Demo\",
            "--stdio",
        ];

        var fakes = FakeHarnesses.Install(scratch);
        var run = await Tool.RunAsync(
            Tool.Sandbox(scratch),
            ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--dry-run", "--env", "DEMO_HOME=secret-value", .. fakes.Arguments, "--", .. tail]);

        using var document = Tool.Document(run);
        var server = document.RootElement.GetProperty("server");

        await Assert.That(server.GetProperty("name").GetString()).IsEqualTo("demo");
        await Assert.That(server.GetProperty("command").GetString()).IsEqualTo(tail[0]);
        await Assert.That(server.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()!).SequenceEqual(tail[1..])).IsTrue();
        await Assert.That(server.GetProperty("env").EnumerateArray().Select(name => name.GetString()!).ToList()).IsEquivalentTo(["DEMO_HOME"]);
        await Assert.That(document.RootElement.GetProperty("dryRun").GetBoolean()).IsTrue();

        await Assert.That(run.Output).DoesNotContain("secret-value");
        await Assert.That(run.Error).DoesNotContain("secret-value");
    }

    private static Dictionary<string, string> Sections(string help)
    {
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);
        // After the introduction each heading is followed by its text.
        var parts = SectionTitle().Split(help);

        for (var index = 1; index < parts.Length; index += 2)
        {
            sections.Add(parts[index], parts[index + 1]);
        }

        return sections;
    }

    private static string OptionLine(JsonElement option)
    {
        var name = option.GetProperty("name").GetString()!;

        return option.GetProperty("value").GetString() is { } value
            ? name + " " + string.Join('=', value.Split('=').Select(part => part.Any(char.IsLower) ? "<" + part + ">" : part))
            : name;
    }

    private static string Collapse(string text) => Whitespace().Replace(text, " ");

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?\n$")]
    private static partial Regex VersionLine();

    [GeneratedRegex("^([A-Z][A-Z ]+)$", RegexOptions.Multiline)]
    private static partial Regex SectionTitle();

    [GeneratedRegex(@"^  (--[a-z-]+)", RegexOptions.Multiline)]
    private static partial Regex OptionInHelp();

    [GeneratedRegex(@"^  [a-z][a-z-]+ ", RegexOptions.Multiline)]
    private static partial Regex WordInSection();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
