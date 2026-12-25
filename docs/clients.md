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
| `mcp add <name> --scope user --env K=V -- <command> <args>` exits 0 and stores the command, the arguments and the variable exactly as given | `TheRealClientsRegisterReadBackAndRemove` |
| A duplicate add exits 1 with `already exists in user config` | `TheRealClientsSpeakTheDialectTheFakeModels` |
| Removing nothing exits 1 with `No MCP server named "<name>" in user scope` | `TheRealClientsSpeakTheDialectTheFakeModels` |
| `${LOCALAPPDATA}` in a command is stored as written | `AVariableIsStoredVerbatim` |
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
| `${LOCALAPPDATA}` in a command is stored as written | `AVariableIsStoredVerbatim` |

`mcp list --json` prints environment values. RegisterAI keeps only the names.

That Codex does not expand a variable when it starts a server is not held by a test
here. It was measured on 2026-09-24 at codex-cli 0.155.0-alpha.9.2: a command written
with `${LOCALAPPDATA}`, `$LOCALAPPDATA`, `%LOCALAPPDATA%` or `~` started nothing in 48
attempts. RegisterAI's ownership rule follows it: Codex commands are compared as
written.

### Where the Codex desktop app keeps it

Measured 2026-12-25 with the app at 26.1218.6710.0, on Windows 11 x64. The app comes from the
Microsoft Store as the package `OpenAI.Codex_2p2nqsd0c76g0`, and is named ChatGPT.

- **In its package.** `app\resources\codex.exe` in the package's install folder is the
  command-line tool the app runs, codex-cli 0.180.0-alpha.5.1. The folder is
  `%ProgramFiles%\WindowsApps\OpenAI.Codex_26.1218.6710.0_x64__2p2nqsd0c76g0`, so it moves
  with every update. RegisterAI ran it from there through every step of a register, a rewrite
  and an unregister, and each came out as with the same steps on codex-cli 0.179.0-alpha.5.1.
- **In its list.** `%LOCALAPPDATA%\OpenAI\Codex\chrome-native-hosts-v2.json` named three
  files: a copy in the profile that is codex-cli 0.166.0-alpha.6, and the `codex.exe` of two
  package versions that were no longer there. The list is therefore looked at after the
  package.

`EngineTests` holds the order against folders built in scratch, and asks Windows itself for a
package every Windows 11 has.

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
| The published executable sets, changes, keeps across a rewrite and clears the settings, and starts no app-server when they read as asked | `ThePublishedRegisterSetsTheCodexSettingsOnTheRealCodex` |
| Since 2026-12-21 at codex-cli 0.179.0-alpha.5.1, the published executable writes the caller's own entry again in place: a person's comment, `enabled = false`, `disabled_tools` and a rule for one tool stay in the file, the arguments and the variables are as asked, and a variable of the old entry is gone | `ThePublishedRegisterRewritesTheRealCodexEntryInPlace` |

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
- Measured 2026-12-25 at codex-cli 0.179.0-alpha.5.1 and 0.180.0-alpha.5.1 in scratch
  homes, with a `config.toml` damaged in 11 ways: `mcp list --json` and `mcp get` exit 1
  and say why on standard error. A file that is not TOML is reported with the line it
  stopped at, `4 | TOKEN = "..."`, and a value of a wrong kind is named in the sentence,
  as in ``invalid type: integer `4`, expected a string``, so either shows what a variable
  holds. RegisterAI takes both out of what it repeats. A word that is not one of a
  setting's own is named as well, as in ``unknown variant `x` ``, and stays. The app-server
  starts all the same, with a warning and its defaults, and never quotes the line.
  `CodexOutputTests` holds what RegisterAI repeats of each shape.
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
- Measured 2026-12-21 at codex-cli 0.179.0-alpha.5.1, in scratch homes, for the
  app-server's writes:
  - In a fresh home the app-server left 73 or 74 files, about 1 MB, in a tree four
    folders deep: the `goals_1`, `logs_2`, `memories_1`, `queue_1` and `state_5`
    databases with their `-shm` and `-wal` files, `installation_id`, a log under
    `.sandbox` and the system skills under `skills\.system`. A conversation in a fresh home
    took 0.69, 0.41, 0.40, 0.44 and 0.38 s with the executable warm, and 9.74 s at the
    executable's first start.
  - With two servers and a `notify` program in the home, each a `cmd.exe` line that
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
    only, with a `.codex` three folders up left alone. In the profile folder, where
    RegisterAI starts every client, that `.codex` folder is the person's own Codex home by
    default.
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
| Every client RegisterAI starts, for a read, a write and the conversation with `codex app-server`, is in RegisterAI's job from its first look, with exactly `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` and `JOB_OBJECT_LIMIT_BREAKAWAY_OK`, and no other process shares its console | `EveryClientStartsInTheJobAndWithoutAWindow` |
| RegisterAI ended from outside during a command that hangs, or during a conversation with an app-server that does not read its input, takes along the client and a process the client started | `AClientAndWhatItStartedEndWithARegisterAIThatIsEnded` |
| After RegisterAI has run to its end, a process a client started lives on, and the run is the same as without it | `WhatAClientStartedLivesOnWhenRegisterAIIsDone` |
| A process a client left behind with the client's output in hand holds up neither the run nor the end of RegisterAI's own output | `AProcessThatHoldsAClientsOutputHoldsNothingUp` |
| 33 arguments with blanks of every kind, quotes, backslashes, percent signs, shell characters and non-ASCII letters arrive unchanged | `EveryArgumentReachesTheClientUnchanged` |
| A batch file named with `--client-exe`, `.cmd` or `.bat`, in capitals and with the dot after it that Windows drops, is a usage error with exit code 2 for `status` and for `register`, for either client, and nothing is started | `ABatchFileNamedWithClientExeIsAUsageErrorAndNothingIsStarted` |
| The client's environment is RegisterAI's own, with nothing changed, and every client, the app-server included, runs in the profile folder | `TheClientGetsRegisterAIsEnvironmentUnchanged` |
| Standard output that is not UTF-8 fails the command that printed it, where a failure of that command is reported. Output of 150 KB in Latin-1 is read to its end, with U+FFFD for each byte that is not UTF-8 | `OutputThatIsNotUtf8IsAFailureOfTheCommandThatPrintedIt` |
| A UTF-8 byte order mark at the very start of a client's standard output is skipped, and a mark for UTF-16 fails the command. Standard error fails nothing | `AMarkMakesNoOutputAnotherEncodingAndStandardErrorDecidesNothing` |
| A conversation's output ends at its first line that is not UTF-8, also when that line came in the same read as the lines before it, and stays ended | `AConversationEndsAtItsFirstLineThatIsNotUtf8AndNotBefore` |
| What a client writes to its standard error fails none of its commands and answers none of RegisterAI's questions | `WhatAClientWritesToItsStandardErrorFailsNothingAndAnswersNothing` |
| A start that fails gives Windows' own reason, for a missing file, a file this account may not run or may not read, a file held open by another, a missing folder to run in and a command line longer than Windows takes | `AStartThatFailsSaysWhy` |
| A batch file and a file that is not a Windows program are refused before Windows is asked for them | `AFileThatIsNotAWindowsProgramIsRefused` |

Measured by hand:

- **Ended inside its own start of a client**, 2026-12-25. A rig ended the published
  executable when Windows reported the creation of its client, 0.13 to 0.33 ms after the
  report. The client was gone in 25 of 25 tries, 1.3 to 2.0 ms later. The start of 0.3.0,
  measured the same way on 2026-12-21, left it suspended for good in 25 of 25.
- **Inside a caller's job**, 2026-12-25. RegisterAI made its own job and ran as usual in a
  job with kill-on-close, and in one that also had every restriction on the user interface.
- **A batch file**, 2026-12-21, which is why RegisterAI refuses one. Started through a
  `.cmd` file, `%OS%` arrived as `Windows_NT` and `a^b` as `ab`, `^&|<>()!` kept the
  program from starting, and `a"&echo injected>injected.txt&"b` made cmd.exe write a file.

## What a write ended in the middle leaves

A client still running when the budget is spent, or when RegisterAI is ended, is ended,
also in the middle of a write.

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

Measured 2026-12-25 at Claude Code 2.1.358, on Windows 11 x64, the same way. These are not
held by a test:

- **A project's files.** An ask or deny rule in `.claude\settings.json` or
  `.claude\settings.local.json` of the folder a session started in won over the allow rule in
  the user's file, also in a folder nobody had trusted. The files of a parent folder, of a
  subfolder and of the main checkout of a `git worktree` did not count. A file with a trailing
  comma, a value of a wrong kind elsewhere, or a `deny` that is a string had no effect at all.
- **`projects` in the user file.** Its keys use forward slashes and keep the drive letter and
  the case as they were typed, so one folder can have several. Inside a repository the key
  is the root of the main checkout, also for a subfolder and a worktree; outside one it is the
  start folder. `claude -p` alone writes no key.
- **What a rule matches.** `*`, `*demo*`, `mcp__de*` and `mcp__demo*` hit every tool of `demo`;
  `mcp__*__ping` and `mcp__demo__p*` its tool `ping`; `mcp__demo(*)`, `mcp__demo__*(*)`,
  `mcp__d?mo__*`, `MCP__demo__*`, `mcp__demo__` and `mcp__dem` none.
- **Read, not measured: an organisation's settings.** Their places and order are in
  `https://code.claude.com/docs/en/managed-settings`, and agree with the program text of
  2.1.281. They could not be measured on a PC that has managed settings of its own, because
  Claude Code then ignores those given for a test.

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
