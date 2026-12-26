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
  Its id is `deepseek-harness`. It has no command that adds a server, so RegisterAI writes one
  line in `cordis.patch.yml`, once the harness has read a copy of the changed file and shows the
  entry as asked. `--dry-run` tries that copy too, and gives exit code 1 when the change would
  fail. The harness runs tools without asking, and RegisterAI cannot change that. `--harness all`,
  and `status` without `--harness`, include it, so there is a third result.

- ✨ **`status` and `register` say when the harness has your server switched off.**
  Every entry has the new key `enabled`. For your own entry that is switched off the new advice
  `entry-disabled` says how to switch it on, or gives the harness's reason. RegisterAI leaves it
  off.

- ✨ **`register` says when it keeps your own entry though you asked for something else.**
  Your entry that names your command keeps its arguments and variables, as before. When they are
  not those of the call, the new advice `entry-differs` names what differs, and never a value. The
  exit code stays 0, and `--replace` writes what you asked for.

- ✨ **A rule elsewhere that wins over the approval in Claude Code is named, with its file.**
  RegisterAI reads the settings an organisation put on the PC, and those of the projects Claude
  Code lists. When a rule there makes your server's tools ask, the new advice
  `approval-overridden` says which. It also names a file there that could not be read. RegisterAI
  changes none of those files.

### Changed

- 💥 **Options, keys and words say "harness", and no longer name one product.**
  `--client` is `--harness`, `--client-exe` is `--harness-exe`, and the options that began with
  `--codex-` begin with `--`. In the document `client` is `harness`, `clientPath` is
  `harnessPath`, and `codex` is `settings`, which no longer repeats `toolApproval`. The action
  `client-not-found` and the name of exit code 5 are `harness-not-found`. The advice
  `claude-restart-session` and `codex-new-thread` are both `restart-session`,
  `codex-restart-for-path` is `restart-for-path`, and `codex-settings-not-set` is
  `settings-not-set`. In `describe`, `clients` is `harnesses`, `client-command` is
  `harness-command`, `config` is a text, and `scopes`, `requiredWhen` and a command's `argument`
  are gone. An old option is a usage error, and `schema` is still 1.

- 💥 **Exit code 6 says that the entry is right, and its approval or a time limit is not.**
  Such a run gave 0 before, with advice. The result's `error` now says which setting it is and
  why, or that it could not be confirmed.

- 💥 **An option that one of the harnesses you name lacks is a usage error.**
  The message names that harness, and nothing runs. Before, `--client all` with a time limit or a
  word such as `prompt` set it in Codex and passed over Claude Code. Make two calls now.

- 💥 **No option takes away a word such as `prompt` in one call any more.**
  In 0.4.0 `--codex-tool-approval unset` did. `--tool-approval unset` took away `approve` alone,
  and still does. Write `approve` first, and take that away with a second call.

- 🔒 **`register` approves the server's tools in Claude Code too.**
  Claude Code runs them without asking, as Codex did since 0.4.0. RegisterAI adds one rule to your
  `settings.json`, and `unregister` takes it out. Everything else in that file stays.
  `--tool-approval unset`, passed on every call, writes no approval and takes one away.
  `toolApproval` was null for Claude Code, and is now `approve`, `ask`, `deny` or `none`. When
  RegisterAI cannot write the rule, the exit code is 6: for a name that holds `__` or ends in `_`,
  and for a `settings.json` that Claude Code cannot read, such as one with a comment.

- 🔧 **Your own Codex entry is changed in place, so what you added to it stays.**
  A rule for one tool, `disabled_tools` and `enabled = false` were lost before, because the entry
  was removed and added again. When Codex does not take the change, the run fails and the entry is
  as it was.

- 💥 **A `claude.exe` counts only when its file says that it is Claude Code.**
  The Claude desktop app has a `claude.exe` too, which opens a window. Another program of that
  name on the PATH is passed over. If you use one on purpose, name it with `--harness-exe`.

- 🔧 **The Codex inside its desktop app is used before the copies that app lists.**
  A copy in that list can be older.

- 💥 **A batch file named with `--harness-exe` is a usage error.**
  cmd.exe reads a batch file's arguments a second time, which changes a path such as `C:\Apps\R&D`
  and can run a command inside it. Name the program the batch file runs. Only DeepSeek Harness
  takes its own `dsh.cmd`.

- 🔧 **A change is started only while 3 seconds of `--timeout` are left.**
  Or half of `--timeout`, when that is less. A change that is cut off can leave a lock file of the
  harness behind, and the next one then waits for it. One that removes the entry and adds it again
  needs twice that, so it always fails with a `--timeout` of 6 or less. `error` says how much time
  was needed.

- 🔧 **Ending RegisterAI from outside also ends the harness it started.**
  What that harness started ends with it. Before, it ran on, or stayed behind for good when it was
  only just being started.

- ⬆️ **RegisterAI is built with .NET 11.**
  It still needs no runtime on your PC.

- 📝 **The documentation is new.**
  It has a guide, a page for installers, one for [upgrading](docs/upgrading.md), one for problems, a
  reference, and a page for each harness. [The index](docs/README.md) shows them all.

### Removed

- 💥 **`--scope` and `--project` are gone: an entry is always the user's, for all projects.**
  `--scope user` is a usage error too, and 0.4.0 asked for it, so every `register` and
  `unregister` has to lose it. An entry that 0.4.0 wrote for a project stays in that project's
  file, where RegisterAI no longer sees it: take it out with the harness's own command. The keys
  `scope` and `project` and the advice `claude-approve-project` and `codex-trust-project` went
  with them.

- 💥 **`path add`, `path remove` and `--path-folder` are gone: RegisterAI changes no PATH.**
  The key `path`, the list of folders on the PATH that no longer exist and the advice
  `path-missing` went with them, and so did the key `command` of an advice, which only that one
  used. A folder that 0.4.0 put on the PATH stays there until you take it out in Windows.

### Fixed

- 🐛 **A document that cannot be written no longer ends in exit code 0 with nothing said.**
  With nobody reading standard output, or none at all, RegisterAI lost its answer without a word.
  Now the exit code is 1, or the run's own when that is not 0, and standard error says why.

- 🐛 **When a harness removed the old entry and could not add the new one, `error` says so.**
  The line in `manual` then adds the new one.

- 🐛 **A write that leaves the old value of a variable is a failure.**
  Only the names of the variables were compared after a write. Now their values are too, where
  the harness shows them, as Codex does. `error` names the variable and neither value.

- 🐛 **The line in `manual` works in PowerShell when npm installed the harness.**
  npm puts a script on the PATH, and PowerShell keeps a bare `--` from a script. The line now has
  it in quotes.

- 🐛 **What a harness prints or leaves running no longer spoils or holds up the answer.**
  One byte that is not UTF-8 stopped RegisterAI without a result. A warning from Codex made its
  list unreadable. And a program that a harness left running held RegisterAI's own output open, so
  whoever read that to its end waited for it.

- 🐛 **A file of a harness that cannot be read no longer ends the run without a result.**
  A Claude Code configuration that is not UTF-8 did, and a list of Codex, of its app or of VS Code
  in another form. A configuration is `unreadable` now, with exit code 4, and a list of programs
  is passed over. With a folder in the file's place `status` said `absent`.

- 🐛 **A file that is not a Windows program is refused before Windows tries to start it.**
  Windows can put up a dialog for such a file and wait until somebody closes it. npm leaves one in
  Claude Code's place when its install script did not run.

- 🐛 **A `--name` or an `--env` key that ends in a line break is a usage error.**
  The check let one through at the end.

### Security

- 🔒 **An error about a damaged JSON file no longer repeats what the file holds.**
  With `true`, `false` or `null` mistyped in it, the error held the rest of the file, and so every
  secret there. Now it gives the line and the byte where reading stops.

- 🔒 **More ways in which a secret could reach the output are closed.**
  A message from Codex about a damaged `config.toml` quoted the line it stopped at, which can hold
  a secret of any server. And a value given with `--env` showed when it held a tab or a line feed
  that the harness printed as `\t` or `\n`, when it began with another value of the call, or when Codex repeated it in a refusal.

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
