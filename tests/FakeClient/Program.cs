// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text;
using RegisterAI.FakeClient;

var executable = Environment.ProcessPath ?? "fake.exe";
var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

// The stand-in for the git the app-server's plugin sync starts: it holds whatever it
// inherited until the hold is over, and does nothing else.
if (args is [AppServerModel.StandInArgument])
{
    await Task.Delay(AppServerModel.PluginSyncHold).ConfigureAwait(false);
    return 0;
}

if (AppServerModel.IsAppServer(executable, args))
{
    return await converseAsync().ConfigureAwait(false);
}

var outcome = ClientModel.Run(
    executable,
    args,
    Environment.CurrentDirectory,
    Environment.GetEnvironmentVariable);

using (var output = Console.OpenStandardOutput())
{
    output.Write(utf8.GetBytes(outcome.Output));
}

using (var error = Console.OpenStandardError())
{
    error.Write(utf8.GetBytes(outcome.Error));
}

if (outcome.SleepMilliseconds > 0)
{
    await Task.Delay(outcome.SleepMilliseconds).ConfigureAwait(false);
}

return outcome.ExitCode;

// codex app-server: a line in, its answers out, until the input ends or it ends itself.
async Task<int> converseAsync()
{
    var server = AppServerModel.Start(executable, args, Environment.CurrentDirectory, Environment.GetEnvironmentVariable, out var refused);

    if (server is null)
    {
        using var refusal = Console.OpenStandardError();
        refusal.Write(utf8.GetBytes(refused!.Error));

        return refused.ExitCode;
    }

    if (server.PluginSync)
    {
        startStandIn();
    }

#pragma warning disable RS0030 // The model of codex app-server is a conversation over stdin; the fake client is the one program here that reads it.
    using var input = new StreamReader(Console.OpenStandardInput(), utf8);
#pragma warning restore RS0030
    using var output = Console.OpenStandardOutput();

    while (await input.ReadLineAsync().ConfigureAwait(false) is { } line)
    {
        foreach (var answer in server.Answer(line))
        {
            await output.WriteAsync(utf8.GetBytes(answer + "\n")).ConfigureAwait(false);
            await output.FlushAsync().ConfigureAwait(false);
        }

        if (server.Ended)
        {
            break;
        }
    }

    server.EndOfInput();

    using (var error = Console.OpenStandardError())
    {
        error.Write(utf8.GetBytes(server.Error));
    }

    return server.ExitCode;
}

// Starts the stand-in the way the real sync starts git: with its output piped back, and
// with every handle this process may hand on, which is what keeps them open after it.
void startStandIn()
{
    var start = new ProcessStartInfo(executable)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = utf8,
        StandardErrorEncoding = utf8,
    };

    start.ArgumentList.Add(AppServerModel.StandInArgument);

    using var standIn = Process.Start(start);
}
