# Codex

## At a glance

| Id | `codex` |
|---|---|
| Program | `codex.exe` |
| The entry is in | `%USERPROFILE%\.codex\config.toml`, or `config.toml` in the folder that `CODEX_HOME` names |
| The approval is in | The entry itself |

RegisterAI writes no file here. Codex makes every change.

## Where RegisterAI looks for it

1. `codex.exe` in each folder on the PATH, then in `%USERPROFILE%\.local\bin`.
2. The Codex desktop app from the Microsoft Store, package `OpenAI.Codex`: the `codex.exe` that the app itself runs.
3. The files the app lists in `%LOCALAPPDATA%\OpenAI\Codex\chrome-native-hosts-v2.json`. That list can name an older
   copy, so it comes after the app.
4. A global npm install, `%APPDATA%\npm\node_modules\@openai\codex`.

`--harness-exe codex=<path>` takes the file you name in place of this search.

## How an entry is written

| Step | Command |
|---|---|
| Read it | `codex mcp list --json`, and `codex mcp get <name>` for the approval and the time limits |
| Add it | `codex mcp add <name> --env KEY=VALUE -- <command> <args>` |
| Remove it | `codex mcp remove <name>` |
| Write your entry again, its approval or a time limit | `codex app-server`, through which Codex's own apps change its configuration |

**Your own entry is written again in place.** Its `command`, `args` and `env` become those of the call, and a comment
inside one of them can go. Everything else a person put there stays: a rule for one tool, `disabled_tools`,
`enabled = false`, other comments, and `env_vars`, which hands on variables that Codex itself has.

**An entry you take over** is removed and added again. It keeps none of its settings, because they were chosen for another
server.

**A project's own entry**, in its `.codex\config.toml`, counts once the person trusts the project. Codex merges the two
key by key, and the project's value wins.

Codex replaces no variables in a command, so `'${LOCALAPPDATA}/Demo/demo-mcp.exe'` starts nothing. Give the full path.

## Tool approval

The approval is a key of the entry, `default_tools_approval_mode`. Without it the choice is Codex's.

| | What `register` writes |
|---|---|
| `--tool-approval` left out | `approve`, where the entry has no mode |
| `--tool-approval approve` | `approve`, over any mode |
| `--tool-approval auto`, `prompt` or `writes` | That mode, which is Codex's own. It needs `--harness codex` |
| `--tool-approval unset` | Takes out `approve`, and leaves any other mode |

`toolApproval` in the output is the mode, or `none` when the entry has none. A tool can have a mode of its own, which does
not show there. With `approve` Codex does not ask, and with `prompt` it always does. With `writes` it asks for a tool that
the server does not mark as read-only. `auto` is the same, but does not ask when the server marks that tool as neither
destructive nor open to the world.

- **To be asked after every later `register` as well**, set `prompt` once. A `register` without the option leaves it.
- **To take out a mode such as `prompt`**, set `approve` first and `unset` after that, both with `--harness codex`, or
  remove the line in `config.toml`.
- **What can win over it** is a mode from a level above your own configuration, such as an organisation's. `toolApproval`
  shows that mode. When you asked for another, the advice `settings-not-set` says so, and the exit code stays 0.

## Time limits

| Option | Key of the entry | When you set none |
|---|---|---|
| `--startup-timeout` | `startup_timeout_sec` | 30 seconds |
| `--tool-timeout` | `tool_timeout_sec` | 300 seconds |

When a tool's time is up, Codex cancels the call and gives the model an error. Progress messages from the server do not
extend it.

## What a person does next

Start a new thread. One that is open does not see the change.

For a command without a folder, such as `demo-mcp.exe`, Codex uses the PATH it was started with. A Codex that was started
before the folder was on the PATH has to be started again, and the advice `restart-for-path` says so.

Codex starts no server whose entry says `enabled = false`, and an organisation can switch one off as well. `enabled` in the
output is then false. The advice `entry-disabled` says how to switch it on, or gives Codex's reason.

## When something fails

- **Codex refuses to change your entry in place.** The exit code is 1, `error` has Codex's own words, and the entry is as it
  was. To write it afresh, run `unregister` and then `register`. Every other key of its table is then gone.
- **Codex stops before it says whether it made the change.** RegisterAI reads the entry back. When it is as you asked and was
  not so before, the change counts. Otherwise the exit code is 1: run it again.
- **A time limit or the approval did not take.** The entry is registered, the exit code is 6, and `error` names the setting,
  what it reads and why. An older Codex that does not know a setting shows up this way.
- **`config.toml` cannot be read.** Nothing is written, and the exit code is 4. Codex quotes the line it stopped at, which can
  hold a secret, so RegisterAI gives its number and leaves the text out.

## By hand

```powershell
codex mcp add demo --env 'DEMO_HOME=<value>' '--' 'C:\Apps\Demo\demo-mcp.exe' --stdio
codex mcp remove demo
```

Keep the quotes around `--`: when the command came with npm, PowerShell takes a bare one away. When PowerShell does not know
the command, write `&` and the path in `harnessPath` in its place.

The approval and the time limits go in `config.toml`, in the entry's own table:

```toml
[mcp_servers.demo]
default_tools_approval_mode = "approve"
startup_timeout_sec = 60
tool_timeout_sec = 600
```

## What RegisterAI relies on

Seen on Windows 11 x64. "Test" means that a test of RegisterAI runs the real program for it. "Three versions" are codex-cli
0.166.0-alpha.6, 0.179.0-alpha.5.1 and 0.180.0-alpha.5.1.

| Fact | Version | Day |
|---|---|---|
| `mcp list --json` prints each entry with its command, arguments and variables, values included | 0.179.0-alpha.5.1, test | 2026-12-25 |
| `mcp add` over an existing name writes a fresh entry, without the approval and the time limits | Three versions | 2026-12-25 |
| `mcp get` prints the approval and both time limits as text; the JSON forms leave the approval out | 0.178.0-alpha.5 | 2026-12-15 |
| The app-server's `config/value/write` sets one key, and `config/batchWrite` writes command, arguments and variables and leaves every other key and comment | Three versions | 2026-12-25 |
| It writes `args` and `env` as a whole, so a comment between their values goes | Read in its source, 0.179.0-alpha.5.1 | 2026-12-27 |
| When each mode asks | Read in its source, 0.180.0-alpha.5.1 | 2026-12-27 |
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
- Codex versions older than 0.166.0-alpha.6: nobody tried them with the calls RegisterAI makes now. By its source, 0.103.0
  has no `default_tools_approval_mode`.
- A `CODEX_HOME` in another folder that trusts your profile folder: Codex then also uses the `.codex` in your profile, and
  RegisterAI was not tried with that.
