// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Globalization;
using System.Text.RegularExpressions;
using RegisterAI.Harnesses;

namespace RegisterAI;

internal enum Verb
{
    Status,
    Register,
    Unregister,
    Describe,
    License,
    Help,
}

/// <summary>Whether a verb takes the server's command line after --.</summary>
internal enum Tail
{
    None,
    Optional,
    Required,
}

/// <summary>Value is the placeholder in the help, null for a flag. Values lists the words of a fixed choice.</summary>
internal sealed record OptionSpec(string Name, string? Value, string Summary, bool Repeatable = false, IReadOnlyList<string>? Values = null);

/// <summary>Usage is what follows the verb. An example starts with it.</summary>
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

internal enum Setting
{
    StartupTimeout,
    ToolTimeout,
}

internal sealed record Request
{
    public required Verb Verb { get; init; }

    public string Name { get; init; } = string.Empty;

    /// <summary>In the order of the report, each once.</summary>
    public IReadOnlyList<Harness> Harnesses { get; init; } = [];

    /// <summary>False when each harness was named, also when that is all of them: one that is missing then gives exit code 5.</summary>
    public bool AllHarnesses { get; init; }

    /// <summary>Harnesses that are read, last, and not written.</summary>
    public IReadOnlyList<Harness> Excepted { get; init; } = [];

    public IReadOnlyList<string> OwnedRoots { get; init; } = [];

    public IReadOnlyList<KeyValuePair<string, string>> Environment { get; init; } = [];

    public bool Replace { get; init; }

    public bool TakeOver { get; init; }

    public bool DryRun { get; init; }

    /// <summary>The time for the whole run, all harnesses together.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(CommandLine.DefaultTimeoutSeconds);

    public IReadOnlyDictionary<Harness, string> HarnessExecutables { get; init; } = new Dictionary<Harness, string>();

    public string? Command { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = [];

    public string? ToolApproval { get; init; }

    /// <summary>In seconds. A limit that is absent here stays as it is, and null removes it.</summary>
    public IReadOnlyDictionary<Setting, int?> Settings { get; init; } = new Dictionary<Setting, int?>();

    public Request Masked(string mark) => this with { Environment = [.. Environment.Select(pair => KeyValuePair.Create(pair.Key, mark))] };
}

internal enum Outcome
{
    Run,
    Version,
    Help,
    Usage,
}

/// <summary>What the command line asks for. Help that nobody asked for, on an empty command line, exits 2.</summary>
internal sealed record Parsed(Outcome Outcome, Request? Request = null, VerbSpec? Verb = null, string? Error = null, int ExitCode = 0);

/// <summary>The tables of verbs and options, which the parser, help and describe share, and the parser.</summary>
internal static partial class CommandLine
{
    public const int DefaultTimeoutSeconds = 30;

    public const int MaximumTimeoutSeconds = 3600;

    public const int MaximumLimitSeconds = 86400;

    public static readonly (string Option, Setting Setting, string What)[] Limits = [("--startup-timeout", Setting.StartupTimeout, "the server to start"), ("--tool-timeout", Setting.ToolTimeout, "one call of a tool")];

    private static readonly string[] HarnessWords = [.. HarnessList.All.Select(harness => harness.Info.Id), "all"];

    public static IReadOnlyList<OptionSpec> Options { get; } =
    [
        new("--name", "server", "The server's name in the harness: ASCII letters, digits, '-' and '_'. For every harness: begin with a letter or a digit, at most 32 characters, no '__' and no '_' at the end."),
        new("--owned-root", "dir", "The full path of your server's folder. An entry is yours when its program is in that folder or is <command>, whatever its arguments. Any other is foreign, and only register with --take-over replaces it. Repeatable.", Repeatable: true),
        new("--env", "KEY=VALUE", "An environment variable for the server. The output has its name and not its value. Repeatable.", Repeatable: true),
        new(ApprovalWords.Option, "word", ApprovalText(), Values: [.. HarnessList.All.SelectMany(harness => Words(harness.Info)).Distinct()]),
        new("--replace", null, "Write your entry again with exactly the arguments and variables of this call. Without it, an entry that starts the same program keeps its own."),
        new("--take-over", null, "Replace a foreign entry. Pass it only when a person has just asked for exactly that."),
        new("--dry-run", null, "Report what would happen, and write nothing."),
        new("--timeout", "seconds", $"The time for the whole run, from 1 to {MaximumTimeoutSeconds} seconds. Default {DefaultTimeoutSeconds}."),
        .. Limits.Select(limit => new OptionSpec(limit.Option, "seconds|unset", LimitText(limit.What, limit.Setting))),
        new("--harness", "id", $"Seldom needed: without it the call is for every harness, also one that a later version adds. For one alone: {Either(HarnessWords)}. Repeatable.", Repeatable: true, Values: HarnessWords),
        new("--except-harness", "id", "Seldom needed: every harness but this one. Its entry is read and not written, so one that is there stays until unregister removes it. Not together with --harness. Repeatable.", Repeatable: true, Values: HarnessWords[..^1]),
        new("--harness-exe", "id=path", "Seldom needed: the full path of this harness's program, in place of the search. Repeatable, once for each harness.", Repeatable: true),
    ];

    public static IReadOnlyList<VerbSpec> Verbs { get; } =
    [
        new(
            Verb.Status,
            "status",
            Writes: false,
            "Report the entry of <server> in each harness, and whether it is yours: give --owned-root or <command> for that. Reads only.",
            "--name <server> [options] [-- <command> [args...]]",
            ["--name"],
            ["--owned-root", "--timeout", "--harness", "--harness-exe"],
            Tail.Optional,
            [["status", "--name", "demo"], ["status", "--name", "demo", "--owned-root", @"C:\Apps\Demo", "--", @"C:\Apps\Demo\demo-mcp.exe"]]),
        new(
            Verb.Register,
            "register",
            Writes: true,
            "Add the entry, or point yours at <command>. The harness then runs the server's tools without asking, unless a setting says otherwise. Safe to repeat.",
            "--name <server> [options] -- <command> [args...]",
            ["--name"],
            ["--owned-root", "--env", ApprovalWords.Option, "--replace", "--take-over", "--dry-run", "--timeout", "--startup-timeout", "--tool-timeout", "--harness", "--except-harness", "--harness-exe"],
            Tail.Required,
            [
                ["register", "--name", "demo", "--owned-root", @"C:\Apps\Demo", "--", @"C:\Apps\Demo\demo-mcp.exe"],
            ]),
        new(
            Verb.Unregister,
            "unregister",
            Writes: true,
            "Remove the entry when it is yours: give --owned-root or <command> for that. Safe to repeat.",
            "--name <server> [options] [-- <command> [args...]]",
            ["--name"],
            ["--owned-root", "--dry-run", "--timeout", "--harness", "--harness-exe"],
            Tail.Optional,
            [["unregister", "--name", "demo", "--owned-root", @"C:\Apps\Demo"]]),
        new(Verb.Describe, "describe", Writes: false, "Print the verbs, options, harnesses, exit codes and output schema as JSON.", string.Empty, [], [], Tail.None, [["describe"]]),
        new(Verb.License, "license", Writes: false, "Print the licence terms.", string.Empty, [], [], Tail.None, [["license"]]),
        new(Verb.Help, "help", Writes: false, "Print this text, or one verb's part of it.", "[verb]", [], [], Tail.None, [["help", "register"]]),
    ];

    private static string[] Words(HarnessInfo harness) => [ApprovalWords.Approve, ApprovalWords.Unset, .. harness.ApprovalWords];

    private static string Either(IReadOnlyList<string> words) => string.Join(", ", words.SkipLast(1)) + " or " + words[^1];

    private static string ApprovalText() =>
        "approve: the harness runs the server's tools without asking, also where a setting for this server asks. unset: an approval is taken away and none is written. Without this option the tools are approved where nothing is set, so to leave the choice to the harness, pass unset every time. A setting that refuses always stays."
        + string.Concat(HarnessList.All.Select(harness => harness.Info).Where(harness => harness.ApprovalWords.Count > 0).Select(harness => $" {harness.Name} also takes {Either(harness.ApprovalWords)}, with --harness {harness.Id} and no other harness."));

    private static string LimitText(string what, Setting setting) =>
        $"Seldom needed: how long the harness waits for {what}, from 1 to {MaximumLimitSeconds} seconds, or unset for its own limit. Not given, the limit stays as it is. RegisterAI sets it in {string.Join(" and ", HarnessList.All.Where(harness => harness.Info.Settings.Contains(setting)).Select(harness => harness.Info.Name))}.";

    public static OptionSpec Option(string name) => Options.Single(option => option.Name == name);

    public static Parsed Parse(IReadOnlyList<string> args)
    {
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
            return Usage(spec, $"'{name}' is not a server name. Use ASCII letters, digits, '-' and '_'.");
        }

        var harnessWords = many("--harness");
        var unknownHarness = harnessWords.FirstOrDefault(word => word is not "all" && HarnessList.All.All(harness => harness.Info.Id != word));

        if (unknownHarness is not null)
        {
            return Usage(spec, $"'{unknownHarness}' is not a harness. Use {Either(HarnessWords)}.");
        }

        var exceptedWords = many("--except-harness");

        if (exceptedWords.FirstOrDefault(word => HarnessList.All.All(harness => harness.Info.Id != word)) is { } unknown)
        {
            return Usage(spec, $"'{unknown}' is not a harness that can be left out. Use {Either(HarnessWords[..^1])}.");
        }

        if (exceptedWords.Count > 0 && harnessWords.Count > 0)
        {
            return Usage(spec, "--except-harness and --harness do not go together. Pass one of the two.");
        }

        var all = harnessWords.Count is 0 || harnessWords.Contains("all");
        List<Harness> harnesses = [.. HarnessList.All.Where(harness => all || harnessWords.Contains(harness.Info.Id))];

        var roots = new List<string>();

        foreach (var root in many("--owned-root"))
        {
            // Two backslashes, or a computer without a share, are full paths to .NET, and no folder.
            if (!Path.IsPathFullyQualified(root) || Path.GetFullPath(root) is not { } full || (full.StartsWith(@"\\", StringComparison.Ordinal) && !full.Trim('\\').Contains('\\', StringComparison.Ordinal)))
            {
                return Usage(spec, $"--owned-root '{root}' is not the full path of a folder.");
            }

            roots.Add(full);
        }

        var environment = new List<KeyValuePair<string, string>>();

        foreach (var pair in many("--env"))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var key = equals < 0 ? pair : pair[..equals];

            if (equals < 0 || !EnvironmentName().IsMatch(key))
            {
                return Usage(spec, "--env needs KEY=VALUE, with a KEY of ASCII letters, digits and '_' that does not start with a digit.");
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

        // Every selected harness must accept the approval word. Only explicitly named
        // harnesses must support each requested time limit.
        var approval = one(ApprovalWords.Option);

        if (approval is not null && harnesses.Find(harness => !Words(harness.Info).Contains(approval))?.Info is { } without)
        {
            var other = HarnessList.All.Any(harness => harness.Info.ApprovalWords.Contains(approval)) ? " Name with --harness only harnesses that take it." : string.Empty;

            return Usage(spec, $"{ApprovalWords.Option} '{approval}' is not a word for {without.Name}, which takes {Either(Words(without))}.{other}");
        }

        var settings = new Dictionary<Setting, int?>();

        foreach (var (option, setting, _) in Limits)
        {
            if (one(option) is not { } value)
            {
                continue;
            }

            if (!all && harnesses.Find(harness => !harness.Info.Settings.Contains(setting))?.Info is { } lacking)
            {
                return Usage(spec, $"RegisterAI sets no {option} in {lacking.Name}. Leave --harness out, or name only harnesses in which it does.");
            }

            if (value is ApprovalWords.Unset)
            {
                settings[setting] = null;
            }
            else if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var whole) && whole is >= 1 and <= MaximumLimitSeconds)
            {
                settings[setting] = whole;
            }
            else
            {
                return Usage(spec, $"{option} '{value}' is not a whole number of seconds from 1 to {MaximumLimitSeconds}, or {ApprovalWords.Unset}.");
            }
        }

        var executables = new Dictionary<Harness, string>();

        foreach (var pair in many("--harness-exe"))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var word = equals < 0 ? pair : pair[..equals];
            var path = equals < 0 ? string.Empty : pair[(equals + 1)..];

            if (HarnessList.All.FirstOrDefault(harness => harness.Info.Id == word) is not { } harness)
            {
                return Usage(spec, $"--harness-exe needs <id>=<path> with an id of {Either(HarnessWords[..^1])}; '{word}' is not one.");
            }

            if (!Path.IsPathFullyQualified(path))
            {
                return Usage(spec, $"--harness-exe {word}= needs a full path to the executable.");
            }

            var full = Path.GetFullPath(path);

            // A harness may use a batch file to locate its executable. Never run the batch file.
            if (HarnessProcess.IsBatchFile(full) && !HarnessProcess.IsBatchFile(harness.Info.Executable))
            {
                return Usage(spec, $"--harness-exe {word}= '{path}' is a batch file, which RegisterAI does not start: cmd.exe would change the arguments on the way. Name the program it runs.");
            }

            if (!executables.TryAdd(harness, full))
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
                Excepted = [.. harnesses.Where(harness => exceptedWords.Contains(harness.Info.Id))],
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
                Settings = settings,
            },
            spec);
    }

    private static Parsed Usage(VerbSpec? spec, string error) => new(Outcome.Usage, Verb: spec, Error: error);

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\z")]
    private static partial Regex ServerName();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*\z")]
    private static partial Regex EnvironmentName();
}
