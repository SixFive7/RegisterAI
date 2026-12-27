// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Runtime.InteropServices;
using RegisterAI;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

using var terminal = new Terminal();

if (OwnJob.Enter() is { } refused)
{
    terminal.WriteDiagnostic($"RegisterAI is in no job of its own, so what it starts would outlive it if it were ended now. {refused}\n");
}

try
{
    return await Cli.RunAsync(args, terminal, Machine.Real());
}
finally
{
    OwnJob.Leave();
}
