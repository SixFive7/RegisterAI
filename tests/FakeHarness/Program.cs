// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Diagnostics;
using System.Text;
using RegisterAI.FakeHarness;

var executable = Environment.ProcessPath ?? "fake.exe";
var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

// The stand-in for the git the app-server's plugin sync starts: it holds whatever it
// inherited until the hold is over, and does nothing else.
if (args is [AppServerModel.StandInArgument])
{
    await Task.Delay(AppServerModel.PluginSyncHold).ConfigureAwait(false);
    return 0;
}

// A process the harness leaves behind. It looks once, and again when a test asks for it.
if (args is [StandIn.Argument, var file])
{
    await lookAsync(file).ConfigureAwait(false);

    for (var left = StandIn.Hold; left > TimeSpan.Zero; left -= TimeSpan.FromMilliseconds(50))
    {
        if (File.Exists(file + StandIn.Ask) && !File.Exists(file + StandIn.Later))
        {
            await lookAsync(file + StandIn.Later).ConfigureAwait(false);
        }

        await Task.Delay(50).ConfigureAwait(false);
    }

    return 0;
}

if (Environment.GetEnvironmentVariable(FirstLook.Variable) is { Length: > 0 } look)
{
    await File.AppendAllTextAsync(look, FirstLook.Take(args)).ConfigureAwait(false);
}

if (StandIn.For(args, Environment.GetEnvironmentVariable) is { } standIn)
{
    if (!standIn.HoldsThePipes)
    {
        FirstLook.KeepStandardHandles();
    }

    startStandIn(StandIn.Argument, standIn.File);

    while (!File.Exists(standIn.File))
    {
        await Task.Delay(20).ConfigureAwait(false);
    }
}

if (AppServerModel.IsAppServer(executable, args))
{
    return await converseAsync().ConfigureAwait(false);
}

var outcome = HarnessModel.Run(
    executable,
    args,
    Environment.CurrentDirectory,
    Environment.GetEnvironmentVariable);

if (outcome.ReadsInput)
{
#pragma warning disable RS0030 // A harness that asks a question reads its input; a scripted call plays one.
    using var input = Console.OpenStandardInput();
#pragma warning restore RS0030
    using var held = new MemoryStream();
    await input.CopyToAsync(held).ConfigureAwait(false);

    if (held.Length > 0)
    {
        return HarnessModel.InputHeldSomething;
    }
}

var written = outcome.Latin1 ? Encoding.Latin1 : utf8;

using (var output = Console.OpenStandardOutput())
{
    await writeAsync(output, outcome.OutputBytes, written.GetBytes(outcome.Output)).ConfigureAwait(false);
}

using (var error = Console.OpenStandardError())
{
    await writeAsync(error, outcome.ErrorBytes, written.GetBytes(outcome.Error)).ConfigureAwait(false);
}

if (outcome.SleepMilliseconds > 0)
{
    await Task.Delay(outcome.SleepMilliseconds).ConfigureAwait(false);
}

return outcome.ExitCode;

// Its file appears whole, so whoever waits for it never reads half a line.
async Task lookAsync(string into)
{
    await File.WriteAllTextAsync(into + ".partial", FirstLook.Take(args)).ConfigureAwait(false);
    File.Move(into + ".partial", into);
}

// A stream's text, or the bytes a rule gives in hex in its place, sent in the parts its
// '|' marks with a pause between them.
static async Task writeAsync(Stream stream, string? bytes, byte[] text)
{
    if (bytes is null)
    {
        await stream.WriteAsync(text).ConfigureAwait(false);

        return;
    }

    foreach (var (part, index) in bytes.Split('|').Select((part, index) => (part, index)))
    {
        if (index > 0)
        {
            await stream.FlushAsync().ConfigureAwait(false);
            await Task.Delay(HarnessModel.BytesPause).ConfigureAwait(false);
        }

        await stream.WriteAsync(Convert.FromHexString(part)).ConfigureAwait(false);
    }
}

// codex app-server: a line in, its answers out, until the input ends or it ends itself.
async Task<int> converseAsync()
{
    var server = AppServerModel.Start(args, Environment.GetEnvironmentVariable, out var refused);

    if (server is null)
    {
        using var refusal = Console.OpenStandardError();
        refusal.Write(utf8.GetBytes(refused!.Error));

        return refused.ExitCode;
    }

    if (server.PluginSync)
    {
        startStandIn(AppServerModel.StandInArgument);
    }

    if (server.Warning is { } warning)
    {
        using var first = Console.OpenStandardError();
        await first.WriteAsync(Encoding.Latin1.GetBytes(warning)).ConfigureAwait(false);
    }

    if (server.Stuck)
    {
        await Task.Delay(StandIn.Hold).ConfigureAwait(false);
    }

    // A byte order mark in front of the first line is left in it, where it makes the
    // line unreadable JSON, as it would for the real one.
#pragma warning disable RS0030 // The model of codex app-server is a conversation over stdin; the fake harness is the one program here that reads it.
    using var input = new StreamReader(Console.OpenStandardInput(), utf8, detectEncodingFromByteOrderMarks: false);
#pragma warning restore RS0030
    using var output = Console.OpenStandardOutput();
    var answers = server.Latin1 ? Encoding.Latin1 : utf8;

    while (await input.ReadLineAsync().ConfigureAwait(false) is { } line)
    {
        foreach (var answer in server.Answer(line))
        {
            await output.WriteAsync(answers.GetBytes(answer + "\n")).ConfigureAwait(false);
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
        error.Write(answers.GetBytes(server.Error));
    }

    return server.ExitCode;
}

// Starts a stand-in the way the real sync starts git: with its output piped back, and
// with every handle this process may hand on, which is what keeps them open after it.
void startStandIn(params string[] arguments)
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

    foreach (var argument in arguments)
    {
        start.ArgumentList.Add(argument);
    }

    using var started = Process.Start(start);
}
