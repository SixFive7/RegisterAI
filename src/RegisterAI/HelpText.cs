// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using RegisterAI.Harnesses;

namespace RegisterAI;

/// <summary>The help, made from the same tables as describe.</summary>
internal static class HelpText
{
    private const int Width = 100;
    private const int OptionColumn = 28;

    /// <summary>What PowerShell takes for a single quote.</summary>
    private const string Quotes = "'\u2018\u2019\u201A\u201B";

    /// <summary>What RegisterAI is, also in describe.</summary>
    public static IReadOnlyList<string> Summary { get; } =
    [
        "Registers a local MCP server in the coding harnesses of the current Windows user.",
        "It never prompts, and never reads stdin.",
        "An entry applies in every project, except one that has an entry of that name itself.",
        .. HarnessList.All.Select(harness => harness.Info.Writing).OfType<string>(),
        "It writes nothing in the registry.",
    ];

    public static string Full()
    {
        var text = new StringBuilder();

        _ = text.Append("RegisterAI ").Append(ToolVersion.Text).Append('\n');

        foreach (var line in Summary)
        {
            Paragraph(text, line, indent: string.Empty);
        }

        Section(text, "USAGE");
        foreach (var verb in CommandLine.Verbs)
        {
            _ = text.Append(("  registerai " + verb.Name.PadRight(10) + " " + verb.Usage).TrimEnd()).Append('\n');
        }

        _ = text.Append("  registerai --version\n");

        Section(text, "VERBS");
        foreach (var verb in CommandLine.Verbs)
        {
            Row(text, "  " + verb.Name.PadRight(12), verb.Summary);
        }

        Section(text, "EXAMPLES");
        foreach (var example in CommandLine.Verbs.Where(verb => verb.Verb is Verb.Status or Verb.Register or Verb.Unregister).SelectMany(verb => verb.Examples))
        {
            _ = text.Append("  ").Append(Example(example)).Append('\n');
        }

        Section(text, "OPTIONS");
        Options(text, CommandLine.Options);

        Section(text, "STATES");
        foreach (var (_, word, meaning) in Vocabulary.States)
        {
            Row(text, "  " + word.PadRight(12), meaning);
        }

        Section(text, "ACTIONS");
        foreach (var (_, word, meaning) in Vocabulary.Actions)
        {
            Row(text, "  " + word.PadRight(20), meaning);
        }

        Section(text, "ADVICE");
        foreach (var (code, meaning) in Vocabulary.Advice)
        {
            Row(text, "  " + code.PadRight(24), meaning);
        }

        Section(text, "OUTPUT");
        Paragraph(text, "status, register, unregister, describe and every usage error write one JSON document to stdout. help, license and --version write text. Diagnostics go to stderr. 'registerai describe' has the schema.");

        Section(text, "EXIT CODES");
        foreach (var (code, _, meaning) in Vocabulary.ExitCodes)
        {
            Row(text, "  " + code + "  ", meaning);
        }

        Paragraph(text, "With several harnesses, the code is the first that applies of " + string.Join(", ", Vocabulary.ExitCodeOrder) + ". A dry run returns 1 when it finds that the change would fail.");

        Section(text, "QUOTING");
        Paragraph(text, "What follows -- reaches the harness as your shell passes it on. Give a full path. In PowerShell and bash, single quotes keep a $ as it is. cmd.exe replaces %NAME% even between double quotes. --dry-run shows what arrived.");

        return text.ToString();
    }

    public static string For(VerbSpec verb)
    {
        var text = new StringBuilder();

        _ = text.Append("registerai ").Append(verb.Name);

        if (verb.Usage.Length > 0)
        {
            _ = text.Append(' ').Append(verb.Usage);
        }

        _ = text.Append("\n\n");
        Paragraph(text, verb.Summary, indent: string.Empty);

        var options = CommandLine.Options.Where(option => verb.Required.Contains(option.Name) || verb.Optional.Contains(option.Name)).ToList();

        Section(text, "EXAMPLES");
        foreach (var example in verb.Examples)
        {
            _ = text.Append("  ").Append(Example(example)).Append('\n');
        }

        if (options.Count > 0 || verb.Tail is not Tail.None)
        {
            Section(text, "OPTIONS");
            Options(text, options, verb.Tail is not Tail.None);
        }

        _ = text.Append("\nRun 'registerai help' for states, actions, advice, output and exit codes.\n");

        return text.ToString();
    }

    /// <summary>An option's placeholder as the help shows it: a word in lower case gets angle brackets, KEY=VALUE none.</summary>
    public static string Placeholder(OptionSpec option) =>
        option.Value is null
            ? string.Empty
            : string.Join('=', option.Value.Split('=').Select(part => part.Any(char.IsLower) ? "<" + part + ">" : part));

    public static string Example(IEnumerable<string> arguments) =>
        "registerai " + string.Join(' ', arguments.Select(Quote));

    /// <summary>An argument as PowerShell takes it literally. The examples have none that bash would read otherwise.</summary>
    public static string Quote(string argument) =>
        argument.Length > 0 && argument.All(character => char.IsAsciiLetterOrDigit(character) || "-_.:/=".Contains(character, StringComparison.Ordinal))
            ? argument
            : "'" + Quotes.Aggregate(argument, (text, quote) => text.Replace($"{quote}", $"{quote}{quote}", StringComparison.Ordinal)) + "'";

    private static void Options(StringBuilder text, IEnumerable<OptionSpec> options, bool withTail = true)
    {
        foreach (var option in options)
        {
            var left = Placeholder(option) is { Length: > 0 } placeholder ? option.Name + " " + placeholder : option.Name;

            if (left.Length >= OptionColumn - 2)
            {
                _ = text.Append("  ").Append(left).Append('\n');
                Paragraph(text, option.Summary, new string(' ', OptionColumn));
            }
            else
            {
                Row(text, "  " + left.PadRight(OptionColumn - 2), option.Summary);
            }
        }

        if (withTail)
        {
            Row(text, "  " + "-- <command> [args...]".PadRight(OptionColumn - 2), "The server's command line, passed on argument by argument.");
        }
    }

    private static void Section(StringBuilder text, string title) => text.Append('\n').Append(title).Append('\n');

    private static void Paragraph(StringBuilder text, string sentence, string indent = "  ") =>
        Wrap(text, indent, indent, sentence);

    private static void Row(StringBuilder text, string left, string meaning) =>
        Wrap(text, left, new string(' ', left.Length), meaning);

    private static void Wrap(StringBuilder text, string first, string rest, string words)
    {
        var line = new StringBuilder(first);
        var prefixLength = first.Length;

        foreach (var word in words.Split(' '))
        {
            if (line.Length > prefixLength && line.Length + 1 + word.Length > Width)
            {
                _ = text.Append(line.ToString().TrimEnd()).Append('\n');
                _ = line.Clear().Append(rest);
                prefixLength = rest.Length;
            }

            if (line.Length > prefixLength)
            {
                _ = line.Append(' ');
            }

            _ = line.Append(word);
        }

        _ = text.Append(line.ToString().TrimEnd()).Append('\n');
    }
}
