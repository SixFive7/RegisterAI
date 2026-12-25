// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text.Json;
using System.Text.RegularExpressions;
using RegisterAI.Harnesses;
using RegisterAI.Tests.Support;

namespace RegisterAI.Tests;

/// <summary>
/// The command-line contract, held against the published executable: what each verb
/// writes, the exit codes, the help text and <c>describe</c>, and that the two agree.
/// </summary>
internal sealed partial class ContractTests
{
    /// <summary>Stands in a row for the row's own scratch folder, which the test puts in its place.</summary>
    private const string RowScratch = "<row scratch>";

    /// <summary>For every harness in the list, an executable no machine has.</summary>
    private static string[] Nowhere => [.. HarnessList.All.SelectMany(harness => new[] { "--harness-exe", $@"{harness.Info.Id}=X:\none\{harness.Info.Executable}" })];

    /// <summary>Command lines that are not understood, and the verb each error names.</summary>
    /// <returns>The rows.</returns>
    public static IEnumerable<Func<(string[] Arguments, string? Verb)>> UsageErrors()
    {
        yield return () => (["frobnicate"], null);
        yield return () => (["--version", "extra"], null);
        yield return () => (["help", "frobnicate"], "help");
        yield return () => (["status"], "status");
        yield return () => (["status", "--name", "bad name"], "status");
        yield return () => (["status", "--name", "demo", "--harness", "cursor"], "status");
        yield return () => (["status", "--name", "demo", "--scope", "project"], "status");
        yield return () => (["status", "--name", "demo", "--project", @"C:\src\repo"], "status");
        yield return () => (["status", "--name", "demo", "--scope", "project", "--project", "relative"], "status");
        yield return () => (["status", "--name", "demo", "--replace"], "status");
        yield return () => (["status", "--name", "demo", "--timeout", "0"], "status");
        yield return () => (["status", "--name", "demo", "--owned-root", "relative"], "status");
        yield return () => (["status", "--name", "demo", "stray"], "status");
        yield return () => (["status", "--name", "demo", "--name", "again"], "status");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--"], "register");
        yield return () => (["register", "--name", "demo", "--scope", "user", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--env", "1BAD=x", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--harness-exe", "cursor=" + @"C:\Tools\cursor.exe", "--", "x.exe"], "register");
        yield return () => (["unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--take-over"], "unregister");

        // The approval and the time limits: a word or a whole number of seconds, by register
        // only, and only for harnesses that have them. Each harness a row names is an
        // executable no machine has, so not even a parser that let the row through could
        // run a harness.
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-approval", "never", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-approval", "Approve", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--startup-timeout", "0", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--startup-timeout", "86401", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-timeout", "1.5", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-timeout", "60s", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-timeout", "600", "--tool-timeout", "700", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--scope", "user", "--harness-exe", @"claude-code=X:\none\claude.exe", "--tool-approval", "prompt", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "all", .. Nowhere, "--tool-timeout", "600", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--harness-exe", @"codex=X:\none\codex.exe", "--codex-tool-approval", "approve", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--harness-exe", @"claude-code=X:\none\claude.exe", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-approval", "prompt", "--", "x.exe"], "register");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-approval", "approve", "--tool-approval", "unset", "--", "x.exe"], "register");
        yield return () => (["status", "--name", "demo", .. Nowhere, "--tool-approval", "approve"], "status");
        yield return () => (["unregister", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--harness-exe", @"claude-code=X:\none\claude.exe", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-approval", "unset"], "unregister");

        yield return () => (["status", "--name", "demo", .. Nowhere, "--tool-timeout", "600"], "status");
        yield return () => (["unregister", "--name", "demo", "--harness", "codex", "--scope", "user", "--harness-exe", @"codex=X:\none\codex.exe", "--tool-timeout", "600"], "unregister");
        yield return () => (["describe", "--name", "demo"], "describe");
        yield return () => (["license", "--", "x"], "license");

        // The path verbs and --path-folder are gone since 1.0.0. Every folder below is one
        // no machine has, and each path row is a dry run, so not even a RegisterAI that
        // still had them could change the person's PATH with a row.
        yield return () => (["path"], null);
        yield return () => (["path", "add", @"X:\does-not-exist", "--dry-run"], null);
        yield return () => (["path", "remove", @"X:\does-not-exist", "--dry-run"], null);
        yield return () => (["help", "path"], "help");
        yield return () => (["help", "path", "add"], "help");
        yield return () => (["status", "--name", "demo", "--path-folder", @"X:\Demo"], "status");
        yield return () => (["register", "--name", "demo", "--harness", "codex", "--harness-exe", @"codex=X:\none\codex.exe", "--path-folder", @"X:\Demo", "--", "demo-mcp.exe"], "register");
    }

    /// <summary>--version prints the version and a line feed, and nothing else.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task VersionPrintsTheVersionAndNothingElse()
    {
        using var scratch = Scratch.Create("version");
        var run = await Tool.RunAsync(Tool.Sandbox(scratch), "--version");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(VersionLine().IsMatch(run.Output)).IsTrue();
        await Assert.That(run.Error).IsEmpty();
    }

    /// <summary>
    /// A command line that is not understood writes one JSON document with exit code 2
    /// and the reason, and runs nothing.
    /// </summary>
    /// <param name="row">The command line and the verb the error names.</param>
    /// <returns>The test.</returns>
    [Test]
    [MethodDataSource(nameof(UsageErrors))]
    public async Task EveryUsageErrorIsOneJsonDocumentWithExitCode2((string[] Arguments, string? Verb) row)
    {
        using var scratch = Scratch.Create("usage");
        var run = await Tool.RunAsync(Tool.Sandbox(scratch), [.. row.Arguments.Select(argument => argument is RowScratch ? scratch.Folder : argument)]);

        await Assert.That(run.ExitCode).IsEqualTo(2);

        using var document = Tool.Document(run);
        var root = document.RootElement;

        await Assert.That(root.GetProperty("exitCode").GetInt32()).IsEqualTo(2);
        await Assert.That(root.GetProperty("error").GetString()).IsNotNull().And.IsNotEmpty();
        await Assert.That(root.GetProperty("verb").ValueKind is JsonValueKind.Null ? null : root.GetProperty("verb").GetString()).IsEqualTo(row.Verb);
        await Assert.That(root.GetProperty("results").GetArrayLength()).IsEqualTo(0);
    }

    /// <summary>
    /// The help text and describe list the same verbs, options, placeholders, states,
    /// actions, advice codes and exit codes, both ways round.
    /// </summary>
    /// <returns>The test.</returns>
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

        // Every verb, with its usage line and summary.
        foreach (var verb in root.GetProperty("verbs").EnumerateArray())
        {
            var name = verb.GetProperty("name").GetString()!;

            await Assert.That(sections["VERBS"]).Contains("  " + name + " ");
            await Assert.That(Collapse(sections["VERBS"])).Contains(name + " " + verb.GetProperty("summary").GetString());
            await Assert.That(Collapse(sections["USAGE"])).Contains(Collapse(verb.GetProperty("usage").GetString()!));

            // Every option the verb takes is in the OPTIONS section, with the same value.
            foreach (var option in verb.GetProperty("options").EnumerateArray())
            {
                var line = OptionLine(option);

                // An option too long for the column ends its own line.
                await Assert.That(sections["OPTIONS"].Contains("  " + line + " ", StringComparison.Ordinal) || sections["OPTIONS"].Contains("  " + line + "\n", StringComparison.Ordinal)).IsTrue()
                    .Because($"help lists '{line}'");
            }
        }

        // The other way: every option help lists is one describe knows.
        var describedOptions = root.GetProperty("verbs").EnumerateArray()
            .SelectMany(verb => verb.GetProperty("options").EnumerateArray())
            .Select(option => option.GetProperty("name").GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (Match listed in OptionInHelp().Matches(sections["OPTIONS"]))
        {
            await Assert.That(describedOptions).Contains(listed.Groups[1].Value);
        }

        await Assert.That(OptionInHelp().Count(sections["OPTIONS"])).IsEqualTo(describedOptions.Count);

        // The published words, every one of them in its section.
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

        // And describe names the schema every other document carries.
        await Assert.That(root.GetProperty("schema").GetInt32()).IsEqualTo(2);
        await Assert.That(root.GetProperty("output").GetProperty("$schema").GetString()).IsEqualTo("https://json-schema.org/draft/2020-12/schema");
    }

    /// <summary>
    /// help, a verb's --help, help verb, and no arguments at all: text, with the exit
    /// codes 0, 0, 0 and 2.
    /// </summary>
    /// <returns>The test.</returns>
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

    /// <summary>license prints the repository's LICENSE file, byte for byte.</summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task LicensePrintsTheLicenseFile()
    {
        using var scratch = Scratch.Create("license");
        var run = await Tool.RunAsync(Tool.Sandbox(scratch), "license");

        await Assert.That(run.ExitCode).IsEqualTo(0);
        await Assert.That(run.Output).IsEqualTo(await File.ReadAllTextAsync(Path.Combine(RepositoryTree.Root, "LICENSE")));
    }

    /// <summary>
    /// The tool never reads stdin: with stdin held open it still finishes, where a
    /// read would wait until the budget ran out.
    /// </summary>
    /// <returns>The test.</returns>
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

    /// <summary>
    /// The server's command line arrives exactly as given, through two hops of
    /// argument quoting: spaces, quotes, an apostrophe, a non-ASCII letter, variables
    /// in both spellings, an ampersand, an empty argument and a trailing backslash.
    /// </summary>
    /// <returns>The test.</returns>
    [Test]
    public async Task TheCommandLineArrivesUnchanged()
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
            ["register", "--name", "demo", "--harness", "claude-code", "--harness", "codex", "--scope", "user", "--dry-run", "--env", "DEMO_HOME=secret-value", .. fakes.Arguments, "--", .. tail]);

        using var document = Tool.Document(run);
        var server = document.RootElement.GetProperty("server");

        await Assert.That(server.GetProperty("name").GetString()).IsEqualTo("demo");
        await Assert.That(server.GetProperty("command").GetString()).IsEqualTo(tail[0]);
        await Assert.That(server.GetProperty("args").EnumerateArray().Select(argument => argument.GetString()!).ToList()).IsEquivalentTo(tail[1..]);
        await Assert.That(server.GetProperty("env").EnumerateArray().Select(name => name.GetString()!).ToList()).IsEquivalentTo(["DEMO_HOME"]);
        await Assert.That(document.RootElement.GetProperty("dryRun").GetBoolean()).IsTrue();

        // The value went nowhere: not into the document, not into stderr.
        await Assert.That(run.Output).DoesNotContain("secret-value");
        await Assert.That(run.Error).DoesNotContain("secret-value");
    }

    private static Dictionary<string, string> Sections(string help)
    {
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);
        string? title = null;
        var body = new List<string>();

        foreach (var line in help.Split('\n'))
        {
            if (SectionTitle().IsMatch(line))
            {
                if (title is not null)
                {
                    sections[title] = string.Join('\n', body);
                }

                title = line;
                body.Clear();
            }
            else
            {
                body.Add(line);
            }
        }

        sections[title!] = string.Join('\n', body);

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

    [GeneratedRegex("^[A-Z][A-Z ]+$")]
    private static partial Regex SectionTitle();

    [GeneratedRegex(@"^  (--[a-z-]+)", RegexOptions.Multiline)]
    private static partial Regex OptionInHelp();

    [GeneratedRegex(@"^  [a-z][a-z-]+ ", RegexOptions.Multiline)]
    private static partial Regex WordInSection();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
