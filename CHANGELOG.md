# Changelog

What each version of RegisterAI brings. The format is
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the versions are
[semantic](https://semver.org/spec/v2.0.0.html). [Contributing](CONTRIBUTING.md#rules-for-a-change) says how
to write an entry.

| Icon | Meaning | Icon | Meaning |
|---|---|---|---|
| ✨ | new capability | 🐛 | fix |
| 🔧 | behaviour or configuration change | 🔒 | security or permissions |
| 🗑️ | removal or deprecation | 💥 | breaking, or the reader must act |
| 📝 | documentation | ✅ | tests and the gate |
| 📦 | packaging, installer, release pipeline | ⚡ | performance |
| ♻️ | refactor with no behaviour change | ⬆️ | dependency move |

## [Unreleased]

## [1.0.1] - 2026-12-27

This version repairs one fault of 1.0.0. No option, key, word or exit code changed, so a program that
calls 1.0.0 needs no change.

### Fixed

- 🐛 **`unregister` takes the approval out too when Claude Code is stopped right after its write.**
  The entry was gone, but the answer was `failed` with exit code 1, and nothing said that the approval was still in
  `settings.json`. The next `unregister` took it out. Now a removal counts once the entry is gone, and its
  approval goes with it.

## [1.0.0] - 2026-12-27

RegisterAI is a small Windows program that adds your MCP server to the AI coding programs on your PC,
and takes it out again. These pages call such a program a harness. One command does it for Claude
Code, Codex and, as a preview, DeepSeek Harness, and answers in JSON, so an installer can use it too.

This is the first version to build on. The caller does not have to know any harness: a later version
that knows one more needs no change in the program that calls it.

### Added

- ✨ **RegisterAI adds a local MCP server to your harnesses, and takes it out again.**
  A harness is the program in which a person works with an AI model. `register` writes the entry,
  `unregister` removes it and `status` reads it. An entry is for one Windows user, in every project. It is safe
  to repeat a call.

- ✨ **Claude Code and Codex are supported, and DeepSeek Harness as a preview.**
  RegisterAI finds each on the PATH, in its usual folders or in its app. The harness's own command writes the
  entry. DeepSeek Harness has no command for that, so there RegisterAI writes one line in its file, once the
  harness has read a copy of it as asked.

- ✨ **One call is for every harness, and the caller does not have to know any of them.**
  Each has a result with its name, and with an error or an advice to show to a person. One that is not on the PC
  is reported and does not make the call fail, unless none is found. A program that makes the call at each start
  also reaches a harness that was installed since.

- ✨ **`register --except-harness` leaves out a harness that a person switched off.**
  Every other harness gets the entry, also one that a later version adds.
  [For installers](docs/installers.md#let-the-person-choose-per-harness) says how to make a switch for each.

- ✨ **Only an entry that is yours is changed.**
  Yours is one that starts the program you name, or a program in the folder you give with `--owned-root`. Any
  other is refused with exit code 3, unless you pass `register --take-over`.

- ✨ **What a person added to an entry that is right stays, and the answer says so.**
  `register` keeps an entry that starts your program with other arguments or variables, and the advice
  `entry-differs` names what differs. `--replace` writes those of the call. An entry that is switched off stays
  off, and an advice says how to switch it on.

- ✨ **A server that needs it can get more time, with `--startup-timeout` and `--tool-timeout`.**
  They say how long the harness waits for the server to start and for one call of a tool. Codex and DeepSeek
  Harness take them. In Claude Code RegisterAI sets none, and its result says so.

- ✨ **Every change is read back before it counts.**
  A change that cannot be confirmed is a failure. The result then has the line that makes the change by hand,
  where the harness has a command for it.

- ✨ **The answer is one JSON document, made for installers and scripts.**
  Its errors and advice are sentences that a program can show as they are. The
  [exit code](docs/reference/output.md#exit-codes) tells an entry that failed from a setting that did.
  RegisterAI asks nothing and reads no input. `describe` prints the whole contract as JSON.

- ✨ **`--dry-run` says what would happen, and changes nothing.**
  It gives the exit code that the real run would give, as far as it can tell.

- ✨ **One time limit holds for the whole run.**
  `--timeout` sets it, and 30 seconds is the default. A change is started only while there is time to finish it,
  because one that is cut off can leave a lock file of the harness behind.

- ✨ **Programs that call RegisterAI at the same moment take turns.**
  One call writes to a harness at a time. Another waits for it, but no longer than a third of its `--timeout`.

- ✨ **One more harness is one folder in the code and one line in a list.**
  [Adding a harness](docs/adding-a-harness.md) says what to find out, write and test.

- 📦 **RegisterAI is one file of about 4 MB for Windows x64, and needs no runtime.**
  It is built with .NET 11 as a native program. There is nothing to install.

- 📦 **The licence allows every use except a competing commercial product or service.**
  Five years after a version came out it is under the MIT licence as well. [The licence](LICENSE) is what counts.

- 📝 **The documentation has a guide, a page for installers, a reference and a page for each harness.**
  [The index](docs/README.md) shows them all.

### Security

- 🔒 **`register` approves the server's tools, so the harness runs them without asking.**
  `--tool-approval unset`, passed every time, takes the approval away and writes none. A setting that refuses always
  stays. In Claude Code the approval goes by the server's name, so
  [a project can use it too](SECURITY.md#what-to-know-about-the-approval). DeepSeek Harness has no setting for it,
  and runs the tools without asking.

- 🔒 **The program is not signed: compare it with `SHA256SUMS` before you run it.**
  The [quick start](README.md#quick-start) has the lines for that.

- 🔒 **The value of a variable is kept out of the output.**
  The answer names the variables alone, and what a harness prints is searched for their values.
  [Values that are kept out](docs/reference/output.md#values-that-are-kept-out) says where that ends.

- 🔒 **RegisterAI changes no project's files, no PATH and nothing in the registry.**
  [What it changes, and what it never touches](docs/reference/rules.md#what-it-changes-and-what-it-never-touches) is
  the full list.

- 🔒 **RegisterAI starts a harness's own program, and no batch file.**
  cmd.exe would read the arguments of a batch file a second time. The `claude.exe` that the search finds has to say
  that it is Claude Code, because another program has that name.

- 🔒 **When RegisterAI is ended, the harness it started ends too.**
  What that harness started ends with it, unless it was started to live on.
