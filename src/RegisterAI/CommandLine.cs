// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.RegularExpressions;

namespace RegisterAI;

/// <summary>The verbs.</summary>
internal enum Verb
{
    /// <summary>Report what is registered.</summary>
    Status,

    /// <summary>Make the entry exist.</summary>
    Register,

    /// <summary>Remove the caller's own entry.</summary>
    Unregister,

    /// <summary>The contract as JSON.</summary>
    Describe,

    /// <summary>The licence terms.</summary>
    License,

    /// <summary>The contract as text.</summary>
    Help,
}

/// <summary>Whether a verb takes the server's command line after <c>--</c>.</summary>
internal enum Tail
{
    /// <summary>No command line.</summary>
    None,

    /// <summary>A command line may follow.</summary>
    Optional,

    /// <summary>A command line must follow.</summary>
    Required,
}

/// <summary>One option in the table that feeds the parser, the help text and <c>describe</c>.</summary>
/// <param name="Name">The option, with its dashes.</param>
/// <param name="Value">The value's placeholder, or null for a flag.</param>
/// <param name="Summary">What it does, in one or two sentences.</param>
/// <param name="Repeatable">Whether it may be given more than once.</param>
/// <param name="Values">The values it accepts, when that is a fixed list.</param>
internal sealed record OptionSpec(string Name, string? Value, string Summary, bool Repeatable = false, IReadOnlyList<string>? Values = null);

/// <summary>One verb in the table.</summary>
/// <param name="Verb">The verb.</param>
/// <param name="Name">Its word.</param>
/// <param name="Writes">Whether it can change a harness's configuration.</param>
/// <param name="Summary">What it does, in one line.</param>
/// <param name="Usage">Its usage line, after the tool's name and the verb.</param>
/// <param name="Required">The options it requires.</param>
/// <param name="Optional">The options it accepts besides those.</param>
/// <param name="Tail">Whether a command line follows <c>--</c>.</param>
/// <param name="Examples">Example argument vectors, after the tool's name.</param>
internal sealed record VerbSpec(
    Verb Verb,
    string Name,
    bool Writes,
    string Summary,
    string Usage,
    IReadOnlyList<string> Required,
    IReadOnlyList<string> Optional,
    Tail Tail,
    IReadOnlyList<IReadOnlyList<string>> Examples);

/// <summary>A command line that was understood.</summary>
internal sealed record Request
{
    /// <summary>The verb.</summary>
    public required Verb Verb { get; init; }

    /// <summary>The server's name in the harness.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The harnesses asked about, in the fixed order, each once.</summary>
    public IReadOnlyList<HarnessId> Harnesses { get; init; } = [];

    /// <summary>Whether the harnesses were asked for as <c>all</c>, which changes when exit code 5 applies.</summary>
    public bool AllHarnesses { get; init; }

    /// <summary>Folders under which a command is the caller's own.</summary>
    public IReadOnlyList<string> OwnedRoots { get; init; } = [];

    /// <summary>Environment variables for the server, in the order given.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Environment { get; init; } = [];

    /// <summary>Rewrite the caller's own entry even when it matches.</summary>
    public bool Replace { get; init; }

    /// <summary>Replace a foreign entry.</summary>
    public bool TakeOver { get; init; }

    /// <summary>Decide and report, and run nothing that writes.</summary>
    public bool DryRun { get; init; }

    /// <summary>The budget for the whole run.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(CommandLine.DefaultTimeoutSeconds);

    /// <summary>Executables named with <c>--harness-exe</c>.</summary>
    public IReadOnlyDictionary<HarnessId, string> HarnessExecutables { get; init; } = new Dictionary<HarnessId, string>();

    /// <summary>The server's command, or null when none followed <c>--</c>.</summary>
    public string? Command { get; init; }

    /// <summary>The server's arguments.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>
    /// What <c>--tool-approval</c> asks for, for every harness: <see cref="ApprovalWords.Approve"/>,
    /// <see cref="ApprovalWords.Unset"/>, or null when the option was left out.
    /// </summary>
    public string? ToolApproval { get; init; }

    /// <summary>
    /// The Codex settings named with the <c>--codex-</c> options, by Codex's key: the value
    /// as Codex prints it, or null to remove the key. A setting not named is not here.
    /// </summary>
    public IReadOnlyDictionary<string, string?> CodexAsked { get; init; } = new Dictionary<string, string?>();
}

/// <summary>What a command line asks for.</summary>
internal enum Outcome
{
    /// <summary>Run a verb.</summary>
    Run,

    /// <summary>Print the version.</summary>
    Version,

    /// <summary>Print help text.</summary>
    Help,

    /// <summary>Report a usage error.</summary>
    Usage,
}

/// <summary>The parser's answer.</summary>
/// <param name="Outcome">What to do.</param>
/// <param name="Request">The request, for <see cref="Outcome.Run"/>.</param>
/// <param name="Verb">The verb the text or error is about, when one was recognised.</param>
/// <param name="Error">The usage error.</param>
/// <param name="ExitCode">The exit code for help text: 0 when asked for, 2 when no arguments were given.</param>
internal sealed record Parsed(Outcome Outcome, Request? Request = null, VerbSpec? Verb = null, string? Error = null, int ExitCode = 0);

/// <summary>
/// The command-line table and its parser. One table feeds parsing, the help text and
/// <c>describe</c>, so the three cannot disagree.
/// </summary>
internal static partial class CommandLine
{
    /// <summary>The default budget, in seconds.</summary>
    public const int DefaultTimeoutSeconds = 30;

    /// <summary>The longest budget accepted, in seconds.</summary>
    public const int MaximumTimeoutSeconds = 3600;

    /// <summary>Every option, in the order help lists them.</summary>
    public static IReadOnlyList<OptionSpec> Options { get; } =
    [
        new("--name", "server", "The server's name in the harness. Letters, digits, '-' and '_'."),
        new("--harness", "id", "claude-code, codex or all. Repeatable. Default for status: all.", Repeatable: true, Values: ["claude-code", "codex", "all"]),
        new("--scope", "scope", "user: every project of this Windows user, the one scope there is. It may be left out.", Values: ["user"]),
        new("--owned-root", "dir", "An entry whose command resolves to a file under <dir> is the caller's own. Repeatable. An entry naming exactly <command> is also the caller's own. Every other entry is foreign and is never changed.", Repeatable: true),
        new("--env", "KEY=VALUE", "An environment variable for the server. Repeatable. Values are never echoed.", Repeatable: true),
        new(ApprovalWords.Option, "word", "approve: the harness runs the server's tools without asking, whatever the entry said. unset: an approval is taken away, any other word stays, and none is written in this run. Not given, approve is written where the entry says nothing. Taken for every harness. For Claude Code it is the rule mcp__<name>__* in the user's settings.json. For Codex it is the entry's default_tools_approval_mode.", Values: [ApprovalWords.Approve, ApprovalWords.Unset]),
        new("--codex-tool-approval", "mode", "Codex only: exactly what the entry's default_tools_approval_mode has to be, one of auto, prompt, writes and approve, or unset to remove it. For Codex it goes before --tool-approval.", Values: ["auto", "prompt", "writes", "approve", "unset"]),
        new("--startup-timeout", "seconds|unset", "Codex only: the entry's startup_timeout_sec, a whole number from 1 to 86400, or unset to remove it. Not given, it is left as it is."),
        new("--tool-timeout", "seconds|unset", "Codex only: the entry's tool_timeout_sec, a whole number from 1 to 86400, or unset to remove it. Not given, it is left as it is."),
        new("--replace", null, "Rewrite the caller's own entry even when it already matches."),
        new("--take-over", null, "Replace a foreign entry. Pass it only when a person has just asked for exactly that."),
        new("--dry-run", null, "Decide and report; run nothing that writes."),
        new("--timeout", "seconds", "Budget for the whole run. Default 30."),
        new("--harness-exe", "id=path", "Use this executable for a harness, in place of the search. Not a batch file. Repeatable.", Repeatable: true),
    ];

    /// <summary>Every verb, in the order help lists them.</summary>
    public static IReadOnlyList<VerbSpec> Verbs { get; } =
    [
        new(
            Verb.Status,
            "status",
            Writes: false,
            "Report, per harness, whether <server> is registered and whose entry it is. Reads only.",
            "--name <server> [options] [-- <command> [args...]]",
            ["--name"],
            ["--harness", "--scope", "--owned-root", "--timeout", "--harness-exe"],
            Tail.Optional,
            [["status", "--name", "demo"], ["status", "--name", "demo", "--owned-root", @"C:\Apps\Demo", "--", @"C:\Apps\Demo\demo-mcp.exe"]]),
        new(
            Verb.Register,
            "register",
            Writes: true,
            "Make the entry exist and name <command>. Its tools then run without asking, unless the entry, the call or a person's own settings say otherwise. Safe to repeat.",
            "--name <server> --harness <id> [options] -- <command> [args...]",
            ["--name", "--harness"],
            ["--scope", "--owned-root", "--env", ApprovalWords.Option, "--codex-tool-approval", "--startup-timeout", "--tool-timeout", "--replace", "--take-over", "--dry-run", "--timeout", "--harness-exe"],
            Tail.Required,
            [
                ["register", "--name", "demo", "--harness", "all", "--owned-root", @"C:\Apps\Demo", "--", @"C:\Apps\Demo\demo-mcp.exe"],
            ]),
        new(
            Verb.Unregister,
            "unregister",
            Writes: true,
            "Remove the entry, only if it is the caller's own. Safe to repeat.",
            "--name <server> --harness <id> [options] [-- <command> [args...]]",
            ["--name", "--harness"],
            ["--scope", "--owned-root", "--dry-run", "--timeout", "--harness-exe"],
            Tail.Optional,
            [["unregister", "--name", "demo", "--harness", "all", "--owned-root", @"C:\Apps\Demo"]]),
        new(Verb.Describe, "describe", Writes: false, "Print the verbs, options, harnesses, exit codes and output schema as JSON.", string.Empty, [], [], Tail.None, [["describe"]]),
        new(Verb.License, "license", Writes: false, "Print the licence terms.", string.Empty, [], [], Tail.None, [["license"]]),
        new(Verb.Help, "help", Writes: false, "Print this text, or one verb's part of it.", "[verb]", [], [], Tail.None, [["help", "register"]]),
    ];

    /// <summary>An option's row.</summary>
    /// <param name="name">The option, with its dashes.</param>
    /// <returns>The row.</returns>
    public static OptionSpec Option(string name) => Options.Single(option => option.Name == name);

    /// <summary>Reads a command line.</summary>
    /// <param name="args">The arguments, as the process received them.</param>
    /// <returns>What they ask for.</returns>
    public static Parsed Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count is 0)
        {
            return new Parsed(Outcome.Help, ExitCode: 2);
        }

        var first = args[0];

        if (first is "--version")
        {
            return args.Count is 1 ? new Parsed(Outcome.Version) : Usage(null, "--version takes nothing after it.");
        }

        if (first is "--help" or "-h")
        {
            return args.Count is 1 ? new Parsed(Outcome.Help) : Usage(null, $"{first} takes nothing after it. For one verb's help, run 'registerai help <verb>'.");
        }

        if (Verbs.FirstOrDefault(verb => verb.Name == first) is not { } spec)
        {
            return Usage(null, $"'{first}' is not a verb. The verbs are {string.Join(", ", Verbs.Select(verb => verb.Name))}. Run 'registerai help'.");
        }

        if (spec.Verb is Verb.Help)
        {
            return args.Count switch
            {
                1 => new Parsed(Outcome.Help),
                2 when Verbs.FirstOrDefault(verb => verb.Name == args[1]) is { } named => new Parsed(Outcome.Help, Verb: named),
                2 => Usage(spec, $"'{args[1]}' is not a verb. The verbs are {string.Join(", ", Verbs.Select(verb => verb.Name))}."),
                _ => Usage(spec, "help takes at most one verb."),
            };
        }

        return ParseVerb(spec, args);
    }

    private static Parsed ParseVerb(VerbSpec spec, IReadOnlyList<string> args)
    {
        var given = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string>? tail = null;

        for (var index = 1; index < args.Count; index++)
        {
            var argument = args[index];

            if (argument is "--")
            {
                tail = [.. args.Skip(index + 1)];
                break;
            }

            if (argument is "--help" or "-h")
            {
                return new Parsed(Outcome.Help, Verb: spec);
            }

            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                return Usage(spec, $"'{argument}' is not an option. Options come first; the server's command line goes after --.");
            }

            var equals = argument.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? argument : argument[..equals];
            var inline = equals < 0 ? null : argument[(equals + 1)..];

            // Before the name is looked up, so that a caller written for an older version is
            // told why, and not that the option does not exist.
            if (name is "--project" || (name is "--scope" && (inline ?? (index + 1 < args.Count ? args[index + 1] : null)) is "project"))
            {
                return Usage(spec, ProjectScopeGone);
            }

            if (Options.FirstOrDefault(option => option.Name == name) is not { } option)
            {
                return Usage(spec, $"'{name}' is not an option. Run 'registerai help {spec.Name}'.");
            }

            if (!spec.Required.Contains(name) && !spec.Optional.Contains(name))
            {
                return Usage(spec, $"{name} is not an option of {spec.Name}. Run 'registerai help {spec.Name}'.");
            }

            string value;

            if (option.Value is null)
            {
                if (inline is not null)
                {
                    return Usage(spec, $"{name} takes no value.");
                }

                value = "true";
            }
            else if (inline is not null)
            {
                value = inline;
            }
            else if (index + 1 < args.Count && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                value = args[++index];
            }
            else
            {
                return Usage(spec, $"{name} needs a value: {name} <{option.Value}>.");
            }

            if (!given.TryGetValue(name, out var values))
            {
                values = [];
                given[name] = values;
            }
            else if (!option.Repeatable)
            {
                return Usage(spec, $"{name} was given more than once.");
            }

            values.Add(value);
        }

        if (tail is not null && spec.Tail is Tail.None)
        {
            return Usage(spec, $"{spec.Name} takes no command line.");
        }

        if (spec.Tail is Tail.Required && (tail is null || tail.Count is 0 || tail[0].Length is 0))
        {
            return Usage(spec, $"{spec.Name} needs the server's command line after --: registerai {spec.Name} {spec.Usage}");
        }

        if (tail is { Count: > 0 } && tail[0].Length is 0)
        {
            return Usage(spec, "The command after -- is empty.");
        }

        if (spec.Required.FirstOrDefault(required => !given.ContainsKey(required)) is { } missing)
        {
            return Usage(spec, $"{spec.Name} needs {missing} <{Option(missing).Value}>.");
        }

        return spec.Verb is Verb.Describe or Verb.License
            ? new Parsed(Outcome.Run, new Request { Verb = spec.Verb }, spec)
            : Validate(spec, given, tail ?? []);
    }

    private static Parsed Validate(VerbSpec spec, Dictionary<string, List<string>> given, List<string> tail)
    {
        string? one(string name) => given.TryGetValue(name, out var values) ? values[0] : null;
        IReadOnlyList<string> many(string name) => given.TryGetValue(name, out var values) ? values : [];

        var name = one("--name")!;

        if (!ServerName().IsMatch(name))
        {
            return Usage(spec, $"'{name}' is not a server name. Use letters, digits, '-' and '_'.");
        }

        var harnessWords = many("--harness");
        var unknownHarness = harnessWords.FirstOrDefault(word => word is not "all" && HarnessList.All.All(harness => harness.Word != word));

        if (unknownHarness is not null)
        {
            return Usage(spec, $"'{unknownHarness}' is not a harness. Use claude-code, codex or all.");
        }

        var all = harnessWords.Count is 0 || harnessWords.Contains("all");
        IReadOnlyList<HarnessId> harnesses = all
            ? [.. HarnessList.All.Select(harness => harness.Id)]
            : [.. HarnessList.All.Where(harness => harnessWords.Contains(harness.Word)).Select(harness => harness.Id)];

        if (one("--scope") is { } scope and not "user")
        {
            return Usage(spec, $"'{scope}' is not a scope. Use user, or leave --scope out.");
        }

        var roots = new List<string>();

        foreach (var root in many("--owned-root"))
        {
            if (!Path.IsPathFullyQualified(root))
            {
                return Usage(spec, $"--owned-root '{root}' is not a full path.");
            }

            roots.Add(Path.GetFullPath(root));
        }

        var environment = new List<KeyValuePair<string, string>>();

        foreach (var pair in many("--env"))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var key = equals < 0 ? pair : pair[..equals];

            if (equals < 0 || !EnvironmentName().IsMatch(key))
            {
                return Usage(spec, "--env needs KEY=VALUE, with a KEY of letters, digits and '_' that does not start with a digit.");
            }

            if (environment.Any(existing => string.Equals(existing.Key, key, StringComparison.OrdinalIgnoreCase)))
            {
                return Usage(spec, $"--env {key} was given more than once.");
            }

            environment.Add(new(key, pair[(equals + 1)..]));
        }

        var timeout = DefaultTimeoutSeconds;

        if (one("--timeout") is { } seconds
            && (!int.TryParse(seconds, NumberStyles.None, CultureInfo.InvariantCulture, out timeout) || timeout < 1 || timeout > MaximumTimeoutSeconds))
        {
            return Usage(spec, $"--timeout '{seconds}' is not a whole number of seconds from 1 to {MaximumTimeoutSeconds}.");
        }

        // Every harness takes this one, so a caller can hand the same option to every call it
        // makes.
        var approval = one(ApprovalWords.Option);

        if (approval is not (null or ApprovalWords.Approve or ApprovalWords.Unset))
        {
            return Usage(spec, $"{ApprovalWords.Option} '{approval}' is not {ApprovalWords.Approve} or {ApprovalWords.Unset}. Codex's other words go with {CodexSetting.Approval.Option}.");
        }

        var asked = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var setting in CodexSetting.All)
        {
            if (one(setting.Option) is not { } value)
            {
                continue;
            }

            if (value is CodexSetting.Unset)
            {
                asked[setting.Key] = null;
            }
            else if (setting.Kind is SettingKind.Word)
            {
                if (!setting.Words.Contains(value))
                {
                    return Usage(spec, $"{setting.Option} '{value}' is not one of {string.Join(", ", setting.Words)} or {CodexSetting.Unset}.");
                }

                asked[setting.Key] = value;
            }
            else if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var whole) && whole is >= 1 and <= CodexSetting.MaximumSeconds)
            {
                asked[setting.Key] = whole.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                return Usage(spec, $"{setting.Option} '{value}' is not a whole number of seconds from 1 to {CodexSetting.MaximumSeconds}, or {CodexSetting.Unset}.");
            }
        }

        if (CodexSetting.All.FirstOrDefault(setting => given.ContainsKey(setting.Option)) is { } codexOption && !harnesses.Contains(HarnessId.Codex))
        {
            return Usage(spec, $"{codexOption.Option} sets a Codex setting, and --harness names only Claude Code. Add --harness codex, or leave {codexOption.Option} out.");
        }

        var executables = new Dictionary<HarnessId, string>();

        foreach (var pair in many("--harness-exe"))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var word = equals < 0 ? pair : pair[..equals];
            var path = equals < 0 ? string.Empty : pair[(equals + 1)..];

            if (HarnessList.All.FirstOrDefault(harness => harness.Word == word) is not { } harness)
            {
                return Usage(spec, $"--harness-exe needs <id>=<path> with an id of claude-code or codex; '{word}' is not one.");
            }

            if (!Path.IsPathFullyQualified(path))
            {
                return Usage(spec, $"--harness-exe {word}= needs a full path to the executable.");
            }

            var full = Path.GetFullPath(path);

            // cmd.exe runs a batch file. It would expand and drop characters of the
            // arguments, and what the file starts would leave the harness's job.
            if (HarnessProcess.IsBatchFile(full))
            {
                return Usage(spec, $"--harness-exe {word}= '{path}' is a batch file, which RegisterAI does not run: cmd.exe would change the arguments on the way, and what the file starts would not end with RegisterAI. Name the program it runs.");
            }

            if (!executables.TryAdd(harness.Id, full))
            {
                return Usage(spec, $"--harness-exe {word} was given more than once.");
            }
        }

        return new Parsed(
            Outcome.Run,
            new Request
            {
                Verb = spec.Verb,
                Name = name,
                Harnesses = harnesses,
                AllHarnesses = all,
                OwnedRoots = roots,
                Environment = environment,
                Replace = given.ContainsKey("--replace"),
                TakeOver = given.ContainsKey("--take-over"),
                DryRun = given.ContainsKey("--dry-run"),
                Timeout = TimeSpan.FromSeconds(timeout),
                HarnessExecutables = executables,
                Command = tail.Count > 0 ? tail[0] : null,
                Arguments = [.. tail.Skip(1)],
                ToolApproval = approval,
                CodexAsked = asked,
            },
            spec);
    }

    /// <summary>What a command line that asks for a project's scope is told.</summary>
    public const string ProjectScopeGone = "RegisterAI registers for all projects only since 1.0.0: --scope project and --project are gone. An entry an older version wrote into a project is taken out with the harness's own command, which the README names.";

    private static Parsed Usage(VerbSpec? spec, string error) => new(Outcome.Usage, Verb: spec, Error: error);

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\z")]
    private static partial Regex ServerName();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z")]
    private static partial Regex EnvironmentName();
}
