// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

/// <summary>Reads the command line and writes the one document the run produces.</summary>
internal static class Cli
{
    /// <summary>
    /// Runs one command line. It does not end with exit code 0 without its document on
    /// stdout: one that could not be written is a failure of its own, said on stderr.
    /// </summary>
    /// <param name="args">The arguments.</param>
    /// <param name="terminal">Where the document goes.</param>
    /// <param name="machine">The machine the harnesses are on.</param>
    /// <returns>The exit code.</returns>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, Terminal terminal, Machine machine)
    {
        ArgumentNullException.ThrowIfNull(terminal);
        ArgumentNullException.ThrowIfNull(machine);

        Request? request = null;
        byte[] document;
        int exitCode;

        try
        {
            var parsed = CommandLine.Parse(args);

            request = parsed.Request;
            (document, exitCode) = await DocumentAsync(parsed, machine).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The run's boundary: a defect in this tool is reported as a document and exit code 1, never as a crash with nothing on stdout.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            terminal.WriteDiagnostic(failure + "\n");

            var where = request?.Verb is Verb.Register or Verb.Unregister ? " Run 'registerai status' to see what each harness holds." : string.Empty;

            exitCode = 1;
            document = Report.Stopped(exitCode, $"RegisterAI stopped on an unexpected error: {failure.GetType().Name}: {failure.Message.TrimEnd('.')}.{where}", request is null ? null : Report.Name(request.Verb), request);
        }

        if (terminal.WriteOutput(document) is { } problem)
        {
            terminal.WriteDiagnostic($"RegisterAI could not write to its standard output: {problem} What was asked itself ended with exit code {exitCode}.\n");

            return exitCode is 0 ? 1 : exitCode;
        }

        return exitCode;
    }

    private static async Task<(byte[] Document, int ExitCode)> DocumentAsync(Parsed parsed, Machine machine)
    {
        switch (parsed.Outcome)
        {
            case Outcome.Version:
                return (Text(ToolVersion.Text + "\n"), 0);

            case Outcome.Help:
                return (Text(parsed.Verb is { } verb ? HelpText.For(verb) : HelpText.Full()), parsed.ExitCode);

            case Outcome.Usage:
                return (Report.Stopped(2, parsed.Error!, parsed.Verb?.Name), 2);

            default:
                break;
        }

        var request = parsed.Request!;

        switch (request.Verb)
        {
            case Verb.Describe:
                return (Describe.Document(), 0);

            case Verb.License:
                return (Text(LicenseText.Read()), 0);

            default:
                var result = await Engine.RunAsync(request, machine).ConfigureAwait(false);

                return (Report.Document(request, result), result.ExitCode);
        }
    }

    private static byte[] Text(string text) => Terminal.Utf8.GetBytes(text.ReplaceLineEndings("\n"));
}
