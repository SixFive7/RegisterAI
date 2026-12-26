# Changelog

What each version of RegisterAI brings. The format is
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

- ✨ **RegisterAI adds a local MCP server to your harnesses, and takes it out again.**
  A harness is the program in which a person works with an AI model. `register` writes the entry,
  `unregister` removes it and `status` reads it. An entry is the user's, for all projects. You can
  repeat `register`: an entry that names your command is kept, and one of yours that names an older
  file is replaced.

- ✨ **Claude Code and Codex are supported, and DeepSeek Harness as a preview.**
  RegisterAI finds each on the PATH, in its usual folders or in its app. The harness's own command
  writes the entry. DeepSeek Harness has none for that, so there RegisterAI writes one line in
  `cordis.patch.yml`, once the harness has read a copy of the changed file and shows the entry as
  asked.

- ✨ **One call is for every harness, and the caller does not have to know any of them.**
  Each has a result with its name, and with an error or an advice to show a person. One that is not on
  the PC is reported and does not make the run fail, unless `register` finds none at all. A program
  that makes the call again at its next start also reaches a harness that was installed since. For
  some harnesses alone there is `--harness`.

- ✨ **`register --except-harness` leaves out a harness that a person switched off.**
  Every other harness gets the entry, also one that a later version adds, so a program with a switch
  for each harness keeps only what is off. The harness left out is read and not written: its result says
  whether an entry is still there, and `unregister` takes that out.

- ✨ **Only an entry that is yours is changed.**
  Yours is one that names your command, or that starts a program under a folder you gave with
  `--owned-root`. Somebody else's is refused with exit code 3, unless you pass
  `register --take-over`.

- ✨ **What a person added to an entry that is right stays, and the answer says so.**
  `register` keeps an entry with other arguments or variables, and the advice `entry-differs` names
  what differs; `--replace` writes what you asked. One of yours that names another program is written
  again, with the arguments and variables of the call. One that is switched off stays off, and the
  advice `entry-disabled` says how to switch it on, or why it is off.

- 🔒 **`register` approves the server's tools, so the harness runs them without asking.**
  In Claude Code that is one rule in the user's `settings.json`, in Codex a key of the entry, and
  DeepSeek Harness runs the tools without asking by itself. `--tool-approval unset`, passed on every
  `register`, writes no approval and takes one away. A setting that asks for this server alone stays
  unless you pass `approve` or a word of Codex's own, and one that refuses always stays. In Claude Code
  the advice `approval-overridden` names a rule of a project or an organisation that wins.

- ✨ **A server that needs it can get more time, with `--startup-timeout` and `--tool-timeout`.**
  They say how long the harness waits for the server to start and for one call of a tool. Codex and
  DeepSeek Harness get them. RegisterAI sets none in Claude Code: in a call for every harness its
  result says so in an advice, and the others get theirs. With `--harness claude-code` it is a usage
  error.

- ✨ **Every change is read back before it counts.**
  The entry has to have the command, the arguments and the variables you asked for. A change that
  cannot be confirmed is a failure, and the result has the line that makes it by hand, where the
  harness has a command for it.

- ✨ **A run that fails says so, with a sentence and an exit code other than 0.**
  Exit code 6 says that the entry is as asked, and its approval or a time limit is not. When the answer
  cannot be written, the sentence is on standard error. A harness that is not on the PC does not fail a
  call for all of them, and a path without a file gives 0 and the state `ours-stale`.
  [Exit codes](docs/reference/output.md#exit-codes) has them all.

- ✨ **The answer is one JSON document, made for installers and scripts.**
  The errors and advice in its results are sentences that a program can show to a person as they are.
  `describe` prints the commands, the words and the document's schema as JSON, and `help` the commands
  and the words as text. RegisterAI asks nothing and reads no input.

- ✨ **`--dry-run` says what would happen, and changes nothing.**
  It decides as a real run does, and gives the same exit code as far as it can tell.

- ✨ **One time limit holds for the whole run.**
  `--timeout` sets it, and 30 seconds is the default. A change by a harness starts only while 3 seconds
  are left, or half of `--timeout` when that is less, because one that is cut off can leave a lock file
  behind.

- ✨ **Programs that call RegisterAI at the same moment take turns.**
  One call writes to a harness at a time, and another waits for it, but no longer than until a third
  of its `--timeout` is over. After that it goes on all the same, and a change that does not read back
  is `failed`.

- ✨ **One more harness is one folder in the code and one line in a list.**
  It also gets a page and tests. [Adding a harness](docs/adding-a-harness.md) says what to find out,
  write and test.

- 📦 **RegisterAI is one file of about 4 MB for Windows x64, and needs no runtime.**
  It is built with .NET 11 as a native program. There is nothing to install. To get rid of it, run
  `unregister` for your servers and delete the file.

- 📦 **The licence allows every use except a competing commercial product or service.**
  Five years after a version came out it is under the MIT licence as well. [The licence](LICENSE) is
  what counts, and `registerai license` prints it.

- 📝 **The documentation has a guide, a page for installers, a reference and a page for each harness.**
  [The index](docs/README.md) shows them all.

### Security

- 🔒 **The program is not signed: compare it with `SHA256SUMS` before you run it.**
  The [quick start](README.md#quick-start) has the lines for that.

- 🔒 **The value of a variable is kept out of the output.**
  The answer names the variables alone, and what a harness prints is searched for their values.
  When reading what a harness has registered fails, nothing that was read is repeated.
  [Values that are kept out](docs/reference/output.md#values-that-are-kept-out) says where that ends.

- 🔒 **RegisterAI changes no project's files, no PATH and nothing in the registry.**
  [What it changes, and what it never touches](docs/reference/rules.md#what-it-changes-and-what-it-never-touches)
  is the full list.

- 🔒 **RegisterAI starts a harness's own program, and no batch file.**
  cmd.exe would read the arguments of a batch file a second time. A file that is not a Windows program
  is refused too. A `claude.exe` that the search finds has to say that it is Claude Code, because
  another program has that name. For DeepSeek Harness's `dsh.cmd` it starts what that file stands for:
  the app, or `node.exe` with the package's script.

- 🔒 **When RegisterAI is ended, the harness it started ends too.**
  What that harness started ends with it, unless it was started to live outside that.
