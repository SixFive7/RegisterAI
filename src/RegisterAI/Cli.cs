// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

namespace RegisterAI;

internal static class Cli
{
    /// <summary>A run whose document does not reach stdout whole has failed, whatever it did.</summary>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, Terminal terminal, Machine machine)
    {
        Request? request = null;
        byte[] document;
        int exitCode;

        try
        {
            var parsed = CommandLine.Parse(args);

            request = parsed.Request;
            (document, exitCode) = await DocumentAsync(parsed, machine);
        }
#pragma warning disable CA1031 // The run's boundary: a defect in this tool is reported as a document and exit code 1, never as a crash with nothing on stdout.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            terminal.WriteDiagnostic(failure + "\n");

            var where = request?.Verb is Verb.Register or Verb.Unregister ? $" Run 'registerai status --name {request.Name}' with the same --owned-root or command to see what each harness holds." : string.Empty;

            exitCode = 1;
            document = Report.Stopped(exitCode, $"RegisterAI stopped on an unexpected error: {failure.GetType().Name}: {failure.Message.TrimEnd('.')}.{where}", request is null ? null : Report.Name(request.Verb), request);
        }

        if (terminal.WriteOutput(document) is { } problem)
        {
            terminal.WriteDiagnostic($"RegisterAI could not write to its standard output: {problem} The run itself ended with exit code {exitCode}.\n");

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
                var result = await Engine.RunAsync(request, machine);

                return (Report.Document(request, result), result.ExitCode);
        }
    }

    private static byte[] Text(string text) => Terminal.Utf8.GetBytes(text.ReplaceLineEndings("\n"));
}
