# The clients, as measured

What RegisterAI relies on in each client, with the version it was measured at. Every
fact in a table here is held by a test in `RealClientTests`, which runs this machine's
own clients, copied into scratch, with `CLAUDE_CONFIG_DIR`, `CODEX_HOME`, `USERPROFILE`
and `HOME` pointed into scratch, except the table on starting a client, which
`ClientStartTests` holds against the fake client. To re-establish all of it, publish and
run the suite; to see one fact, run its test. A fact in a list is not held by a test, and says how it was
measured.

Measured 2026-10-04 at Claude Code 2.1.289 and codex-cli 0.159.0-alpha.12.1, on
Windows 11 x64.

## Claude Code

| Fact | Test |
|---|---|
| `mcp add <name> --scope user --env K=V -- <command> <args>` exits 0 and stores the command, the arguments and the variable exactly as given | `TheRealClientsRegisterReadBackAndRemove(user)` |
| The same with `--scope project`, run in the project folder, writes `<project>\.mcp.json` | `TheRealClientsRegisterReadBackAndRemove(project)` |
| A duplicate add exits 1 with `already exists in user config` | `TheRealClientsSpeakTheDialectTheFakeModels` |
| Removing nothing exits 1 with `No MCP server named "<name>" in user scope`, and at project scope with `... in .mcp.json` | `TheRealClientsSpeakTheDialectTheFakeModels` |
| `${LOCALAPPDATA}` in a command is stored as written at both scopes | `AVariableIsStoredVerbatimAtBothScopes` |
| A path with a non-ASCII letter is stored and read back unchanged | `ANonAsciiPathSurvivesTheRealClients` |
| With `.config.json` in its configuration folder, user entries go there and not into `.claude.json` | `ClaudeCodeKeepsItsUserEntriesInConfigJsonWhenThatFileExists` |

RegisterAI does not read the wording. It confirms every write by reading the entry
back, so a client that changes its words changes only what `said` shows.

## Codex

| Fact | Test |
|---|---|
| `mcp add <name> --env K=V -- <command> <args>` exits 0, and an add over an existing name replaces the entry | `TheRealClientsSpeakTheDialectTheFakeModels` |
| Removing nothing exits 0 | `TheRealClientsSpeakTheDialectTheFakeModels` |
| `mcp list --json` prints an array of objects with `name` and a `transport` holding `type`, `command`, `args` and `env`; `env` is an object of names and values, or null | `TheRealClientsSpeakTheDialectTheFakeModels` |
| With `CODEX_HOME` set to `<project>\.codex`, add, list and remove act on that folder's `config.toml` | `TheRealClientsRegisterReadBackAndRemove(project)` |
| A run leaves empty `tmp\arg0` folders in its home; RegisterAI removes them from a project, and only while they are empty | `TheRealClientsRegisterReadBackAndRemove(project)` |
| `${LOCALAPPDATA}` in a command is stored as written | `AVariableIsStoredVerbatimAtBothScopes` |

`mcp list --json` prints environment values. RegisterAI keeps only the names.

That Codex does not expand a variable when it starts a server is not held by a test
here. It was measured on 2026-09-24 at codex-cli 0.155.0-alpha.9.2: a command written
with `${LOCALAPPDATA}`, `$LOCALAPPDATA`, `%LOCALAPPDATA%` or `~` started nothing in 48
attempts. RegisterAI's ownership rule follows it: Codex commands are compared as
written.

## Codex settings

Measured 2026-12-15 at codex-cli 0.178.0-alpha.5, on Windows 11 x64.

| Fact | Test |
|---|---|
| `codex app-server` answers `initialize`, then takes `config/value/write` with a `keyPath` of `mcp_servers.<name>.<key>`, a `value` and a `mergeStrategy` of `replace`, and answers with the `status` `ok`; a value of null removes the key | `TheRealCodexTakesItsSettingsTheWayTheFakeModelsThem` |
| An approval word Codex does not know, a server that does not exist and a method the app-server does not have are each refused with code -32600 | `TheRealCodexTakesItsSettingsTheWayTheFakeModelsThem` |
| The app-server exits 0 when its input ends | `TheRealCodexTakesItsSettingsTheWayTheFakeModelsThem` |
| Started with `-c features.plugins=false`, the app-server leaves no `.tmp` folder in its home, which is where the plugin sync takes its lock | `TheRealCodexTakesItsSettingsTheWayTheFakeModelsThem`, `ThePublishedRegisterSetsTheCodexSettingsOnTheRealCodex` |
| `mcp get <name>` prints `startup_timeout_sec`, `tool_timeout_sec` and `default_tools_approval_mode` after the entry's `env` line, each only when it is set, so an argument holding a line break comes before them and RegisterAI reads each key only below that line | `TheRealCodexTakesItsSettingsTheWayTheFakeModelsThem` |
| With `-c mcp_servers.<name>.enabled=true`, `mcp get` of a name with no entry exits 1 with `invalid transport`; without it, with `No MCP server named` | `TheRealCodexTakesItsSettingsTheWayTheFakeModelsThem` |
| `mcp add` over an existing name writes the entry without its settings | `TheRealCodexTakesItsSettingsTheWayTheFakeModelsThem` |
| The published executable sets, changes, keeps across a rewrite and clears the settings, and starts no app-server when they read as asked. At project scope, since 2026-12-21 at codex-cli 0.179.0-alpha.5.1, it approves the tools and writes a setting through a scratch home, keeps a person's comment and key in the project's file, and leaves only `config.toml` in the project's `.codex` folder and no scratch home in the temporary folder | `ThePublishedRegisterSetsTheCodexSettingsOnTheRealCodex` |
| Since 2026-12-21 at codex-cli 0.179.0-alpha.5.1, the published executable writes the caller's own entry again in place, at user scope and at project scope: a person's comment, `enabled = false`, `disabled_tools` and a rule for one tool stay in the file, the arguments and the variables are as asked, a variable of the old entry is gone, and nothing is left in the project's `.codex` folder but `config.toml` | `ThePublishedRegisterRewritesTheRealCodexEntryInPlace` |

These are not held by a test:

- Measured by hand the same day: `mcp get --json` and `mcp list --json` print
  `startup_timeout_sec` and `tool_timeout_sec`, as `60.0` and `700.0`, and not
  `default_tools_approval_mode`. That is why the read is the text form.
- Measured the same day with a probe that started the app-server in scratch homes:
  without `-c features.plugins=false`, each of 4 starts ran
  `git ls-remote https://github.com/openai/plugins.git HEAD` 190 to 400 ms after its
  start, for its curated plugin sync, and that git was still running 45 s after the
  app-server exited, holding the app-server's output open. With the override, 4 of 4
  starts started no process.
- Measured 2026-12-21 at codex-cli 0.178.0-alpha.5, through `codex app-server` and its
  `mcpServer/tool/call` in a scratch home, with a server that answers late:
  - With neither timeout set, a call answered after 330 s was given up at 300.0 s. A
    server that needed 45 s to answer `initialize` failed after 60 s: Codex ended it at
    30 s, started it once more and gave that one 30 s as well.
  - With `tool_timeout_sec = 700` the same call came back at 330.0 s, and with
    `startup_timeout_sec = 60` the same server was ready at 45 s.
  - When a call's time is up, Codex sends the server `notifications/cancelled` with the
    call's `requestId`. A `notifications/progress` every second, with the token Codex
    gave, did not extend the time. Both were the same at codex-cli 0.179.0-alpha.5.1.
- Measured 2026-12-21 at codex-cli 0.179.0-alpha.5.1, in a scratch home whose entry held
  `enabled`, `disabled_tools`, `default_tools_approval_mode` and a table
  `[mcp_servers.demo.tools.send]` with `approval_mode = "prompt"`: `mcp get` printed
  `disabled_tools` and the approval mode and no rule for one tool, and `mcp get --json`
  printed `disabled_tools` and neither of the other two. `mcp add` over the name left a
  table holding only `command`.
- Measured 2026-12-21 at codex-cli 0.179.0-alpha.5.1, in scratch homes, for the settings
  at project scope:
  - A user configuration holding only `[mcp_servers.demo]` with
    `default_tools_approval_mode`, the entry's command being in the project's file, made
    `mcp list`, `mcp get` and `exec` fail in a folder outside the project with
    `invalid transport in mcp_servers.demo`, exit 1. So the approval of a project's server
    cannot go into the user's file.
  - A write whose `filePath` names any file but the home's own `config.toml` was refused
    with `configLayerReadonly`, `Only writes to the user config are allowed`.
  - Started with `CODEX_HOME` set to a scratch home holding a copy of a project's
    `config.toml`, the app-server wrote the settings into the copy and kept its comments
    and every other key, and the copy put back read as written in the trusted project.
  - In a fresh home the app-server left 73 or 74 files, about 1 MB, in a tree four
    folders deep: the `goals_1`, `logs_2`, `memories_1`, `queue_1` and `state_5`
    databases with their `-shm` and `-wal` files, `installation_id`, a log under
    `.sandbox` and the system skills under `skills\.system`. A conversation in a fresh home
    took 0.69, 0.41, 0.40, 0.44 and 0.38 s with the executable warm, and 9.74 s at the
    executable's first start.
  - With two servers and a `notify` program in the copy, each a `cmd.exe` line that
    writes a file when it runs, the app-server started none of them while it wrote two
    settings, nor in the 5 s after it exited; the same line run directly wrote its file.
  - In a home whose `config.toml` is not valid TOML, every write was answered with error
    -32603, `failed to load configuration`, and nothing was written.
  - Started in a folder holding a `.codex\config.toml` of its own, the app-server looked
    at it: untrusted, it wrote an ERROR line that a project's own configuration, hooks
    and exec policies are not loaded from that folder, but skills are; trusted, it wrote
    nothing. Either way `config/read` named the session's flags, the home's
    `config.toml` and the system's file and no layer of that folder, and the write went
    into the home's file. Inside a git work tree it looked at every `.codex` folder from
    the folder it started in up to the tree's root; outside one, at that folder's own
    only, with a `.codex` three folders up left alone. In the profile folder, that
    `.codex` folder is the person's own Codex home by default, so RegisterAI starts this
    app-server in the scratch home, which holds none and lies in the temporary folder,
    outside a work tree as a rule.
- Measured 2026-12-21 at codex-cli 0.179.0-alpha.5.1, in scratch homes, for a rewrite of
  an entry in place:
  - A `config/batchWrite` that replaced `command`, `args` and `env` of an entry holding
    `enabled = false`, `disabled_tools`, `default_tools_approval_mode` and a table
    `[mcp_servers.demo.tools.send]` with `approval_mode = "prompt"`, under a comment, left
    each of them and the comment as they were. It replaced the whole `env` table, so a
    variable it did not name was gone, and a value of null removed the table. The
    conversation took 3.42 s at the executable's first start, and the next one 0.43 s.
  - `mcp remove` and `mcp add` of the same entry left a table holding only `command`,
    `args` and `env`.
  - A batch with one edit Codex refused, an `args` of `5`, was answered with -32600 and
    `configValidationError`, and the file kept none of the batch. The message repeated
    the value it refused.
  - `config/read` with `includeLayers` answered the merged configuration, with every key
    Codex knows, and beside it each layer: the session's flags, the home's `config.toml`
    as the file holds it, and the system's file.
  - Read in the app-server's protocol, not run: `config/read`, `config/value/write` and
    `config/batchWrite` are there at rust-v0.103.0, rust-v0.123.0, rust-v0.159.0 and
    rust-v0.179.0-alpha.5.1.
- Seen in the homes of 2026-12-15: a run leaves an empty `tmp\arg0-windows` folder where
  0.159 left `tmp\arg0`. RegisterAI removes both from a project, only while empty.
- Read in Codex's source, not run: the `plugins` feature is there, stable and on by
  default, at rust-v0.123.0, rust-v0.166.0-alpha.6 and rust-v0.178.0-alpha.5. At
  rust-v0.103.0 there is neither that feature nor `default_tools_approval_mode`, and the
  server table does not refuse a key it does not know. The fake client plays such a
  Codex, and one whose app-server is missing, lacks `config/value/write` or
  `config/batchWrite`, refuses a batch, answers one it did not write, never answers,
  crashes, crashes after it wrote a batch, or writes a line that is not JSON before its
  answers.

## Starting a client

Measured 2026-12-21 on Windows 11 x64, build 26300, with the fake client. These are held
by `ClientStartTests`, through the published executable where a row does not say the
test's own process:

| Fact | Test |
|---|---|
| Every client RegisterAI starts, for a read, a write and the conversation with `codex app-server`, is in a job from its first look, with exactly `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` and `JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK`; no other process shares its console; and of its handles only its standard input, output and error can be inherited, although RegisterAI held one more that could | `EveryClientStartsInAJobWithTwoLimitsAndHoldsOnlyItsThreeHandles` |
| RegisterAI ended from outside during a command that hangs, or during a conversation with an app-server that does not read its input, takes the client along, and a process the client started lives on | `AClientDiesWithRegisterAIAndWhatItStartedLivesOn` |
| After RegisterAI has run to its end, a process a client started lives on, and the run is the same as without it | `WhatAClientStartedLivesOnWhenRegisterAIIsDone` |
| A process a client left behind with the client's output in hand holds up neither the run nor the end of RegisterAI's own output | `AProcessThatHoldsAClientsOutputHoldsNothingUp` |
| 33 arguments with blanks of every kind, quotes, backslashes, percent signs, shell characters and non-ASCII letters arrive unchanged, and the client's command line is the one an ordinary start makes, to the character | `EveryArgumentReachesTheClientUnchanged` |
| A batch file named with `--client-exe`, `.cmd` or `.bat`, in capitals and with the dot after it that Windows drops, is a usage error with exit code 2 for `status` and for `register`, for either client, and nothing is started | `ABatchFileNamedWithClientExeIsAUsageErrorAndNothingIsStarted` |
| The client's environment is RegisterAI's own, with `CODEX_HOME` changed for a Codex project entry and nothing else | `TheClientGetsRegisterAIsEnvironmentWithOneVariableChanged` |
| An app execution alias starts and the program behind it answers, and a file this account may not run or read is not started a second time. Counted in the test's own process as asks of Windows: one with the job for a file denied execute, one denied read, a missing file and the fake client, and for the alias one with the job and one without | `AnAppExecutionAliasIsStartedAndTheProgramBehindItAnswers`, `OnlyAFileThisAccountMayRunIsTriedAgainWithoutTheJob` |
| A client started through an app execution alias is, from its own look, in a job with exactly the two limits, and it ends when that job closes. The client is PowerShell through its alias, started by `ClientProcess` in the test's own process, because the published executable gives a client only the arguments of a client command | `AClientStartedThroughAnAliasJoinsTheJobAndEndsWithIt` |
| Standard output that is not UTF-8 fails the command that printed it, where a failure of that command is reported: the entries' read, a write of each client, the settings' read and the conversation with `codex app-server`, which stops at that line. Output of 150 KB in Latin-1 is read to its end, with U+FFFD for each byte that is not UTF-8 | `OutputThatIsNotUtf8IsAFailureOfTheCommandThatPrintedIt` |
| A UTF-8 byte order mark at the very start of a client's standard output is skipped, and a mark for UTF-16, at the start or in a later read, fails the command as output that is not UTF-8. On standard error a mark at the start is skipped, any other byte that is not UTF-8 is U+FFFD in what the command said, and the command does not fail. Run in the test's own process | `AMarkMakesNoOutputAnotherEncodingAndStandardErrorDecidesNothing` |
| A conversation's output ends at its first line that is not UTF-8, also when that line came in the same read as the lines before it, and stays ended; a U+FFFD the client wrote is read as it is. Run in the test's own process | `AConversationEndsAtItsFirstLineThatIsNotUtf8AndNotBefore` |
| What a client writes to its standard error fails none of its commands and answers none of RegisterAI's questions: a list with a warning there, in UTF-8 or in Latin-1, reads as the list it printed, a get with a line there that looks like a setting is read from its standard output, and an app-server that warns there in Latin-1 and then says nothing did not answer in time | `WhatAClientWritesToItsStandardErrorFailsNothingAndAnswersNothing` |
| A start that fails says what `Process.Start` says, for a missing file, a file this account may not run or may not read, a file held open by another, a missing folder to run in and a command line longer than Windows takes | `AStartThatFailsSaysWhatAnOrdinaryStartSays` |
| A batch file and a file that is not a Windows program are refused before Windows is asked for them, for a command and for a conversation: npm's shell script as `claude.exe`, a text file, an empty file, a DOS header that points at a 16-bit header, one that points past the end, a batch file by its main stream's name and by a name that keeps its dot, and a batch file by name in three spellings. A program and an app execution alias get as far as the ask. Every ask is counted in the test's own process and not made | `AFileThatIsNotAWindowsProgramIsNeverHandedToWindows` |
| A job that cannot be made starts no client and says so with Windows' reason, access denied included, before the first start of a program and of an alias and before the second start of an alias. The refusal is planted in place of the job in the test's own process, where Windows refused no job | `AJobThatCannotBeMadeStartsNoClientAndSaysSo` |

These are not held by a test:

- **What Windows answers when a job comes with the start.** A probe started copies of
  `whoami.exe` in scratch, and the alias `pwsh.exe` with `-Version`, each with
  `PROC_THREAD_ATTRIBUTE_JOB_LIST` and without it, beside `Process.Start` of the same
  file. An app execution alias was refused with error 5 with the job and started without
  it, both the installed alias and a copy of its reparse data in scratch, and opening it
  for reading and running failed with 1920. The alias of a package that is not installed
  failed with 1920 either way. A file whose rules deny this account execute, or read
  data, failed with 5 either way, although the second could be opened for execute alone,
  which is why RegisterAI opens it for both. Every other file answered the same either
  way: a missing file 2, a folder 5, an empty file 193, a text file and an ARM64 program
  216, a PowerPC program 193, a file held without sharing 32. The probe was a .NET program
  started from a shell, and whether Windows put up a dialog for the text file or the empty
  one was not seen. RegisterAI no longer asks Windows for either: for a text file named
  with `.exe`, Windows' dialog for a 16-bit application was seen on 2026-12-21 waiting for
  a person for 4 minutes, owned by the process that asked. A client started through
  the alias without the job list was in a job already, from a starter in none, and could
  be put in a job afterwards, while it ran. Then it saw that job's two limits, in 1 of 1
  try from a starter in no job and in 3 of 3 from a starter in a job of its own. The job
  of the refused start refused that join with error 5 in 1 of 1 try, and the client then
  saw the limits of the job it was started in, `JOB_OBJECT_LIMIT_BREAKAWAY_OK` alone. A
  new job made after the refusal took it in 4 of 4 tries, one of them from a starter in a
  job.
- **A batch file.** RegisterAI refuses one; these are the measurements behind that.
  Started with its full path as the application name, a `.cmd` file lost the quotes
  around every argument that had them; started from the command line alone, as
  `Process.Start` starts one, each argument in quotes arrived as given. Then a rig
  started a `.cmd` file through `ClientProcess`, once per case. `%OS%` arrived as
  `Windows_NT` and `a^b` as `ab`; `100% sure` and `%` arrived as given. `^&|<>()!` kept the
  program behind the file from starting, and cmd.exe said `> was unexpected at this time.`
  `a"&echo injected>injected.txt&"b` gave the program `a"` and made cmd.exe write
  `injected.txt` in its working folder. The program the file started was in no job: the
  budget's stop ended cmd.exe and left the program running, and so did closing the job.
- **The application name.** A missing folder in a client's path gives error 3 with the
  name apart and 2 from the command line alone, and a full path without its extension,
  `%SystemRoot%\System32\whoami`, starts from the command line alone and gives 2 with the
  name apart. RegisterAI starts a file only after finding it as named.
- **The .NET runtime's own handle.** Seen from outside, a .NET program started with its
  three standard handles held those three and no other while suspended, and once its
  runtime ran it also held an unnamed event with the inherit flag, also with
  `DOTNET_EnableDiagnostics=0`. The fake client's look leaves out a handle that is no
  file and that no other process holds.
- **Ended inside its own start of a client.** A rig made a job with kill-on-close and a
  completion port, started the published executable into it for `status` with the fake
  client as Codex, and ended it by its own handle when the port reported the creation of
  the client, 0.15 to 0.39 ms after the report. With this start the client was gone in 25
  of 25 tries, 0.25 to 0.63 ms after RegisterAI was ended, with the exit code 0xC000004B
  and no CPU time used. With the start of the commit before this change, which is
  0.3.0's, ended 0.15 to 0.28 ms after the report, the client was still there in 25 of 25
  tries, its threads suspended and no CPU time used, until the rig ended it. A run of
  each to its end, with nothing ended, exited 0 and wrote its document.
- **Ended before an alias's client is in the job.** A rig started PowerShell 7.7.1
  through its alias, hidden and without the job list, from a starter that held the only
  handle to a job with the two limits, and the starter ended itself with
  `TerminateProcess` at one point of the join, 10 tries for each. The client was told to
  wait 1.5 s, write a file and exit 7. Started running and ended before the join, the
  client ran to its own end in 10 of 10, wrote its file and exited 7, 1.9 to 2.8 s after
  the starter in the 8 whose exit time was readable. Started running and joined, it ended
  with the starter in 10 of 10, 1.4 to 4.2 ms after it, with the exit code 0. Created
  suspended and ended before the join, it was still there 10 s later in 10 of 10, its
  only thread suspended and no CPU time used, until the rig ended it. Created suspended
  and joined, it ended with the starter in 10 of 10, before the resume and after it
  alike. So RegisterAI joins the running client: the gap after its start leaves a client
  that ends by itself, where the gap of a suspended one leaves a client that never ends.
  Ended inside the start itself, which has no job list for an alias, a client would be
  left suspended either way, as the 0.3.0 start left the fake client above; that was not
  measured for an alias.
- **A join Windows refuses.** RegisterAI does not report it, and the client then runs
  outside the job. The budget's stop still ends it, because that stop ends the client by
  its own handle. RegisterAI's own end does not, and neither does its letting go of the
  client after a failure, because both end a client through its job. Such a client runs
  to its own end, like the one in the rig above whose starter was ended before the join.
  Windows refused the join of a running client only with the job of the refused start, in
  1 of 1 try, as the first item says. A probe started PowerShell 7.7.1 through its alias
  without the job list, from a starter in no job, waited for the client's end and then
  joined it to a new job with the two limits: Windows refused that join with error 5 in 5
  of 5 tries, and a running client of the same alias, joined the same way, was taken in 1
  of 1. The stop by the client's handle is read in `ClientProcess.StopAsync`, and was not
  run for a client outside the job.
- **Not covered.** Creating a symbolic link needs a privilege this account does not
  hold, so a client reached through a link was not started. The published executable
  was not ended during its start of a client through an alias, only the rig's starter.
  No job was refused by Windows itself, only in place of the job in a test. No test
  plants a refused join, so RegisterAI's own path for one was not run.

To measure again: a program that makes a job with kill-on-close and a completion port,
starts the published `registerai status --client codex --client-exe codex=<fake>` into it
suspended, below normal and without a window, resumes it, and ends it by the handle its
start returned when the port reports the creation of the fake client, which it tells by
its image path. It then reads the client through the handle it opened at that report:
whether it has ended, its exit code, its CPU time and whether its threads are suspended.
TerminateJobObject on its own job ends whatever is left. The control is the executable
published from the commit before this change. For the alias: a starter that makes the job,
starts `%LOCALAPPDATA%\Microsoft\WindowsApps\pwsh.exe -NoProfile -NonInteractive -Command
<script>` with the handle list and without the job list, suspended or not, joins and
resumes it as far as the case goes, hands the observer a handle to the client and ends
itself with `TerminateProcess`. The observer waits up to 10 s for the client's end, then
reads its threads and ends it by that handle. For the job of a refused start: a starter
that starts the alias with the job list, which is refused, then without it, and joins
it to that job or to a new one, with the client writing down its own immediate job's
limits from `QueryInformationJobObject`. For a client that has ended: a starter that
starts the alias without the job list, with `-Command "exit 3"`, waits on its handle for
its end, joins it to a new job with the two limits and reads what the join returns, and
joins a running client of the same alias the same way as the control. For a batch file,
which RegisterAI no longer starts: a starter that makes the job, starts a `.cmd` file
that runs a program writing down its arguments, from the command line alone with the
handle list and the job list, and reads what the program received, whether it is in a
job, and whether it is still there after the starter has ended cmd.exe and after it has
closed the job.

## What a write ended in the middle leaves

A client still running when the budget is spent, or when RegisterAI is ended, is ended
with its job, also in the middle of a write.

- **Claude Code**, measured 2026-12-15: an `mcp add` ended in the middle left
  `.claude.json.lock` in 3 of 13 tries, and the next add took 10 to 13 s.
- **Codex**, read in its source on 2026-12-21 at rust-v0.178.0-alpha.5 and
  rust-v0.179.0-alpha.5.1, and not run. `codex mcp add` and `codex mcp remove` write
  through `ConfigEditsBuilder` (`codex-rs/cli/src/mcp_cmd.rs`, lines 457 to 459 and 519 to
  521 at the second tag, one line earlier at the first), which ends in `write_atomically`
  (`codex-rs/core/src/config/edit.rs:853` at both). That writes the new text into a
  `NamedTempFile` in the folder of `config.toml` and puts it in place with
  `std::fs::rename` (`codex-rs/utils/path-utils/src/lib.rs`, lines 165 to 183, and 161 to
  179 at the first tag). So Codex ended in the middle of a write can leave that temporary
  file in `CODEX_HOME`, beside a `config.toml` that is the old one or the new one, and
  never one cut off.

## How long a client command takes

Measured 2026-12-21 with Claude Code 2.1.353 and codex-cli 0.179.0-alpha.5.1, each in
scratch homes, through RegisterAI's own runner and converser built from the commit before
this change, below normal priority, on the machine as it was in use. Times in seconds.

| Command | Tries | Fastest | Median | 9 in 10 within | Slowest |
|---|---|---|---|---|---|
| `claude mcp add`, the first in a home | 15 | 0.64 | 0.70 | 1.05 | 1.16 |
| `claude mcp add`, another name | 15 | 0.47 | 0.61 | 0.91 | 1.19 |
| `claude mcp remove` | 15 | 0.49 | 0.61 | 1.69 | 1.75 |
| `claude mcp add` after a remove | 15 | 0.48 | 0.59 | 1.03 | 1.25 |
| `claude mcp add --scope project` | 15 | 0.47 | 0.55 | 0.91 | 1.50 |
| `claude mcp remove --scope project` | 15 | 0.49 | 0.55 | 0.73 | 1.07 |
| `codex mcp add` | 15 | 0.10 | 0.11 | 0.22 | 0.34 |
| `codex mcp remove` | 15 | 0.08 | 0.09 | 0.16 | 0.22 |
| `codex mcp add` after a remove | 15 | 0.10 | 0.12 | 0.18 | 0.25 |
| `codex mcp list --json` | 30 | 0.09 | 0.11 | 0.15 | 0.29 |
| `codex mcp get` | 15 | 0.10 | 0.11 | 0.14 | 0.15 |
| `codex app-server`, writing all three settings | 51 | 0.18 | 0.51 | 1.35 | 10.36 |

The conversations took less than 3 s in 49 of 51, and 3.75 s and 10.36 s in the other
two. With two busy threads for each processor at the same priority, in three rounds and
part of a fourth, a Claude Code write took 2.5 to 16.7 s, a Codex command 1.1 to 10.8 s
and a conversation 3.2 to 14.6 s. Nothing failed. Through the new start, 15 rounds the
same day, a Claude Code write took 0.48 to 1.98 s, a Codex write 0.09 to 0.36 s and a
conversation 0.48 to 2.51 s, and each median differed from the one above by less than
0.1 s, up or down.

To measure again: a program that calls `ProcessRunner` and `ProcessConverser` of a build
of RegisterAI for each command in turn, against copies of the clients with
`CLAUDE_CONFIG_DIR`, `CODEX_HOME`, `HOME` and `USERPROFILE` in scratch, and times each
call with a stopwatch.

## Claude Code's approval

Measured 2026-12-21 at Claude Code 2.1.353, on Windows 11 x64, in scratch configuration
folders. These are not held by a test:

- With `claude -p` against a stand-in for the API on 127.0.0.1, which answered every turn
  with one call of a scratch server's tool, the call was refused for want of permission
  without a rule, and ran with `mcp__demo__*` in `permissions.allow` of `settings.json`.
  The same held for a server at project scope in `.mcp.json`, and for servers named
  `demo__x`, `demo_` and `Demo-X`, each with its own rule. `mcp__demo` approved `demo`
  too. Neither `mcp__demo__*` nor `mcp__demo` approved `demo__x`, and `mcp__demo-x__*`
  did not approve `Demo-X`. A server named `demo.dot` was approved by `mcp__demo_dot__*`
  and not by `mcp__demo.dot__*`; RegisterAI takes no name with a dot.
- An `ask` rule for the tool or for the server, in `settings.json` or in a project's
  `settings.local.json`, refused the call beside the allow rule, and a `deny` rule kept the
  tool from the model. A tool its server marked `anthropic/requiresUserInteraction` was
  refused with the rule.
- A session started with `--input-format stream-json` picked up the rule on its next turn,
  added in place, renamed over the file or in a `settings.json` made after the session
  started, and its removal the same way, within a second of the change.
- Claude Code's own write of `settings.json`, made by `claude plugin install` and
  `claude plugin disable`, made a folder `settings.json.lock`, wrote
  `settings.json.tmp.<pid>.<12 hex>`, renamed it over the file and removed the folder. It
  rewrote the whole file with two spaces, line feeds and no byte order mark, known keys
  first and the rest after, and kept every key it did not know. It refused a file with a
  comment or a trailing comma, with `Invalid JSON syntax in settings file`, and left it
  byte for byte. With the lock folder held and its time kept fresh, its temporary file
  came 0.93 to 1.18 s after its start, against 0.41 to 0.47 s without the folder, and it
  wrote without the lock; a folder 3 or 8 s old was left in place and written past, and
  one 12, 20 or 40 s old was removed and taken over. A file named `settings.json.lock` was
  written past and left. The rename broke a hard link to the file.
- Read in the program text of 2.1.289, which still carries readable source, and not run:
  the settings writer merges its cached settings with the change, writes them with two
  spaces, renames a temporary file beside the file, and writes through a link to its
  target for the user's settings. The program text of 2.1.347 and 2.1.353 is compiled,
  and only its messages can be read; they include the same ones.
- A server of a project's `.mcp.json` read as `Pending approval` in `claude mcp get`
  until its name stood in `enabledMcpjsonServers` of the project's
  `.claude\settings.local.json` and the folder was trusted, with `hasTrustDialogAccepted`
  set for it in `.claude.json`; then it read `Connected`. In a folder not trusted, the
  name in that list left it pending. `disabledMcpjsonServers` beside
  `enabledMcpjsonServers` kept the server from starting, and a `settings.local.json`
  committed to the repository still approved the server in a trusted folder.
- A session started in a folder below the project folder found the project's `.mcp.json`
  and read the answer from its own folder's `.claude\settings.local.json`: the server
  stayed pending with the name only in the project folder's file, also with the folder
  below trusted, and read `Connected` once that folder's own file held the name.
- Claude Code's own writes of `settings.local.json`, made by `claude plugin install` and
  `claude plugin disable` at local scope, renamed `settings.local.json.tmp.<pid>.<12 hex>`
  over the file with no lock folder, and kept the `enabledMcpjsonServers` the file held.
  Its first write of the file in a git work tree that did not ignore it added
  `**/.claude/settings.local.json` to `$XDG_CONFIG_HOME\git\ignore`, or to the file
  `core.excludesFile` names when that is set, and added nothing where the repository's
  `.gitignore` named the file. A file made by hand showed in `git status` as untracked
  until Claude Code's next write of it added the exclude.
- Read in the program text of 2.1.289, and not run: the dialog's answer yes appends the
  name to `enabledMcpjsonServers` in the local settings where it is not there, the
  answer that approves all of the project's servers also sets
  `enableAllProjectMcpServers`, and the answer no appends the name to
  `disabledMcpjsonServers`. The answer is also kept in the session's memory, and in no
  other file. A name in those lists is compared with the server's after every character
  but an ASCII letter, a digit, `_` and `-` is turned into `_`, and the server's command
  is not part of the answer.
- Claude Code's documentation, read on 2026-12-21, says the same of the trust and of the
  folder: it applies the approvals of an untracked `settings.local.json` only once the
  folder is trusted, and on Windows it keeps that file in the folder a session starts in.
  It also says that a `claude -p` run loads a project's servers without asking.
- With `settings.json` a symbolic link to a file in another folder, made from an elevated
  start because the account the measurement ran under may not make one, Claude Code's
  writes by `claude plugin marketplace add`, `claude plugin install` and
  `claude plugin disable` each left the link a link and put the new text in its target.
  The first two, which a watch of the folder covered, took `settings.json.lock` beside
  the link, and no temporary file of `settings.json` showed beside it.
  RegisterAI's register and unregister of the published executable, against the fake
  client in the same layout, wrote the rule into the target and took it out again, which
  left the target as it was byte for byte, the link a link and no temporary file behind.
  RegisterAI takes its lock by the same name beside the link; that run did not watch for
  it. With RegisterAI's write changed to replace the link's own path, the same run left a
  plain file where the link was and the target as it had been, so it tells the two apart.
- Not measured: what the dialog itself writes, because it needs an interactive session;
  the program text above is what RegisterAI writes by.

## Where Claude Code is found

Measured 2026-12-15 at Claude Code 2.1.347, npm 11.20.0, Node.js 26.12.1 and VS Code
1.150.0, on Windows 11 x64. No test reads a real install for these facts:
`ClaudeCodeSearchTests` holds the search against the same layouts built in scratch, with
copies of the fake client that carry a version resource. To check one again, run a client
only with `CLAUDE_CONFIG_DIR` and `CODEX_HOME` pointed into scratch, and never run the
Claude desktop app's `claude.exe`, which opens a window.

- **The version resources.** Read with `(Get-Item <file>).VersionInfo`, which runs
  nothing. The `claude.exe` in `%USERPROFILE%\.local\bin`, the VS Code extension's and the
  one npm installs each name the product `Claude Code`, the company `Anthropic PBC` and the
  file version `2.1.347.0`, and the three are the same 315,126,432 bytes. The Claude
  desktop app's `claude.exe`, in its package folder under `%ProgramFiles%\WindowsApps`,
  names the product `Claude`, the company `Anthropic` and the file version `19.9903.1`.
  The shell script npm leaves in the package, below, has no version resource.
- **The desktop app puts no `claude.exe` on PATH.** Its App Execution Aliases in
  `%LOCALAPPDATA%\Microsoft\WindowsApps` are `claude-desktop.exe`,
  `claude-make-data-folder.exe`, `claude-ssh-askpass.exe` and `claude-ssh-proxy.exe`.
  Listed with `Get-ChildItem`.
- **A NativeAOT build reads the resource.** A probe built with the native settings of
  `src/RegisterAI/RegisterAI.csproj` and `Directory.Build.props` around RegisterAI's
  `VersionResource.cs` read `Claude Code` from the three files above and from both npm
  files below, `Claude` from the desktop app's file, and no product name from npm's shell
  script or from a file that does not exist. The published `RegisterAI.exe` imports
  `GetFileVersionInfoExW`, `GetFileVersionInfoSizeExW` and `VerQueryValueW` from
  `VERSION.dll`, read with `dumpbin -imports`. The published RegisterAI itself could not
  be pointed at the new places on this machine: it takes the profile folder from the
  account, not from `USERPROFILE`, and finds `%USERPROFILE%\.local\bin\claude.exe` first.
  To check it there, run `registerai status --client claude-code` on a machine with no
  `claude.exe` on PATH or in `%USERPROFILE%\.local\bin`; `clientPath` names the file
  found.
- **An npm global install.** Installed with
  `npm i -g --prefix <scratch folder> @anthropic-ai/claude-code@2.1.347`, once as is and
  once with `--ignore-scripts`, and listed. npm puts the shims `claude`, `claude.cmd` and
  `claude.ps1` in the prefix folder, each running
  `node_modules\@anthropic-ai\claude-code\bin\claude.exe`, and the platform package
  inside the package:
  `node_modules\@anthropic-ai\claude-code\node_modules\@anthropic-ai\claude-code-win32-x64\claude.exe`.
  As published, the package's `bin\claude.exe` is a 1,078-byte shell script that says the
  binary is not installed and exits 126. The package's install script, `install.cjs`,
  links the platform package's `claude.exe` over it, or copies it where a link fails. npm
  11.20.0 ran the install script by default and warned that it is not covered by
  `allowScripts`; with `--ignore-scripts` the shell script stayed. npm's documentation,
  `docs\content\commands\npm-approve-scripts.md` in its install folder, says a future
  release will block install scripts not reviewed, and the shell script says npm 12 and
  later skip them by default.
- **Where the install script looks for the platform package.** `resolvePlatformPackageDir`
  in `install.cjs` reads two places, beside the package in the enclosing `node_modules`
  and then in the package's own `node_modules`. It takes a copy only when its
  `package.json` names the platform package at the package's own version, refuses to
  choose when both places hold one, and with neither asks Node's module resolution. It
  picks the platform from the architecture Node reports. RegisterAI looks in the same two
  places in the same order, x64 before Arm, reads no `package.json`, and takes the first
  `claude.exe` whose product name is Claude Code. Read in the 2.1.347 package, not run.
- **npm's default prefix is `%APPDATA%\npm`.** npm's built-in `npmrc`, in
  `%ProgramFiles%\nodejs\node_modules\npm`, holds `prefix=${APPDATA}\npm`.
- **The VS Code extension.** VS Code installs it in
  `%USERPROFILE%\.vscode\extensions\anthropic.claude-code-<version>-win32-x64`, and the
  folder's `resources\native-binary\claude.exe` is Claude Code. `extensions.json` in the
  extensions folder is an array with an entry per extension; Claude Code's has the
  `identifier.id` `anthropic.claude-code`, the `version` `2.1.347` and the
  `relativeLocation` `anthropic.claude-code-2.1.347-win32-x64`. A replaced version's folder
  stays until VS Code deletes it, and `.obsolete` is an object that names each such folder
  with the value `true`. Here it named seven Claude Code folders, 2.1.81 and 2.1.346 among
  them, and the 2.1.346 folder was still there with its `claude.exe`; in string order
  2.1.81 would rank above 2.1.346. Read from the two files.
- **The extension's `claude.exe` speaks `claude mcp`.** With `CLAUDE_CONFIG_DIR`,
  `CODEX_HOME`, `USERPROFILE`, `HOME`, `APPDATA` and `LOCALAPPDATA` in scratch and
  `DISABLE_AUTOUPDATER=1`, it printed `2.1.347 (Claude Code)` for `--version`, and
  `mcp add --scope user demo -- C:\Apps\Demo\demo.exe`, `mcp get demo` and
  `mcp remove --scope user demo` each exited 0 and changed only the scratch
  `.claude.json`. `mcp get` starts the server to see whether it connects, and wrote its
  log under the scratch `LOCALAPPDATA`; RegisterAI does not run it. RegisterAI's
  `register`, `status` and `unregister`, given that `claude.exe` with `--client-exe`,
  added the entry, read it back as `ours` and removed it. Over the run, the names, sizes
  and times of the real `%USERPROFILE%\.claude.json`, `%USERPROFILE%\.local\bin\claude.exe`,
  `%USERPROFILE%\.local\share\claude` and the extension folder did not change, and in
  `%USERPROFILE%\.claude` only the files of the sessions running on the machine did, as
  they did over a control pair of readings with nothing run.
- **VS Code's extensions folder.** VS Code 1.150.0 takes the folder from its
  `--extensions-dir` option, else from `VSCODE_EXTENSIONS`, else the `extensions` folder
  in `VSCODE_PORTABLE`, else `%USERPROFILE%\.vscode\extensions`, `.vscode` being the
  `dataFolderName` in its `product.json`. Read in its `resources\app\out\mainImpl.js`.

Not covered: RegisterAI looks for the extension only in `%USERPROFILE%\.vscode\extensions`
and reads neither `VSCODE_EXTENSIONS` nor `VSCODE_PORTABLE`. No other editor or VS Code
build was there to measure: no `extensions` folder was in `.vscode-insiders`, `.cursor`,
`.windsurf`, `.vscode-oss` or `.vscodium` under the profile, and `VSCODE_EXTENSIONS` was
not set. A global install through pnpm, Yarn, Bun or Volta was not measured, none of them
being on PATH, and neither was an npm install with `--omit=optional`, which the shell
script names among the cases it points to a fix for. Where the platform package is
missing, RegisterAI finds only the shell script and names it as passed over. No Windows on
Arm machine was measured; RegisterAI takes `claude-code-win32-arm64` where no
`claude-code-win32-x64` is found.
