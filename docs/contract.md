# The contract

`registerai help` and `registerai describe` are the contract; both are rendered from
the tables in `src/RegisterAI/CommandLine.cs` and `src/RegisterAI/Vocabulary.cs`, and
`ContractTests.HelpAndDescribeAgree` holds them against each other. This page says why
the rules are what they are.

## Ownership

An entry is the caller's own when it names the caller's command, or when its command
resolves to a file under an `--owned-root`. Claude Code's commands are expanded the way
Claude Code expands them; Codex's are not expanded. With neither a command nor an owned
root, every entry is foreign.

An entry names the caller's command when the two are the same text, case aside, or the
same full path spelled another way: separators, case, doubled separators, `.` and `..`,
and 8.3 short names are set aside. A needless rewrite is not harmless: where Codex's
app-server does not take the caller's own entry in place, `codex mcp add` writes a fresh
table and drops every setting a person added to the old one. A link or a junction that reaches the same file today is not the same path: it can
be pointed elsewhere tomorrow, and an install that moves a link to a new version folder
would leave an entry on the old one.

An own entry is `ours` when the file it names exists and, if a command was given, it
names that command. Otherwise it is `ours-stale`. Arguments and environment variables do
not enter the state: `register` leaves an own matching entry as it is, with any
arguments a person added, and `--replace` is the explicit way to rewrite it.

## The state-by-verb table

| State | register | register `--replace` | register `--take-over` | unregister | Exit |
|---|---|---|---|---|---|
| absent | added | added | added | none | 0 |
| ours | none | replaced | none | removed | 0 |
| ours-stale, names the command | none | replaced | none | removed | 0 |
| ours-stale, names something else | replaced | replaced | replaced | removed | 0 |
| foreign | refused-foreign | refused-foreign | replaced | refused-foreign | 3 |
| unreadable | refused-unreadable | refused-unreadable | refused-unreadable | refused-unreadable | 4 |
| unknown | client-not-found | client-not-found | client-not-found | client-not-found | 5 |

A write that needs a client which was not found becomes `client-not-found`. A dry run
decides the same way and runs no write. `DecisionTableTests.TheStateByVerbTable` holds
this table. For Codex, a register whose entry is kept becomes `updated` when one of its
settings was written and reads back; see [Codex settings](#codex-settings).

## Finding a client

RegisterAI runs the client's own executable and finds it in this order: the file
`--client-exe` names; `claude.exe` or `codex.exe` in each PATH folder, then in
`%USERPROFILE%\.local\bin`; then, for Codex, where the Codex desktop app records its
command-line tool and in a global npm install, and for Claude Code, in a global npm
install and in the VS Code extension. `describe` lists every place. When a client is not
found, the error names every place looked and, for Claude Code, each file passed over
with its product name.

- **A machine that found Claude Code before finds the same file.** `--client-exe`, PATH
  and `%USERPROFILE%\.local\bin` take a `claude.exe` by its name, as they always did, and
  the new places come after them.
- **A file in the new places has to say it is Claude Code.** Its version resource must
  name the product `Claude Code`, compared exactly, or the file is passed over and the
  search goes on. Not every `claude.exe` is the client: the Claude desktop app ships one
  whose product is `Claude` and which opens a window, and npm leaves a shell script as the
  package's `bin\claude.exe` until the package's install script replaces it. The resource
  is read out of the file, so the check starts no process.
- **Never `claude.cmd`.** npm's shim for the command is a batch file. Running it would
  make the process cmd.exe and not the client, and cmd.exe reads the arguments a second
  time, expanding `%NAME%` even inside double quotes, so an argument would not always
  reach Claude Code as written. RegisterAI takes a `claude.cmd` on PATH only as the sign
  of an npm prefix, and runs the `claude.exe` the shim would run, or the platform
  package's while the package's own is still npm's shell script.
- **The extension folder VS Code uses.** VS Code keeps the folder of a replaced version
  until it deletes it, and lists such folders in `.obsolete`. RegisterAI takes the folder
  `extensions.json` names for `anthropic.claude-code`, which is the version VS Code has
  installed, and only when that folder lies inside the extensions folder. When
  `extensions.json` is missing or cannot be read, names no such folder, or names one whose
  `claude.exe` is missing or not Claude Code, it takes the highest version that
  `.obsolete` does not list, comparing versions as numbers, so 2.1.346 is above 2.1.81.
  The order in which a folder listing comes back never decides.

What each place holds, measured, is in [the client notes](clients.md#where-claude-code-is-found).

## Starting a client

A client is started in one place, `ClientProcess`, directly and never through a shell.
`ClientStartTests` holds each rule here, through the published executable against the
fake client, which writes down what it was given before it does anything else. The
alias's job, a job that cannot be made, the starts Windows is asked for, byte order
marks and where a conversation's output ends are held in the test's own process.

- **No window, and the arguments as given.** The client is started with
  `CREATE_NO_WINDOW`. Each argument is quoted by the rules `ProcessStartInfo.ArgumentList`
  follows, so the command line Windows holds for the client is the one an ordinary start
  makes, to the character.
- **No batch file.** `--client-exe` naming a `.cmd` or `.bat` file, in capitals or not,
  is a usage error with exit code 2, and nothing runs. cmd.exe would read the arguments a
  second time. Measured once per case, it expanded `%OS%`, dropped the `^` of `a^b`, did
  not start the program for `^&|<>()!`, and for `a"&echo injected>injected.txt&"b` ran a
  command of its own that wrote a file, so a server path such as
  `C:\Apps\R&D\demo.exe` would not arrive as asked. And the program the file starts is
  not the client: it leaves the client's job, so RegisterAI's end does not end it. The
  error names the file and asks for the program it runs. The search passes over a batch
  file, also one the Codex desktop app's manifest names, and names it when it finds no
  client. The start refuses one from any source, so no path reaches cmd.exe.
- **A Windows program and nothing else.** Before Windows is asked for a client, RegisterAI
  reads the file's first bytes: `MZ`, and `PE\0\0` where the four bytes at 0x3C point. A
  file that is not a Windows program is not started, and the error says so. For such a
  file Windows may put up its dialog for a 16-bit application and wait for a person to
  close it, which was seen on 2026-12-21 for a text file named with `.exe`. npm keeps a
  shell script where Claude Code's program goes until the package's install script has
  run, so `--client-exe` or a broken install can name one. A file that cannot be opened to
  be read is left to Windows: an app execution alias opens for nobody and is started by
  its own path, and a file that is not there, a folder, one this account may not read and
  one held by another get an error of Windows' own.
- **RegisterAI's own environment**, with `CODEX_HOME` moved for a Codex project entry and
  nothing else.
- **Its input ends at once**, or after the last request to the app-server. Its output
  and error are read at the same time, as UTF-8, to their end. A process the client left
  behind with them in hand gets 5 s after the client has gone, and what it still holds is
  not read.
- **Standard output that is not UTF-8 fails the command that printed it**, whatever its
  exit code, because what it printed cannot be read as it was meant. Only standard output
  decides, because only standard output is read for an answer: what a client writes to
  its standard error fails nothing and is said as it is. Both are read to their end, with
  U+FFFD for each byte that is not UTF-8, so a client never waits on a full pipe, and
  that text is what `said` holds. A byte order mark turns neither to another encoding: a
  UTF-8 mark at the very start is skipped, and a mark for UTF-16 is two bytes that are
  not UTF-8. The failure is reported where a failure of that command is: a
  `codex mcp list` that fails leaves the entries `unreadable` and the run is refused with
  exit code 4; an `mcp add` or `mcp remove` that fails is `failed` with exit code 1; a
  `codex mcp get` that fails leaves the settings not known; and the talk with
  `codex app-server` stops at the first line of output that is not UTF-8, so a setting it
  did not answer gets `codex-settings-not-set`. Each message names the client and says
  that its output was not UTF-8. The lines before that line are read as they came, also
  those that came in the same read, but a U+FFFD the client wrote itself counts as a
  byte that is not UTF-8 when one follows in the same read. A setting the app-server
  took before that line and that reads back counts, because only what reads back counts.
- **Three handles and no other.** The client gets its standard input, output and error
  through `PROC_THREAD_ATTRIBUTE_HANDLE_LIST`, and none of the other handles RegisterAI
  could pass on. A client given RegisterAI's own output would hand it on to whatever it
  starts, and a process left running would hold that output open after RegisterAI
  exits, for whoever reads it to its end.
- **A job of its own, which ends it with RegisterAI.** For each client RegisterAI makes a
  job with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` and holds the only handle to it. Windows
  ends what is in a job when its last handle closes, however the holder ended, and
  RegisterAI closes it only after the client has gone. The creation itself puts the
  client in the job, through `PROC_THREAD_ATTRIBUTE_JOB_LIST`: a client created suspended
  and assigned afterwards stays suspended for good when RegisterAI is ended between the
  two. When the budget is spent, RegisterAI ends the client itself, as before.
- **The job holds the client alone.** With `JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK`, what
  the client starts is not in the job, so it lives on when RegisterAI is ended, and after
  a normal end nothing is ended at all, because the client has gone before the job
  closes. A client may start a process that is meant to outlive it, and ending that is
  not RegisterAI's to decide. `ProcessStartInfo.KillOnParentExit` of .NET 11 sets
  `JOB_OBJECT_LIMIT_BREAKAWAY_OK` in its place, under which everything the client starts
  stays in the job and dies with it, after a normal end as well.
- **An app execution alias joins a job right after its start.** Windows refuses to
  start an alias, one of the zero-byte files in `%LOCALAPPDATA%\Microsoft\WindowsApps`,
  when a job comes with the start, and answers access denied, as it does for a file this
  account may not run. RegisterAI then opens the file itself for reading and running.
  Windows opens no alias that way and says so with another error, and refuses a file that
  is denied with access denied again. Only a file that is not denied is started a second
  time, without the job list, so a denied file keeps its own failure. That client is put
  in a new job with the same two limits as soon as the start returns, while it runs, and
  from then on it ends with RegisterAI like any other. The job of the refused start
  would not take it: Windows refuses that join with access denied. RegisterAI ended
  inside the start, which has no job list for an alias, leaves the client suspended for
  good, as a start without the job list left the fake client in
  [the client notes](clients.md); that was not measured for an alias. RegisterAI ended
  between the start and the join leaves the client running outside the job to its own
  end. A client created suspended to be joined before it runs would be left suspended
  for good instead, so the join comes after the start.
- **A start that fails says what an ordinary start says:** the file, the folder to run in
  and Windows' own reason, in the words `Process.Start` uses.
- **A job that cannot be made starts no client.** When Windows refuses the job or its two
  limits, RegisterAI starts nothing and says that it could not make the job that ends the
  client with it, with Windows' own reason. That is a client command that could not be
  started, and it is reported where any start that fails is: the entries' read is
  `unreadable` with exit code 4, a write is `failed` with exit code 1, a `codex mcp get`
  leaves the settings unread, and the conversation with `codex app-server` says so in
  `codex-settings-not-set`. Access denied from the job is never taken for an alias's
  refusal.

What Windows answers for each kind of file, and what happened to a client when the
published RegisterAI was ended in the middle of starting it, is in
[the client notes](clients.md#starting-a-client).

## Time left for a write

`--timeout` is the budget for the whole run, and a client still running when it is spent
is ended. A write ended that way can leave the client's own state behind: on 2026-12-15 a
Claude Code `mcp add` ended in the middle left `.claude.json.lock` in 3 of 13 tries, and
the next add then took 10 to 13 s. Codex writes `config.toml` through a temporary file in
the same folder and a rename, as its source reads, so it can leave that file behind and
never a `config.toml` cut off; see [the client
notes](clients.md#what-a-write-ended-in-the-middle-leaves). So a client command that
writes, `mcp add`, `mcp remove` and the conversation with `codex app-server`, is started
only while 3 s are left, or half of `--timeout` when that is less. A rewrite of the
caller's own Codex entry is one conversation with the app-server, which writes it in
place, and needs what one write needs. A rewrite that removes the entry and adds it again,
Claude Code's and Codex's where the app-server did not take the entry in place, is a
remove and an add, and twice that has to be left before the remove, what one needs for
each: 6 s, or all of a `--timeout` of 6 s or less, which the reads before the remove leave
short. Where it removes a Codex entry, at either scope, it is three when the conversation
after the add writes settings: `codex mcp add` writes none, so that conversation writes
back each setting your own old entry had that the call leaves alone, and writes each
setting the call names. Three times that has to be left, 9 s, which the reads leave short
at a `--timeout` of 9 s or less. The approval is such a setting where the old entry has
one, the one RegisterAI wrote by default among them, and where the call asks for one:
with a word of `--codex-tool-approval`, or with `--tool-approval approve` where that
option is not given. A setting the call takes away is not, because the new entry is
without it, and neither is the approval a new entry gets by default where the old entry
had none or was taken over. Time an app-server spent on a write it did not take counts,
so the remove can then be refused, and the entry stays as it was.
Once the remove has run, the add and that conversation start with whatever is left, also
with less than they need, because refusing them would lose the entry, its settings or
those the call asked for. Only a budget already spent keeps one from starting. What the
result then says differs by client. Claude Code's entries are read from its file, so the
entry reads absent. For Codex the read afterwards, `codex mcp list`, is a command and is
not started either, so the entry reads `unreadable`. When the add ran and only the
conversation did not, the run ends with exit code 0 and `codex-settings-not-set` names
each setting that is gone. A read starts while anything is left.

A write that is not started for this fails with the exit code 1 and changes nothing. Its
command stands in `ran` with no exit code, and the error says how much was left, how much
is needed and that a larger `--timeout` gives it. For the Codex settings the entry stays
as it is, and `codex-settings-not-set` says the same. Claude Code's settings files are
written under the same rule, because a write of `settings.json` cut off in the middle
leaves Claude Code's lock folder behind: too late for one, the entry stays registered,
that file is not written, and `claude-settings-not-set` says what was left and what is
needed. Once unregister has removed the entry, the rule and the answer are taken out with
whatever is left, also with nothing, because a later status reads the entry absent and no
later call would take them out. At Codex's project scope the copy is put back with the time left after the
conversation, which was started with what it needs. The 3 s are above every whole write
measured on an idle machine and below what one took on a busy one; see
[the client notes](clients.md#how-long-a-client-command-takes). `TimeLeftTests`,
`CodexRewriteTests` and `CodexProjectSettingsTests` hold both sides of each limit, with a
clock that stands still.

## Confirming a write

Every write is followed by the same read that preceded it. A register counts only
when the entry reads back with the command, arguments and environment names asked
for; an unregister only when the entry reads back absent. Otherwise the action is
`failed` and the exit code is 1, whatever the client's own exit code was.

## Codex settings

`register` sets three keys of a Codex entry's table: `default_tools_approval_mode` with
`--codex-tool-approval`, `startup_timeout_sec` with `--codex-startup-timeout` and
`tool_timeout_sec` with `--codex-tool-timeout`. A timeout option that is not given leaves
its key alone, and `unset` removes the key; the approval has a default, below.
`CodexSettingsTests` holds these rules against the client model, and `RealClientTests`
runs the real Codex through them.

- **Written through Codex's own interface.** Codex has no `mcp` command for these keys,
  and RegisterAI makes no edit of its own in `config.toml`, so it writes them the way
  Codex's own apps do: `config/value/write` requests to `codex app-server` over its standard input and
  output. Each request is answered before the next is sent, and every answer arrives
  before the input ends, because the app-server stops taking requests when its input
  ends. All of a run's writes go to one app-server. A write of `startup_timeout_sec`
  also removes `startup_timeout_ms`, the older key Codex reads in its place.
- **Plugins switched off for that app-server.** It is started as
  `codex -c features.plugins=false app-server`. Otherwise the app-server syncs Codex's
  curated plugins at its start with `git ls-remote`, RegisterAI ends the app-server's
  input a moment later, the app-server exits, and the git stays behind with the
  app-server's output in hand: RegisterAI would wait 5 s for that output to end, and
  leave behind a git that nobody asked for. The override is a layer of that one process
  and is not written to `config.toml`.
- **Read back before it counts.** The read is the text that
  `codex -c mcp_servers.<name>.enabled=true mcp get <name>` prints. It is the one read
  that shows all three keys without starting an app-server, which keeps `status` a read:
  `mcp list --json` and `mcp get --json` print the two timeouts and not the approval
  mode. The `enabled=true` override makes a disabled entry print its settings, and is not
  written anywhere.
- **Written only on a difference.** The settings are read first, and only those that
  differ are written. When every setting reads as asked, no app-server is started.
  Seconds are compared as numbers, so `60` and `60.0` are the same.
- **Approved where the entry says nothing.** Without `--codex-tool-approval`, a register
  writes `default_tools_approval_mode = "approve"` where the caller's own entry has no
  approval mode, so Codex runs the server's tools without asking: a person who registers a
  server of their own has chosen to use it. A mode the entry has is somebody's choice, so
  it stays: `prompt`, `writes` and `auto`, one a layer above the user configuration gives,
  and one a rewrite keeps. A rewrite that removed the entry and added it again, and whose
  old settings could not be read, loses them, as the rule below says, and the new entry is
  approved. When the settings of a kept entry or of one written in place cannot be read,
  it is not known whether it has one, so nothing is written over it and
  `codex-settings-not-set` says so; an entry that was added, or removed and added again,
  has none, and gets the default even when its read failed. Taking the line out does not keep
  Codex asking, because the next register writes it again: a person who wants to be asked
  sets `prompt`.
- **One option for every client.** `--tool-approval approve` writes the approval over any
  mode, and `--tool-approval unset` removes it only where it is `approve`, leaving every
  other word for the reason above, and writes no default in that run. An entry without the
  line looks the same as one that never had it, so a caller that wants Codex to ask passes
  `unset` on every call. Every register takes the option, for any client and either scope,
  so a caller can hand the same option to every call; for Claude Code it works as
  [Claude Code's approval](#claude-codes-approval) says. `--codex-tool-approval` says
  exactly what the Codex entry holds, and goes before `--tool-approval`.
- **Kept across a rewrite of the caller's own entry.** A rewrite writes the entry's
  `command`, `args` and `env` in place, in one `config/batchWrite` to the app-server,
  which leaves every other key of its table and the file's comments as they were: the
  settings, a rule for one tool, `approval_mode` under
  `[mcp_servers.<name>.tools.<tool>]`, `disabled_tools` and `enabled = false` among them.
  `env` is replaced as a whole, so a variable the call does not name is gone, as after an
  add. A write in place counts once `codex mcp list` reads the entry back as asked. At
  project scope it is written into the copy and put back, as the settings are.
- **Removed and added again where the app-server does not take it.** When the
  app-server refuses the write in place, does not have `config/batchWrite`, or stops before
  it answers while the entry still reads as before and not as asked, the entry is removed
  and added again, as for Claude Code. `codex mcp add` writes a fresh table, so every
  setting the old entry had that the caller did not name is written back, and every other
  key a person put there is dropped: before the write in place RegisterAI reads the table
  as the file holds it, through `config/read`, and `codex-settings-not-set` names the file
  and each such key, with its value where the value says whether the entry and which of
  its tools are used (`enabled`, `required`, `enabled_tools`, `disabled_tools`, `cwd`,
  `env_vars` and the rules under `tools`), and says that the entry's approval now holds for
  each of its tools. When the table could not be read, the advice says what may be gone.
  When the old entry's settings could not be read, it says they are gone.
- **Not known whether it was taken.** An app-server that stops after the write in place
  was sent, for an entry that reads back the same either way because only the value of a
  variable changed, or that then cannot be read back, leaves it unknown whether Codex took
  it. The run fails and the entry is not removed, because the remove would undo what Codex
  took. An app-server that says it took the write while the entry does not read back as
  asked fails the run the same way.
- **A foreign entry passes nothing on.** A foreign entry taken over is always removed and
  added again, and passes nothing on, because its settings were chosen for somebody else's
  server; it gets the approval a new entry gets, and no advice names what it had. A
  register writes the caller's own entry again only when its command changed or
  `--replace` is given.
- **At project scope through a copy.** The app-server writes only the configuration of
  the home it is started with and refuses a write to any other file with
  `configLayerReadonly`, and it leaves files of its own in that home: 73 or 74 files and
  about 1 MB in a fresh one, its databases with their `-shm` and `-wal` files, an
  installation id, a sandbox log and the system skills, measured at codex-cli
  0.179.0-alpha.5.1. So at `--scope project` it is never started in the project.
  RegisterAI makes a scratch home, `registerai-codex-<pid>-<12 hex>` in the user's
  temporary folder, writes a copy of the project's `.codex\config.toml` into it, and starts
  the app-server in it with `CODEX_HOME` set to it. The app-server writes the settings, or
  the caller's own entry in place, into the copy as into its own file, and keeps its
  comments and every other key. When the copy changed, RegisterAI puts it back over the
  project's file in one step, as every
  settings file is written: a temporary file beside it renamed over it, through a link
  when the file is one, and read back. It does so only while the project's file is still,
  byte for byte, what was copied. A file that changed meanwhile is copied and written
  again once, in a fresh home; when it changed again, nothing is put back and
  `codex-settings-not-set` names each setting with why. An entry written in place whose
  copy was not put back was not taken, and is removed and added again as above. The scratch home is removed right
  after each conversation, entry by entry, a read-only file included, and a link in it is
  unlinked without being followed; what cannot be removed gets the advice
  `codex-copy-left`, because the copy holds the entry's command and the values of its
  variables. The read back runs with `CODEX_HOME` set to the project's `.codex` folder,
  as every read at that scope does. A fresh home takes 0.4 to 0.7 s per conversation once
  the executable is warm, so no home is kept between runs, and RegisterAI keeps no files
  of its own. The project's `config.toml` is shared with everyone in the repository once
  it is committed, and an approval in it holds for every person whose Codex trusts the
  project, as the entry itself does.
- **A setting that does not take is reported, not failed.** The entry is added, kept or
  replaced as the table above says, and the action and the exit code are the entry's. A
  setting that does not read back as asked gets the advice `codex-settings-not-set`,
  which names the key, what was asked, what it reads and why: Codex refused the write,
  the app-server could not be started, stopped answering or printed output that is not
  UTF-8, the read failed, a layer above the user configuration overrides the key, or
  Codex took the write and does not print it back, which is how a Codex that does not
  know the key answers.

## Claude Code's approval

`register` approves the tools of the caller's own Claude Code server with one rule,
`mcp__<name>__*`, in `permissions.allow` of the user's `settings.json`, at both scopes.
At project scope it also gives the answer yes that Claude Code's own dialog asks each
person for before it starts a server of the project's `.mcp.json`, in the project's
`.claude\settings.local.json`. `ClaudeApprovalTests` and `ClaudeProjectApprovalTests`
hold these rules against the client model, and `JsonTextTests` and `SettingsFileTests`
hold the edit and the write.

- **The rule in the user's file, and no other.** The file is `settings.json` in the
  folder `CLAUDE_CONFIG_DIR` names when it is set, else in `%USERPROFILE%\.claude`. A rule
  there covers a server of that name in every scope and every project of that person. A
  project's `.claude\settings.json` is shared with everyone who works in the repository,
  so no approval is written there.
- **Edited as text, because Claude Code has no command for it.** Neither `claude mcp add`
  nor `add-json` takes an approval, and no `claude` command writes a permission rule. A
  JSON reader that gives byte offsets finds the place, and that one element is inserted or
  taken out, so the order, the indentation, the line ends and a byte order mark stay.
  `permissions` and `allow` are made where they are missing, in the file's own
  indentation, and a file that does not exist is made in Claude Code's own style. A file
  that is not strict JSON, which is how Claude Code reads it, one that is not UTF-8 or
  holds an escaped half of a surrogate pair, and one whose `permissions` or a list in it
  is of another kind, is left alone with the advice `claude-settings-not-set`, and the
  run goes on: the entry's `toolApproval` is null, and nothing is thrown.
  Claude Code's own writes of the file rewrite all of it with two spaces and line feeds,
  so the file's own style lasts until Claude Code next writes it.
- **One step, under Claude Code's lock.** Claude Code makes a folder `settings.json.lock`
  beside the file while it writes it. RegisterAI takes that folder, waits up to two
  seconds for one somebody holds, takes over one older than ten seconds, and writes
  without it once the wait is over, as Claude Code itself does. It makes the folder in the
  long form of its path, so a folder whose path is longer than 260 characters is locked as
  any other. It reads the file again just before it replaces it and starts over when it
  moved, at most five times; it writes a temporary file beside the file, renames it over
  the file, through a link when the file is one, and reads the result back before it
  counts. While another program holds the file the rename is tried again for up to 2
  seconds, and the file is read again before each try, so a save that program makes in
  place meanwhile is planned from, not overwritten. A save that lands and is let go
  between one read and the rename right after it is not seen, and is overwritten: the
  rename cannot be made while the file is held open against writers, so no read can guard
  that moment.
- **What the rename leaves out.** The new file is a new file: what the old one carried
  beyond its bytes does not come with it. Measured on 2026-12-21 against the published
  executable: a protected access list became the folder's inherited one, the hidden
  attribute went, an alternate data stream went, and a hard link to the file kept the old
  text. Claude Code renames as well: the hard link was measured the same way at 2.1.353,
  the rest read in its program text at 2.1.289. A read-only file, and one another program
  holds without letting it be deleted, are not written: after about 2 seconds of tries the
  write is given up, the file stays as it was, and `claude-settings-not-set` gives
  Windows' reason.
- **What an ended run leaves.** A run ended after it wrote its temporary file and before
  the rename leaves that file beside `settings.json`: `settings.json.registerai-<pid>-<8
  hex>.tmp`, the whole new file. The next write of the file removes each such file whose
  run is over: no process has the number in its name, the one that has it has exited, or
  it started after the file was made. One whose process may still be writing it stays.
  Such a run can leave the lock folder too. It carries no owner, because Claude Code makes
  the same empty folder, so a folder a run left cannot be told from one Claude Code
  holds: RegisterAI writes past it after two seconds and takes it over once it is ten
  seconds old. Claude Code 2.1.353 wrote past one after about half a second, and took
  over one 12 seconds old but not one 8 seconds old.
- **One word for the approval.** `toolApproval` for Claude Code is read from that file:
  `deny` when a deny rule covers the whole server, else `ask` when an ask rule does, else
  `approve` when an allow rule approves the whole server, else `none`. That is the order in
  which Claude Code weighs them. A deny or ask rule covers the server as `*`, `mcp__*`,
  `mcp__<name>` or `mcp__<name>__*`, and as `mcp__<part>` or `mcp__<part>__*` for a part
  of the name that ends at `__`, which Claude Code's documentation says such a rule also
  covers. An allow rule approves it as `mcp__<name>__*`, and as `mcp__<name>` for a name
  without `__` that does not end in `_`. Rules in other files, a project's or a managed
  one, are not read, so at user scope `toolApproval` says what the user's file says.
- **Approved where the file says nothing.** Without `--tool-approval`, register adds the
  rule only where the word is `none`, because any other word is somebody's choice.
  `approve` adds it whatever the word is and takes out the server's own ask rules,
  `mcp__<name>` and `mcp__<name>__*`. `unset` takes out every allow rule that approves the
  whole server, in both forms, and writes none in that run. A deny rule, a rule for one
  tool and a rule that covers other servers as well, such as `mcp__*`, are a person's and
  stay; the advice says when one of them wins.
- **No rule for a name Claude Code reads as another's.** Claude Code takes the server's
  name in a rule to end at the first `__` after `mcp__`: at 2.1.353, `mcp__demo__x__*`
  approved the tool `x__ping` of the server `demo`, and `mcp__demo___*` its tool `_ping`.
  So for a name that holds `__` or ends in `_`, register writes no rule, with any option or
  none, `unset` and unregister take none out, and `claude-settings-not-set` says why. The
  entry is registered all the same, and its `toolApproval` is read as for any other name.
- **Picked up by a running session.** An open Claude Code session reads the change on its
  next turn, so a kept entry whose rule was written is `updated`, and gets no advice to
  restart a session. It is `updated` also where a deny rule, or an ask rule that covers
  other servers as well, wins over the rule written: `toolApproval` is then `deny` or
  `ask`, and `claude-settings-not-set` says the rule was written and which rule wins.
- **Kept by a session's own write, as far as it was measured.** Claude Code 2.1.289's
  program text merges a change of a session into the settings it holds in memory, so a
  session that writes its user settings before it has read the rule could write the file
  without it, and the lock would not stop that. Measured on 2026-12-21 at 2.1.353 in a
  scratch configuration folder, a session's own write of its user settings kept a rule
  added or taken out from outside 5 ms to 5 s before it, in 12 runs of 12. Not measured: a
  change that lands while the session holds its lock, a writer that does not take the
  lock, the session's other ways of writing the file, and an interactive session.
  RegisterAI does not read the file again later; a status shows whether the rule is
  there.
- **Taken out by unregister.** Unregister takes `mcp__<name>__*` out, also when it found
  no entry to remove, so that no later server of that name is approved in advance. The rule
  stays while Claude Code's user file still holds an entry the rule covers, at user scope or
  at local scope in any project, because that entry uses it. Claude Code puts every
  character of a server's name other than a letter, a digit, `_` and `-` as `_` into its
  tools' names, so the rule for `demo_x` covers an entry named `demo.x` as well. An entry in another project's
  `.mcp.json` cannot be seen from here: its tools ask again until a register there writes
  the rule back. A rule a person wrote as `mcp__<name>` stays. At project scope unregister
  also takes the server's name out of `enabledMcpjsonServers` in the project's local file,
  in every spelling Claude Code reads as that name, so that no later server of that name
  starts there unasked; an answer no in `disabledMcpjsonServers` stays.
- **At project scope, the answer about the server too.** Claude Code asks each person
  once, in a dialog, before it starts a server of a project's `.mcp.json`. The answer yes
  adds the server's name to `enabledMcpjsonServers` in the project's
  `.claude\settings.local.json`, and the answer no adds it to `disabledMcpjsonServers`.
  A register at project scope writes that answer yes, the same element in the same list,
  and nothing else: never `enableAllProjectMcpServers`, which approves every server of
  the project, and no answer in the user's `settings.json`, where it would hold for a
  server of that name in every project. The file is edited as text like the user's file;
  where it is missing it is made, with its `.claude` folder, as
  `{"enabledMcpjsonServers": ["<name>"]}` in Claude Code's own style. Claude Code takes no
  lock for this file, so RegisterAI takes none either; it reads the file again, renames a
  temporary file over it and reads it back as it does for the user's file.
- **One word at project scope.** `toolApproval` at project scope is `approve` only when
  the rule approves the tools and the files answer yes about the server:
  `enabledMcpjsonServers` names it, or `enableAllProjectMcpServers` is `true`, in the
  local file or in the user's `settings.json`. It is `deny` when `disabledMcpjsonServers`
  names the server in either file, which wins over a yes as it does in Claude Code, or
  when a deny rule covers it; else `ask` when an ask rule covers it; else `none`, also
  when only one of the two approves. A name in those lists is the server's when Claude
  Code reads it so: every character but an ASCII letter, a digit, `_` and `-` counts as
  `_`, and case counts. A local file that cannot be read, as above, makes the word null,
  is left as it is, and gets the advice `claude-settings-not-set`.
- **Answered where the files say nothing.** Without `--tool-approval`, a register at
  project scope writes the rule and the answer yes only where the word is `none`, each
  only where it is missing. `approve` writes both whatever the word is, apart from an
  answer no in either file, which stays because it is a person's; the advice then says
  that it wins. An answer the user's `settings.json` gives already, yes or no, leaves the
  local file alone.
  `unset` takes out the rule and leaves the answer about the server, because RegisterAI
  cannot tell an answer yes it wrote from one the person gave in the dialog, and that
  answer starts the server without approving its tools.
- **Kept out of git by the person.** When Claude Code writes `.claude\settings.local.json`
  itself in a git work tree that does not ignore the file, it adds
  `**/.claude/settings.local.json` to git's global excludes file. RegisterAI edits no file
  of git's. When it makes the local file in a git work tree, which it finds by a `.git`
  folder or file in the project folder or in a folder above it, the advice
  `claude-local-file-git` names the file, because git offers it for a commit until an
  ignore file names it. A local file that is committed approves the server for everyone
  who clones the repository and trusts the folder.
- **What still asks.** An ask or deny rule wins over the approval in every file Claude
  Code reads, a project's included. A tool its server marks
  `anthropic/requiresUserInteraction` always asks, and `allowManagedPermissionRulesOnly`
  in managed settings makes the rule void. RegisterAI reads none of these, nor an answer
  about the server in a project's shared `.claude\settings.json` or in managed settings.
  Claude Code applies the answer yes in a local file once the person trusts the folder,
  and reports the server as pending approval until then. It asks about the server in
  every other copy of the project, and in a session that starts in a folder below the
  project folder, because on Windows it reads the local file of the folder a session
  starts in.

## Advice

| Code | When |
|---|---|
| `claude-restart-session` | After any change to a Claude Code entry. |
| `claude-approve-project` | After writing a Claude Code project entry. Where the project's local file approves the server, it says for whom, and where Claude Code still asks. |
| `claude-settings-not-set` | Claude Code's approval asked for or written by default does not read back as asked, the user's `settings.json` or the project's `settings.local.json` could not be read or written, or a rule or an answer a person wrote there wins over it; it says which. Also when unregister could not take the rule or the answer out. |
| `claude-local-file-git` | RegisterAI made a project's `.claude\settings.local.json` in a git work tree, where git offers the file for a commit until an ignore file names it. |
| `codex-new-thread` | After any change to a Codex entry. |
| `codex-trust-project` | After writing a Codex project entry. |
| `codex-restart-for-path` | A Codex entry names a bare command that the new-program PATH finds. |
| `codex-settings-not-set` | A Codex setting asked for, carried over or written by default does not read back as asked, or the settings of an entry that was kept or written in place could not be read, so no approval was written; it names each one, what it reads and why. Also when a rewrite of the caller's own entry removed it and added it again because the app-server did not take it in place: it names the file and each key of the old table that this dropped. |
| `codex-copy-left` | The scratch Codex home in which the app-server wrote a project's settings or entry into a copy of its `config.toml` could not be removed; it names what is left and whether the copy, which holds the entry's command and the values of its variables, is among it. |
| `path-missing` | An entry names a bare command, and the folder `--path-folder` names is not on the new-program PATH; its `command` is `registerai path add` for that folder. Without `--path-folder`, the bare command is found in no folder there, and `command` is null because no folder is known. |

## The user PATH

`path add` and `path remove` are the only verbs that write the PATH, and they write only
`HKEY_CURRENT_USER\Environment\Path`. No other verb changes it: `register` with a bare
command reports a missing folder and leaves the PATH to whoever runs the line it offers.

- `path add` takes a full path to a folder that exists, so it cannot add an entry that
  names nothing. It appends after a separator even when the value already ends in one,
  which is what makes the remove after it give back the value byte for byte.
- `path remove` takes off every entry naming exactly the folder given, compared without
  case, surrounding spaces or a trailing separator. A different spelling of the same
  folder, such as one with a variable, is a different entry and is left.
- The value's kind is kept. A value that held only the removed folder is deleted, the way
  an add from nothing created it; a value that becomes empty text stays as empty text.
- A write counts only when the value reads back exactly as written, and only then is it
  announced with `WM_SETTINGCHANGE`. Otherwise the action is `failed` and the exit code
  is 1.

`status` reports, in `path.dead`, every entry of the user PATH that is a full path once
`%NAME%` is expanded (in a `REG_EXPAND_SZ` value only) and names a folder that does not
exist, each with the `registerai path remove` line for it. It never removes one. A network
path is not judged, because asking a share whether a folder exists can take as long as the
network does.
