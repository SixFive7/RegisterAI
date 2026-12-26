# Codex

[At a glance](#at-a-glance) | [Where RegisterAI looks for it](#where-registerai-looks-for-it) |
[How an entry is written](#how-an-entry-is-written) | [Tool approval](#tool-approval) |
[Time limits](#time-limits) | [What a person does next](#what-a-person-does-next) |
[When something fails](#when-something-fails) | [By hand](#by-hand) |
[What RegisterAI relies on](#what-registerai-relies-on) | [Not covered](#not-covered)

## At a glance

| Id | `codex` |
|---|---|
| Program | `codex.exe` |
| The entry lives in | `config.toml` in `%USERPROFILE%\.codex`, or in the folder `CODEX_HOME` names |
| Files RegisterAI writes itself | None |

## Where RegisterAI looks for it

In this order, unless `--harness-exe codex=<path>` names the file:

1. `codex.exe` in each folder on the PATH.
2. `%USERPROFILE%\.local\bin`.
3. The Codex desktop app from the Microsoft Store, package `OpenAI.Codex`: the `codex.exe`
   the app itself runs. RegisterAI asks Windows where the package is.
4. The files the app lists in `%LOCALAPPDATA%\OpenAI\Codex\chrome-native-hosts-v2.json`. That
   list can name an older copy, so it comes after the app.
5. A global npm install, `%APPDATA%\npm\node_modules\@openai\codex`.

## How an entry is written

| Step | Command |
|---|---|
| Read it | `codex mcp list --json`, and `codex mcp get <name>` for the approval and the time limits |
| Add it | `codex mcp add <name> --env KEY=VALUE -- <command> <args>` |
| Remove it | `codex mcp remove <name>` |
| Write your own entry again, its approval or a time limit | `codex app-server` |

`codex app-server` is the interface through which Codex's own apps change its configuration.

**Your own entry is written again in place.** Only its command, arguments and variables
change. Everything else a person put there stays, such as comments, a rule for one tool,
`disabled_tools` and `enabled = false`. The variables are replaced as a whole, so name every
one the server needs.

**An entry you take over** is removed and added again. It keeps none of its settings, because
they were chosen for another server.

**A project's own entry**, in its `.codex\config.toml`, counts once the person trusts the
project. Codex then merges the two key by key, and the project's value wins.

Codex replaces no variables in a command, so `'${LOCALAPPDATA}/Demo/demo-mcp.exe'` starts
nothing. Give the full path.

## Tool approval

The approval is a key of the entry, `default_tools_approval_mode`. An entry without it leaves
the choice to Codex.

| | What `register` writes |
|---|---|
| `--tool-approval` left out | `approve`, where the entry has no mode |
| `--tool-approval approve` | `approve`, over any mode |
| `--tool-approval auto`, `prompt` or `writes` | Exactly that mode of Codex's own |
| `--tool-approval unset` | Takes out `approve`, and leaves any other mode |

- **`auto`, `prompt` and `writes` are Codex's own**, so a call with one of them needs
  `--harness codex`. Without it the call is a usage error.
- **`unset` leaves the choice to Codex, and `prompt` makes it ask.** Taking the line out of
  `config.toml` does not help, because the next `register` writes it again.
- **To take out a mode such as `prompt`**, set `approve` first and `unset` after that, both with
  `--harness codex`, or remove the line in `config.toml`.

`toolApproval` in the output is the mode, or `none` when the entry has none.

**What can win over it.** A mode from a level above your own configuration, such as an
organisation's. `toolApproval` then shows that mode, and RegisterAI leaves it. When you asked
for another, the advice `settings-not-set` says so, and the exit code stays 0.

## Time limits

| Option | Key of the entry | When you set none |
|---|---|---|
| `--startup-timeout` | `startup_timeout_sec` | 30 seconds |
| `--tool-timeout` | `tool_timeout_sec` | 300 seconds |

When a tool's time is up, Codex cancels the call and gives the model an error. Progress messages
from the server do not extend it.

```powershell
registerai register --name demo --owned-root 'C:\Apps\Demo' --tool-timeout 600 -- 'C:\Apps\Demo\demo-mcp.exe'
```

## What a person does next

Start a new thread. One that is open does not see the change.

For a command without a folder, such as `demo-mcp.exe`, Codex uses the PATH it was started
with. The advice `restart-for-path` says so: a Codex that was started before the folder was on
the PATH has to be restarted.

**A switched-off entry.** Codex starts no server whose entry says `enabled = false`, and an
organisation can switch one off as well. `enabled` in the output is then false, and the advice
`entry-disabled` says how to switch it on, or gives Codex's reason. RegisterAI never switches
it on.

## When something fails

- **Codex does not take your own entry in place.** The run fails with exit code 1. `error`
  gives Codex's own words, and the entry is as it was. To write it afresh, run `unregister` and
  then `register`; every other key of its table is then gone.
- **Codex stops before it says whether it took it.** RegisterAI reads the entry back. When it
  is as you asked and was not so before, the change counts; otherwise the run fails with exit
  code 1. Run it again then.
- **A time limit or the approval did not take.** The entry is registered, the exit code is 6,
  and `error` names the setting, what it reads and why. An older Codex that does not know a
  setting shows up this way. When they could not be confirmed, Codex can have written them.
- **`config.toml` cannot be read.** The entry is `unreadable`, and nothing is written. Codex
  quotes the line it stopped at, which can hold a secret, so RegisterAI leaves the text of the
  line out and keeps its number.

## By hand

```powershell
codex mcp add demo --env 'DEMO_HOME=<value>' '--' 'C:\Apps\Demo\demo-mcp.exe' --stdio
codex mcp remove demo
```

Keep the quotes around `--`: when the command came with npm, PowerShell takes a bare one away.
When PowerShell does not know the command, write `&` and the path in `harnessPath` in its place.

The approval and the time limits go in `config.toml`, in the entry's own table:

```toml
[mcp_servers.demo]
default_tools_approval_mode = "approve"
startup_timeout_sec = 60
tool_timeout_sec = 600
```

## What RegisterAI relies on

Seen on Windows 11 x64. "Test" means that a test of RegisterAI runs the real program for it.
"Three versions" are codex-cli 0.166.0-alpha.6, 0.179.0-alpha.5.1 and 0.180.0-alpha.5.1.

| Fact | Version | Day |
|---|---|---|
| `mcp list --json` prints each entry with its command, arguments and variables, values included | 0.179.0-alpha.5.1, test | 2026-12-25 |
| `mcp add` over an existing name writes a fresh entry, without the approval and the time limits | Three versions | 2026-12-25 |
| `mcp get` prints the approval and both time limits as text; the JSON forms leave the approval out | 0.178.0-alpha.5 | 2026-12-15 |
| The app-server's `config/value/write` sets one key, and `config/batchWrite` writes command, arguments and variables and leaves every other key and comment | Three versions | 2026-12-25 |
| With plugins on, the app-server starts a `git ls-remote` that outlives it, so RegisterAI starts it with `-c features.plugins=false` | 0.178.0-alpha.5 | 2026-12-15 |
| The time limits are 30 and 300 seconds when none is set, and progress messages do not extend them | 0.178.0-alpha.5 | 2026-12-21 |
| No variable in a command is replaced | 0.155.0-alpha.9.2 | 2026-09-24 |
| A project's entry counts once the project is trusted, merged key by key | Three versions | 2026-12-25 |
| A file it cannot read is reported with the line it stopped at, or with the value of a wrong kind | 0.179.0-alpha.5.1, 0.180.0-alpha.5.1 | 2026-12-25 |
| The desktop app runs `app\resources\codex.exe` in its package, and its list can name older copies | App 26.1218.6710.0 | 2026-12-25 |
| A command takes 0.1 to 0.4 seconds, and 49 of 51 conversations with the app-server took less than 3 seconds | 0.179.0-alpha.5.1 | 2026-12-21 |
| `config.toml` is written through a temporary file and a rename, so a write that is cut off leaves the old file or the new one | Read in its source, 0.179.0-alpha.5.1 | 2026-12-21 |

## Not covered

- An entry in a project's `.codex\config.toml`. RegisterAI does not read it.
- Codex versions older than 0.166.0-alpha.6: nobody tried them with the calls RegisterAI makes
  now. By its source, 0.103.0 has no `default_tools_approval_mode`.
- A `CODEX_HOME` in another folder that trusts your profile folder: Codex then also uses the
  `.codex` in your profile, and RegisterAI was not tried with that.
