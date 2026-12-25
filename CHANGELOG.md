# Changelog

Everything notable that has happened to RegisterAI. The format is
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the versions are
[semantic](https://semver.org/spec/v2.0.0.html).

A version is a git tag. The build reads it from the nearest `v*` tag through MinVer, so
no version number is typed into a project file. A section heading carries the bare
version and the date of the commit the tag is on; the tag carries the `v`.

Entries go under `[Unreleased]` as the work lands. A release moves them under its own
heading.

Every entry opens with one icon from the palette below, then a bold one-sentence
headline, then the whole of what happened. The icon says what the entry is.
[`build/New-ReleaseNotes.ps1`](build/New-ReleaseNotes.ps1) builds each release page
from that shape: the section's opening paragraphs, then one line per entry linked to its
lines in this file.

| Icon | Meaning | Icon | Meaning |
|---|---|---|---|
| ✨ | new capability | 🐛 | fix |
| 🔧 | behaviour or configuration change | 🔒 | security or permissions |
| 🗑️ | removal or deprecation | 💥 | breaking, or the reader must act |
| 📝 | documentation | ✅ | tests and the gate |
| 📦 | packaging, installer, release pipeline | ⚡ | performance |
| ♻️ | refactor with no behaviour change | ⬆️ | dependency move |

## [Unreleased]

### Added

- ✨ **DeepSeek Harness is supported, as a preview.**
  Its id is `deepseek-harness`, and `--harness all` includes it. RegisterAI finds the desktop
  app and the npm package. DeepSeek Harness has no command that adds a server, so RegisterAI
  writes one line of its own in `cordis.patch.yml`, once DeepSeek Harness has read a copy of
  the changed file and shows the entry as asked; every other line stays. `--dry-run` has it
  read that copy too, so it gives exit code 1 for a change that would fail.
  `--startup-timeout` and `--tool-timeout` work for it. It runs a server's tools without
  asking and has no setting for that: `toolApproval` is always `approve`, and
  `--tool-approval unset` changes nothing there and says so in the advice
  `settings-not-set`, with exit code 0. A name of more than 32 characters is refused, and an
  entry that is in the file in another form has to be taken out by hand.

- ✨ **`status` and `register` say when Codex has the server switched off.**
  Every entry carries the new key `enabled`: true or false as Codex lists it, and null for
  Claude Code, where there is no entry, and where Codex does not say. For the caller's own
  entry that is switched off there is the new advice `entry-disabled`, which says how to
  switch it on, or the reason Codex gives when an organisation did it. Before, such an entry
  read as `ours` and nothing said that Codex does not start its server. RegisterAI never
  switches an entry on, and neither the state nor the exit code changes.

- ✨ **A rule elsewhere that wins over Claude Code's approval is named, with its file.**
  `status` and `register` read an organisation's Claude Code settings on this PC, in the
  registry and in `managed-settings.json`, and the settings files of each project Claude Code
  lists. An `ask` or `deny` rule there that covers the server wins over the approval in the
  user's `settings.json`, and the new advice `approval-overridden` names it. An organisation's
  rule holds in every project, so `toolApproval` says what it says; a project's holds there
  alone and leaves the word as it is. RegisterAI writes none of these files, and what
  `register` writes still follows the user's file alone. Not read are settings an organisation
  sends from Anthropic's server and folders Claude Code does not list.

### Changed

- 💥 **Exit code 6 says that the entry is as asked and a setting that goes with it is not.**
  Exit code 0 now means that everything that was asked is there and was read back. In 0.4.0
  a Codex setting that did not read back, named or written by default, left the exit code 0
  and `error` null, and only the advice said so. It is exit code 6 now, and the client's
  `error` says it too; the `action` is the entry's, as before. The same holds for Claude
  Code's approval, for an `unregister` that cannot take that approval out, for a `status`
  that cannot read the settings of the caller's own entry, and for a dry run that meets one
  of these. A server whose name holds `__` or ends in `_` gets no approval in Claude Code,
  so its `register` gives 6 unless `--tool-approval unset` is passed. With several clients 6
  comes last before 0. What a person or an organisation chose stays exit code 0 with its
  advice: an entry that is switched off, a rule that wins over the approval, and a Codex key
  that a layer above the user configuration overrides. A caller that takes every exit code
  but 0 for a registration that failed has to read 6 as one that is there.

- 💥 **A `claude.exe` counts only when its file says it is Claude Code, on PATH as well.**
  The Claude desktop app has a `claude.exe` of its own, which opens a window. On PATH and in
  `%USERPROFILE%\.local\bin` RegisterAI took the first `claude.exe` by its name; now its
  version resource has to name the product Claude Code there too, as in the npm install and
  the VS Code extension. A file that does not is passed over, the search goes on, and the
  error names it when nothing else is found. Whoever replaced `claude.exe` with a program of
  their own names it with `--client-exe`, which takes the file as it is.

- 🔧 **Codex is taken from the Codex desktop app's own package before the app's list.**
  The list the app keeps can name an older copy: measured on 2026-12-25 it named codex-cli
  0.166 and two files that were gone, while the app itself ran 0.180. RegisterAI now asks
  Windows where the app's package is and takes the `codex.exe` in it, after PATH and
  `%USERPROFILE%\.local\bin` and before the list and the npm install.

- 🔒 **In Claude Code, `register` approves every tool of the server with one rule in `settings.json`.**
  Claude Code has no command for it, so RegisterAI adds `mcp__<name>__*` to
  `permissions.allow` of the user's own `settings.json`. Every other key, value and number
  stays, in its order, and the file gets the format Claude Code gives it itself: two
  spaces, line feeds and no byte order mark. A file in which nothing has to change is not
  written. The file is written in one step under Claude Code's own lock folder,
  `settings.json.lock`, read again just before it is replaced and before each try of the
  rename while another program holds it, and read back. A temporary file a run ended
  before its rename left beside it is removed by the next write once that run is over.
  A rule the file has for the server stays: an `ask` or a `deny` rule, or `mcp__<name>`.
  `--tool-approval approve` takes out the server's own `ask` rules, and `unset` takes out
  every rule that approves the whole server. `unregister` takes the rule out unless Claude
  Code still holds an entry the rule covers, such as `demo.x` for `demo_x`, at user scope
  or in a project's local scope. A Claude Code entry's `toolApproval` is read from
  that file: `approve`, `ask`, `deny` or `none`. A kept entry whose rule was written is `updated`, without the advice to restart
  a session, because a running session picks the rule up on its next turn; it is
  `updated` also where an `ask` or `deny` rule wins over the rule written, and the advice
  says the rule was written and which rule wins. A server whose name holds `__` or ends
  in `_` gets no rule, and none is taken out for it, because Claude Code reads such a rule
  as one for tools of a shorter server's name as well; the advice says so. A file Claude
  Code would not read, one that is not UTF-8, names a key twice or holds an escaped half of
  a surrogate pair, and a rule that wins over the approval, get the new advice
  `claude-settings-not-set`; nothing is written into such a file, and the entry stays
  registered. The file is written only while the time a write needs is left,
  as a client command is; too late, it is not written, the advice says so and the exit
  code is 6. Once `unregister` has removed the entry, the rule is taken out with
  whatever is left.

- 🔧 **A rewrite of the caller's own Codex entry writes it in place, so every other key of its table stays.**
  Codex's app-server writes the entry's `command`, `args` and `env` in one
  `config/batchWrite`, which leaves every other key of the table and the file's comments
  as they were: the settings, a rule for one tool, `disabled_tools` and `enabled = false`.
  Before, `register --replace` and a rewrite for a new command removed the entry and added
  it again, which writes a fresh table, and wrote back only the three settings RegisterAI
  reads. The write counts once `codex mcp list` reads the entry back as asked. Where the
  app-server does not take it, because it lacks `config/batchWrite`, refuses it, does not
  start or stops before it answers, the run fails with exit code 1 and the entry is as it
  was: the error says why in Codex's own words, how the entry reads, and what a person can
  do. A Codex without that interface can therefore no longer have an entry rewritten by
  `register`; `unregister` and then `register` still write it afresh. A rewrite in place
  needs the time one write needs. A refusal that repeats the value of a variable has it taken out, also where
  it is quoted with escapes, before the refusal is cut short. Held against the real Codex
  at codex-cli 0.179.0-alpha.5.1.

- 🔧 **Ending RegisterAI from outside now ends the client it is starting or running.**
  RegisterAI puts itself in a Windows job that ends everything in it when RegisterAI is
  ended, and whatever it starts is in that job from its creation. What a client started
  itself goes with it. After a normal end RegisterAI lets go of the job first, so what a
  client left running lives on as before. Before, a client stayed suspended for good when
  RegisterAI was ended inside its start, and ran on unsupervised when it was ended later.
  Measured on 2026-12-25 with the published executable ended inside its start of a client:
  the client was gone in 25 of 25 tries, at most 2 ms later.

- 🔧 **A client command that writes is started only while 3 seconds of `--timeout` are left.**
  Or half of `--timeout` when that is less, and a rewrite that removes an entry and adds
  it again needs that for each of its two commands before the first: 6 seconds, or all of
  a `--timeout` of 6 or less, which the reads before it leave short. Codex's rewrite of the
  caller's own entry in place is one write. A write cut off by the budget can leave the client's lock behind: a Claude
  Code add ended in the middle left `.claude.json.lock` in 3 of 13 tries, and the next add
  took 10 to 13 seconds. A write that is not started fails with exit code 1 and changes
  nothing, it stands in `ran` without an exit code, and its error says how much was left
  and how much is needed. The conversation that writes Codex settings follows the same
  rule and says so in `codex-settings-not-set`, also for the approval a new Codex entry
  gets by default: the entry is added all the same with exit code 6, and its
  `toolApproval` reads `none`. A read still starts while anything is left, and once a
  rewrite has removed the old entry, the new one is written with whatever is left.

- 💥 **A batch file named with `--client-exe` is a usage error now, and nothing runs.**
  cmd.exe reads a batch file's arguments a second time. Measured once per case on
  2026-12-21, it expanded `%OS%`, dropped the `^` of `a^b`, did not start the program for
  `^&|<>()!`, and for `a"&echo injected>injected.txt&"b` ran a command of its own that
  wrote a file, so a server path such as `C:\Apps\R&D\demo.exe` would not arrive as asked.
  `--client-exe` naming a `.cmd` or `.bat` file, in capitals or not, exits with code 2 and
  an error that names the file and asks for the program it runs. The search passes over a
  batch file, also one the Codex desktop app's manifest names, and names it when it finds
  no client, and the start refuses one from any source.

- 📝 **The contract and the client notes say how a client is started, and why.**
  `docs/contract.md` gives the job, why a batch file is refused, output that is not UTF-8
  and the time rule. `docs/clients.md` gives what became of the client when the published
  executable was ended inside its start, what a
  write ended in the middle leaves, measured for Claude Code and read in Codex's source,
  and how long each client's commands took on 2026-12-21 with Claude Code 2.1.353 and
  codex-cli 0.179.0-alpha.5.1. The README gives the time rule under `--timeout`, the
  refusal of a batch file and what happens to a client.

- 📝 **The documents say what RegisterAI writes into the clients' settings files, and how.**
  They said that RegisterAI never edits a client's configuration file; Claude Code has no
  command that writes a permission rule, so that line is the exception, and the documents
  say how it is written.
  `docs/clients.md` records what was measured on 2026-12-21 at Claude Code 2.1.353 with
  `claude -p` against a stand-in for the API: the rule for each kind of name, the `ask`
  and `deny` rules that win, a session that picks the change up, and how Claude Code
  writes the file itself, its lock included. `SECURITY.md` says that the rule names the
  server and not its program. `docs/clients.md` records what was measured for the
  app-server at codex-cli 0.179.0-alpha.5.1: the files it leaves in a fresh home, the time
  a conversation there takes, and that it starts none of the programs its configuration
  names. They say how a rewrite of the caller's own Codex entry is written in place, and
  `docs/clients.md` records what the app-server's `config/batchWrite` did with an entry's
  table.

- ✅ **The tests read each client's job, arguments and environment from inside it.**
  The fake client writes down what it finds before it does anything else, and
  `ClientStartTests` holds RegisterAI's start against it through the published executable:
  the job's two limits, 33 awkward arguments, the environment, the refusal of a batch
  file, the failures in Windows' own words, output that is not UTF-8, and who lives on
  when RegisterAI is ended or done. `TimeLeftTests` holds the time rule on both sides of
  each limit with a clock that stands still.

- 💥 **Every JSON document carries `"schema": 2`, because keys and words were removed.**
  The `project` and `path` keys, the advice codes `claude-approve-project`,
  `codex-trust-project` and `path-missing`, and the verbs `path add` and `path remove`
  are gone, as the entries under Removed say, and the README's rule for a removed key or
  word is a new schema number. Every other key and word reads as it did under schema 1.
  A caller that refuses a schema other than the one it knows refuses every document of
  1.0.0 until it reads schema 2.

### Removed

- 💥 **`--scope project` and `--project` are gone: RegisterAI registers for all projects only.**
  RegisterAI 0.4.0 wrote an entry into one project with `--scope project --project <dir>`:
  Claude Code's into `<project>\.mcp.json`, through `claude mcp add --scope project` run
  in the project folder, and Codex's into `<project>\.codex\config.toml`, through
  `codex mcp add` with `CODEX_HOME` set to that folder, which RegisterAI made where it was
  missing. Both options are a usage error with exit code 2 now, and nothing runs.
  `--scope user` is still taken, and `--scope` may be left out. RegisterAI neither reads
  nor removes such an entry any more. A person takes one out with the client's own
  command, in PowerShell, here for `demo` in `C:\src\repo`:
  `Push-Location -LiteralPath 'C:\src\repo'; claude mcp remove demo --scope project; Pop-Location`
  for Claude Code, and
  `$before = $env:CODEX_HOME; $env:CODEX_HOME = 'C:\src\repo\.codex'; codex mcp remove demo; $env:CODEX_HOME = $before`
  for Codex. Until then Claude Code uses the project's entry in that folder, ahead of the
  one for all projects, as its documentation says. The README says what to look at first
  and what stays in the folder.

- 💥 **The advice codes for a project entry and the result key `project` are gone.**
  `claude-approve-project` and `codex-trust-project` were written only after a project
  entry, and `project` was null in every result at user scope. `scope` stays, and is
  always `user`. In `describe`, each client's `scopes` holds `user` alone, its `config`
  has no `project`, and an option has no `requiredWhen`.

- 💥 **`path add`, `path remove` and `--path-folder` are gone: RegisterAI writes nothing in the registry.**
  RegisterAI 0.2.0 to 0.4.0 put a folder on the user PATH,
  `HKEY_CURRENT_USER\Environment\Path`, with `path add <folder>`, took it off with
  `path remove <folder>`, and took `--path-folder <dir>` for the `path-missing` advice.
  `path` is not a verb now and `--path-folder` is not an option: each is a usage error
  with exit code 2, and nothing runs. A folder an older version put on the PATH stays
  there; a person takes it off in the Windows dialog for the account's environment
  variables, which `rundll32.exe sysdm.cpl,EditEnvironmentVariables` opens. RegisterAI
  still reads the PATH a new program gets, to find the file a bare command names, and
  `codex-restart-for-path` stays. The product's ban list refuses every managed member
  that writes the registry, and a house rule reads the product for a native registry
  writer.

- 💥 **The `path` key, the list of dead PATH entries and the `path-missing` advice are gone.**
  Every document had a `path` key: the user PATH block for `status` and the path verbs,
  and null in the others. `status` no longer reads the user PATH for entries that name a
  folder that is gone. An entry whose bare command is found in no folder of the PATH a new
  program gets has a null `resolvesTo` and no advice. In `describe`, the output schema has
  no `path`, `userPath` or `deadEntry`, and a verb has no `argument`.

### Fixed

- 🐛 **A document that cannot be written no longer ends in exit code 0 with nothing said.**
  With a standard output nobody reads, one that cannot be written, or none at all,
  RegisterAI lost its document and ended with exit code 0 and an empty standard error,
  measured on 2026-12-25 for `status`, `describe`, `help` and `--version`. It ends with exit
  code 1 now, or with the run's own when that is not 0, and standard error says why and what
  the run's own was. The error of a defect in RegisterAI says to run `status`, because what
  was done before it is not in that document.

- 🐛 **A `.claude.json` that is there and cannot be opened no longer reads as no entry.**
  With a folder in its place `status` said `absent` and `unregister` said that nothing needed
  doing, both with exit code 0. It reads `unreadable` now, with exit code 4, as a file that
  is held open or cut short does.

- 🐛 **When a rewrite removed the old entry and could not add the new one, the error says so.**
  The error named only the client command that failed, and the entry's absence stood in
  `after` alone. It says now that the old entry is gone and that the line in `manual` adds
  the new one.

- 🐛 **An `ask` or `deny` rule with `*` anywhere in it is seen, such as `mcp__de*` for `demo`.**
  RegisterAI knew `*`, `mcp__*` and `mcp__<name>__*` and took any other rule with a `*` for one
  that leaves the server alone, so it reported tools as approved that Claude Code asks about.
  Measured at Claude Code 2.1.358 with 12 rules, each as an ask and as a deny.

- 🐛 **Output from a client that is not UTF-8 no longer stops RegisterAI.**
  RegisterAI read both of a client's streams as strict UTF-8, so one byte that was not
  ended the reading, left the client writing into a full pipe until the budget ended it,
  and then stopped RegisterAI with exit code 1,
  `RegisterAI stopped on an unexpected error` and no result: 30.5 s on 2026-12-21 for
  150 KB of Latin-1 from `codex mcp list`. Both streams are read to their end now, with
  U+FFFD for each byte that is not UTF-8. Standard output that is not UTF-8 fails the
  command whatever its exit code, reported where the contract reports such a failure: the
  entries' read is `unreadable` with exit code 4, a write is `failed` with exit code 1, a
  `codex mcp get` leaves the settings unread, and the conversation with
  `codex app-server` stops at the first such line and says so in
  `codex-settings-not-set`, both with exit code 6. Each error names the client and says
  its output was not UTF-8. Standard error fails nothing and is reported as it is. A
  byte order mark no longer switches the reading to another encoding: a UTF-8 mark at
  the very start is skipped, and a UTF-16 mark counts as bytes that are not UTF-8.

- 🐛 **A Codex list or get that also writes to its standard error is read from its standard output.**
  RegisterAI read the answer of `codex mcp list --json` and of `codex mcp get` from both
  streams together, so a warning on standard error made the list `unreadable`, with exit
  code 4, and a line there that looked like a setting was read as that setting. Only
  standard output is read for an answer now.

- 🐛 **A process a client leaves behind no longer holds RegisterAI's own output open.**
  A client was given every handle RegisterAI could pass on, its own standard output
  among them, so a process the client started and left running kept that output open
  after RegisterAI had exited, and a program that read RegisterAI's output to its end
  waited for that process. A client gets its three standard handles now and nothing
  else.

- 🐛 **A Claude Code file that is not UTF-8 reads as `unreadable` and no longer stops RegisterAI.**
  RegisterAI read `.claude.json` and `.config.json` as strict UTF-8, so one byte that was
  not UTF-8 stopped it with exit code 1, `RegisterAI stopped on an unexpected error` and
  no result, measured for `status` on 2026-12-21. A file that began with the UTF-8 byte order mark was read
  instead, with U+FFFD in place of that byte. Such a file is `unreadable` now, as a file
  that is not JSON is: `status` exits 4, `register` and `unregister` are
  `refused-unreadable` with exit code 4 and run nothing, and the error says that the
  file is not UTF-8. A file in UTF-8 with the mark is read as before, and so is one that
  begins with a UTF-16 or UTF-32 mark, in that encoding: a file in UTF-16 with its mark
  read as an entry on 2026-12-21.

- 🐛 **A file that is not a Windows program is refused before Windows is asked to start it.**
  For such a file Windows may put up its dialog for a 16-bit application and wait for a
  person to close it: seen on 2026-12-21 for a text file named with `.exe`, which held
  the call for 4 minutes. npm keeps a shell script where Claude Code's program goes until
  the package's install script has run, so `--client-exe` or a broken install could hand
  RegisterAI one. RegisterAI reads the file's first bytes now, `MZ` and then `PE\0\0`
  where the header points, and a file that is anything else fails its client command
  with an error that says it is not a Windows program.

- 🐛 **A `--name`, or an `--env` key, that ends in a line feed is a usage error now.**
  Both checks let one line feed through at the end, because the end of their pattern also
  matched before a final line feed. Such a name now exits with code 2 and the check's
  usual error, and nothing runs. Before, `unregister --name` with such a name ran with it.

- 🔒 **What Codex printed when a call failed no longer shows the value of a variable.**
  When `codex mcp list`, `codex mcp get` or the conversation that writes an entry's
  settings failed, RegisterAI quoted what Codex printed as it was: in the run's error, in
  the entry's `codex.error` and in the advice `codex-settings-not-set`. An error that
  quoted a line of `config.toml`, as a TOML parse error does, then showed the value of a
  variable the entry was given, its old value when the run gave it a new one, or the value
  of another server's variable. Each value given with `--env` is taken out now, and so is
  what Codex repeats of a file it cannot read, whoever's it is: the text of the line it
  stopped at, and a value of a wrong kind, as in ``invalid type: integer `4` ``. The number
  of the line, the kind and the key stay. Both happen before the output is cut to 300
  characters, so a cut leaves no part of a value. Held against what codex-cli
  0.179.0-alpha.5.1 and 0.180.0-alpha.5.1 printed on 2026-12-25 for 11 kinds of damage.

## [0.4.0] - 2026-12-21

RegisterAI registers a local MCP server with Claude Code and Codex by running each
client's own command, and reads every change back before it reports it.

`register` now sets three things in a Codex entry that `codex mcp add` has no option for:
whether Codex asks before it runs the server's tools, how long it waits for the server to
start, and how long it waits for a tool. Only the settings that differ are written. Where
an entry does not say, Codex now runs the server's tools without asking, unless the caller
passes `--tool-approval unset` on every call; every client takes that option. Claude Code
is also found when it came with npm or with the VS Code extension. An entry whose command
is the same path spelled another way is kept instead of rewritten. Existing calls keep
working, and in Codex they now approve the server's tools; the results gain members and
values, and the schema number stays 1.

### Added

- ✨ **`register` sets three settings of a Codex entry through Codex's app-server, and reads them back.**
  `--codex-tool-approval`, `--codex-startup-timeout` and `--codex-tool-timeout` set the
  entry's `default_tools_approval_mode` (`auto`, `prompt`, `writes` or `approve`),
  `startup_timeout_sec` and `tool_timeout_sec` (whole seconds from 1 to 86400), at user
  scope; `unset` removes a key, and a timeout left out is left alone. Codex has no
  `mcp` command for them, so they go as `config/value/write` requests to one
  `codex app-server` per run, started with plugins switched off, and each counts only
  once `codex mcp get` prints it back. Only the settings that differ are written. A
  rewrite of the caller's own entry writes back the settings the old one had, because
  `codex mcp add` drops them; an entry taken over passes none on. A kept entry whose
  settings were written is reported with the new action `updated`.

- ✨ **A Codex setting that does not take is reported, and the entry stays registered.**
  The new advice `codex-settings-not-set` names each setting asked for or carried over
  that does not read back as asked, what it reads and why: Codex refused the write, the
  app-server could not be started or stopped answering, the read failed, a layer above
  the user configuration overrides the key, or Codex took the write and does not print
  it back, which is how a version without the key answers. The entry's action and the
  exit code are what they would be without the settings.

- ✨ **`status` and `register` report the settings of the caller's own Codex entry.**
  A `status` result, and the entry `before` and `after` in every other result, carry
  `codex`: the three settings as `codex mcp get` printed them, or why they could not be
  read. It is null for Claude Code, a foreign entry, no entry, `unregister`, and after a
  failed write. `describe` gives its schema, and the schema number stays 1.

- ✨ **`--tool-approval approve|unset` says for every client whether a server's tools run unasked.**
  `approve` lets the client run the server's tools without asking, also where the entry
  said otherwise. `unset` takes an approval away, leaves any other word the entry has, and
  writes no approval in that run, so a caller whose user wants to be asked passes it on
  every call. Every register call takes it, for any client and either scope; this version
  sets it for Codex at user scope and changes nothing for Claude Code or at project scope.
  With both options, `--codex-tool-approval` decides for Codex. The entry `before` and
  `after` in every result, and a `status` result, carry `toolApproval`: `approve`, the
  client's other word as it stands, `none` where the entry has none, or null where this
  version does not set it or could not read it. `describe` gives its schema, and the
  schema number stays 1.

- ✨ **Claude Code is found in an npm global install and in the VS Code extension as well.**
  Where neither PATH nor `%USERPROFILE%\.local\bin` holds `claude.exe`, RegisterAI looks
  in the npm package beside each `claude.cmd` on PATH and then in `%APPDATA%\npm`, and
  after that in `%USERPROFILE%\.vscode\extensions`: the folder `extensions.json` names for
  the extension, else the highest version by number that `.obsolete` does not list. A file
  in these places counts only when its version resource, read without starting the file,
  names the product Claude Code, which the Claude desktop app's `claude.exe` does not. npm
  leaves a shell script as the package's `bin\claude.exe` until the package's install
  script runs; RegisterAI then takes the platform package's `claude.exe`, and it never runs
  `claude.cmd`. A machine that found Claude Code before finds the same file: `--client-exe`
  and the two places before take a file by its name, as they did. When Claude Code is not
  found, the error names every place looked and each file passed over with its product
  name. `describe` lists the new places.

### Changed

- 🔒 **In Codex, `register` approves every tool of the server unless the entry says otherwise.**
  A register that names no approval writes `default_tools_approval_mode = "approve"` into
  the caller's own Codex entry at user scope where the entry has no approval mode: a new
  entry, one taken over, one written again, and one an earlier version wrote. Codex then
  runs the server's tools without asking. A mode the entry has, `prompt`, `writes` or
  `auto`, or one a layer above the user configuration gives, stays, also across a
  rewrite, except one whose old settings could not be read before it: they are gone,
  the advice says so, and the new entry is approved. When a kept entry's settings cannot
  be read, nothing is written over them and `codex-settings-not-set` says so. Taking the
  line out does not keep Codex asking, because the next register writes it again: a
  person who wants to be asked sets `prompt`, and a caller passes `--tool-approval unset`
  on every call. At project scope nothing is written. A rule a person set for one tool and
  the list of disabled tools are not among the settings RegisterAI reads, so a rewrite of
  the entry drops them, as before, and the entry's approval then holds for those tools too.

- 🔧 **An entry names the caller's command when it is the same full path spelled another way.**
  Forward slashes, case, a doubled separator, `.` and `..`, and 8.3 short names are set
  aside when an entry's command is compared with the caller's, so `register` keeps such
  an entry instead of rewriting it, which for Codex would drop every setting a person
  added. A link or a junction to the same file still names another command, because it
  can be pointed elsewhere.

- 📝 **The help, the README, the contract and the client notes describe the Codex settings.**
  `docs/clients.md` lists what RegisterAI relies on in `codex app-server` and
  `codex mcp get`, measured on 2026-12-15 at codex-cli 0.178.0-alpha.5, and
  `docs/contract.md` says why each rule is what it is. The help puts an option too long
  for its column on a line of its own. `SECURITY.md` names the settings among what
  RegisterAI can change. The README and the client notes give the limits Codex uses when
  neither timeout is set, 30 seconds for a server to start and 300 for a tool to answer,
  and what it does when the time is up, measured on 2026-12-21. The client notes record
  what `codex mcp get` prints of a rule for one tool and what `codex mcp add` drops,
  measured the same day at codex-cli 0.179.0-alpha.5.1.

- 📝 **The client notes record where npm and the VS Code extension put Claude Code.**
  `docs/clients.md` gives the layouts, the version resources and what npm does with the
  package's install script, measured on 2026-12-15 with Claude Code 2.1.347, npm 11.20.0,
  Node.js 26.12.1 and VS Code 1.150.0, and what was not covered: other editors, a moved
  extensions folder, other package managers and Windows on Arm. `docs/contract.md` says why
  the new places check the product name and the two before them do not, and the README
  names the new places.

- ⬆️ **The NativeAOT compiler packages are 10.0.16, the version the .NET 11 SDK restores.**
  `Microsoft.DotNet.ILCompiler` and `Microsoft.NET.ILLink.Tasks` are referenced by the
  SDK, and a restore under SDK 11.0.101 records 10.0.16 in
  `src/RegisterAI/packages.lock.json`, where 10.0.12 stood.

### Fixed

- 🐛 **The source builds with the .NET 11 SDK, whose analyzers refused one dictionary.**
  `global.json` rolls forward to the newest SDK installed, and under SDK 11.0.101 IDE0028
  refused the `new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)` in
  `ClientRules.Environment`, so 0.3.0's source did not build there. It is a collection
  expression with the comparer as its argument now.

- ✅ **The tests' check on the person's own Claude Code settings can fail now.**
  Three tests with the real clients end by looking for their scratch folder in the
  person's own `.claude.json` and `config.toml`, to show that nothing was written there.
  They looked for the folder's path as Windows spells it, and JSON doubles every
  backslash, so the check on `.claude.json` could not find one. It looks for the folder's
  own name now, and it answers with the names of the files, so a failure no longer prints
  the settings.

## [0.3.0] - 2026-10-04

RegisterAI registers a local MCP server with Claude Code and Codex by running each
client's own command, and reads every change back before it reports it.

The program works exactly as 0.2.0 did. The README is new and walks through every
command with an example. From this version on, a release page lists one line per change,
each linked to the full entry in the changelog.

### Added

- 📦 **Each release page lists one line per change, linked to the full entry in the changelog.**
  `build/New-ReleaseNotes.ps1` reads a version's section of `CHANGELOG.md` and writes the
  body of its GitHub release: the section's opening paragraphs, then each entry as its
  icon and headline with a `read more` link to the entry's own lines in the changelog the
  tag carries, then the icon legend and a link to the whole section. It refuses a
  changelog that differs from HEAD, a tag that is not at HEAD, and any entry or group not
  written in the shape it reads. A body over GitHub's 125,000 characters keeps its
  headlines and drops the per-entry links. `build/New-Release.ps1` runs it before it tags
  HEAD, so a changelog in the wrong shape stops a release before anything is tagged. The
  release script now finds the section by its `## [<version>] - <date>` heading, and
  refuses a release that leaves entries under `[Unreleased]`.

- ✅ **`ChangelogTests` keeps the changelog in the shape the release page is built from.**
  Each entry opens with one icon from the legend and a bold headline of one sentence and
  at most 100 characters, whose first five words are not repeated as the first five of
  its detail. The legend is a table of exactly the twelve icons, two to a row. The first
  heading is `[Unreleased]` and every other one is the bare version and a date, each
  released section opens with a paragraph, and its groups are the Keep a Changelog set in
  that format's order, each at most once. The generator is run against a small changelog in scratch: the links carry
  each entry's own line range and the footer the section's anchor, and each refusal fires
  on the defect it names. Every rule has a planted control that must fail.

### Changed

- 📝 **The README is written for a first reading, with an example for every command.**
  It opens with what RegisterAI does and how to install it and check the download, and a
  quick start of three lines. Each command has its own part with its usage line and an
  example, and the options, clients and scopes, ownership rules, output and exit codes
  each have a table or a short list. A section says what RegisterAI changes on a machine
  and what it never touches, and the last ones cover building, testing and releasing from
  source. Every fact was checked against the code.

- 📝 **Every changelog entry has an icon and a one-sentence headline, and nothing was taken out.**
  The 0.1.0 and 0.2.0 sections were reshaped into the form above: each gained an opening
  paragraph, its entries were sorted into Keep a Changelog groups, and each entry gained
  an icon and a headline, with the text it had before following word for word. The
  headings gained the brackets Keep a Changelog writes, and `[Unreleased]` is where the
  next entries go.

- 📝 **`SECURITY.md` names the `.codex` folder RegisterAI creates for a Codex project entry.**
  Before writing a Codex entry at project scope, RegisterAI creates `<project>\.codex`
  when it is missing, because Codex refuses a configuration folder that does not exist,
  and removes it again when the write fails and the folder is still empty. The list of
  what RegisterAI can change on a machine left this out.

- 📝 **The real-client facts were measured again at Claude Code 2.1.289.**
  `RealClientTests` passed on 2026-10-04 against Claude Code 2.1.289 and codex-cli
  0.159.0-alpha.12.1, run in scratch, and `docs/clients.md` names those versions. The
  sentence there about Codex not expanding variables now gives what it rests on: the
  date it was measured, 2026-09-24, the codex-cli version, 0.155.0-alpha.9.2, and the 48
  attempts.

## [0.2.0] - 2026-10-03

RegisterAI can put a folder on the user PATH and take it off again, and `status` reports
the entries of the user PATH that name a folder that is gone. Nothing changes the PATH
unless one of the two new verbs is run.

### Added

- ✨ **Two new verbs put a folder on the user PATH and take it off again.**
  `path add <folder>` and `path remove <folder>` change the user PATH,
  `HKEY_CURRENT_USER\Environment\Path`, when asked to and at no other time. Adding a
  folder that is there already writes nothing; removing takes off every entry naming
  exactly that folder, case aside. The value keeps its kind, every write is read back
  before it counts and is then announced to running programs, and both take
  `--dry-run`. `path add` refuses a folder that does not exist.

- ✨ **`status` reports the user PATH entries that name a folder that does not exist.**
  `status` lists the entries of the user PATH that name a folder that does not exist,
  each with the `registerai path remove` line for it, and removes none of them.

### Changed

- 🔧 **The `path-missing` advice carries the line that adds the folder, given `--path-folder`.**
  `--path-folder <dir>` names the folder a bare command lives in. The `path-missing`
  advice then reports when that folder is not on the PATH and carries the
  `registerai path add` line for it, in place of the Windows editor for environment
  variables it offered before.

- 🔧 **The JSON documents gain a `path` key, and the schema number stays 1.**
  Every JSON document gains a `path` key: the user PATH block for `status` and the path
  verbs, and null in the others. The schema number stays 1.

## [0.1.0] - 2026-10-03

The first release. RegisterAI registers a local MCP server with Claude Code and Codex, at
user or project scope, through each client's own `mcp add` and `mcp remove`. It changes
only an entry that is the caller's own and reads every change back before it reports it.

### Added

- ✨ **RegisterAI registers a server with Claude Code and Codex, at user or project scope.**
  `status`, `register` and `unregister` for Claude Code and Codex at user and project
  scope. An entry is the caller's own when it names the caller's command or resolves
  under an `--owned-root`; every other entry is refused. Every write is read back
  before it counts. Advice codes say what a person has to do next.

- ✨ **One table defines the command line, the help text and `describe`.**
  The command-line contract: one table feeds the parser, the help text and
  `describe`. Every usage error is one JSON document with exit code 2. `license`
  prints the terms compiled into the executable. A fake client plays `claude.exe` or
  `codex.exe` for the tests.

- ✅ **The real Claude Code and Codex are tested too, never against a real configuration.**
  Tests against the real Claude Code and Codex, copied into scratch and pointed at
  scratch configuration, at both scopes. `docs/clients.md` lists what they hold and
  the versions they were measured at.

- ✅ **The repository starts with its build rules, its house rules and a machine-details scan.**
  The repository: licence, build settings, banned calls, house-rule tests and the
  machine-details scan with its pre-commit hook. The executable prints its version.
