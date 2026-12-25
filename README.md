# RegisterAI

RegisterAI adds a local MCP server to Claude Code and Codex from the command line, and
takes it out again. It is one small executable for Windows x64.

It writes each entry through the client's own interface: `mcp add` and `mcp remove`, and
three settings of a Codex entry through Codex's own app-server, which at project scope
writes into a copy of the project's `.codex\config.toml` that RegisterAI then puts back in
one step. Claude Code has no command
that approves a server or its tools, so for that RegisterAI adds one line to your Claude
Code `settings.json` itself, and at project scope one to the project's
`.claude\settings.local.json`, and leaves the rest of each file as it was. After each
change it reads the entry back, and it answers with one JSON document: what it found,
what it did, and what a person still has to do. It never prompts and never reads from
stdin, so an installer or an agent can run it unattended.

- [Install](#install)
- [Quick start](#quick-start)
- [Commands](#commands)
- [Options](#options)
- [Clients and scopes](#clients-and-scopes)
- [Whose entry it is](#whose-entry-it-is)
- [Output](#output)
- [Exit codes](#exit-codes)
- [What it changes, and what it never touches](#what-it-changes-and-what-it-never-touches)
- [Use from an installer or an agent](#use-from-an-installer-or-an-agent)
- [Building from source](#building-from-source)
- [Compatibility](#compatibility), [Security](#security), [License](#license)

## Install

1. Download `RegisterAI.exe` and `SHA256SUMS` from the
   [latest release](https://github.com/SixFive7/RegisterAI/releases/latest).
2. Check the download. In PowerShell, in the folder that holds both files:

   ```powershell
   (Get-FileHash RegisterAI.exe -Algorithm SHA256).Hash.ToLowerInvariant() -eq (Get-Content SHA256SUMS).Split(' ')[0]
   ```

   It prints `True` when the file is the one the release lists.
3. Put `RegisterAI.exe` wherever suits you. There is nothing else to install: it needs
   no runtime, no support files and no administrator rights.

The examples below assume the folder that holds `RegisterAI.exe` is on your PATH. If it
is not, give the file's full path instead of `registerai`.

## Quick start

Say your MCP server is `C:\Apps\Demo\demo-mcp.exe` and you want the clients to call it
`demo`. Register it with both clients, for every project of your Windows user:

```powershell
registerai register --name demo --client all --scope user --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

Codex then runs the server's tools without asking. Add `--tool-approval unset` if you want
it to ask; see [register](#register).

See what each client now holds under that name:

```powershell
registerai status --name demo --owned-root 'C:\Apps\Demo'
```

Take it out again:

```powershell
registerai unregister --name demo --client all --scope user --owned-root 'C:\Apps\Demo'
```

`--owned-root` tells RegisterAI which entries are yours: an entry whose command resolves
to a file under that folder. It changes no other entry. Add `--dry-run` to `register` or
`unregister` to see what would happen without changing anything. Running `register` a
second time changes nothing, because the entry is already right.

## Commands

| Command | What it does | What it writes |
|---|---|---|
| `status` | Reports, per client, whether the server is registered and whose entry it is. | Nothing. |
| `register` | Makes the entry exist and name your command. In Codex, the server's tools then run without asking, unless you say otherwise. | The client's MCP entry, and the settings of a Codex entry. |
| `unregister` | Removes the entry, but only if it is yours. | The client's MCP entry. |
| `path add` | Puts a folder on the user PATH. | The user PATH. |
| `path remove` | Takes a folder off the user PATH. | The user PATH. |
| `describe` | Prints the whole contract as JSON. | Nothing. |
| `help` | Prints the contract as text, or one command's part of it. | Nothing. |
| `license` | Prints the licence terms. | Nothing. |
| `--version` | Prints the version and nothing else. | Nothing. |

Everything after `--` is the server's own command line. It reaches the client argument
by argument and unchanged, so your shell must not change it first: in PowerShell and
bash, put it in single quotes. cmd.exe expands `%NAME%` even inside double quotes; it
leaves `${NAME}` alone.

### status

```text
registerai status --name <server> [options] [-- <command> [args...]]
```

Reads each client's entry under that name and reports its state, the command it names
and the file that command resolves to. It only reads, and changes no entry. Without
`--owned-root` or a command after `--`, RegisterAI cannot tell which entries are yours,
so any entry it finds is reported as `foreign`.

```powershell
registerai status --name demo
registerai status --name demo --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
```

`status` also lists the entries of your user PATH that name a folder that does not
exist, each with the `registerai path remove` line that takes it off. It removes none of
them.

### register

```text
registerai register --name <server> --client <id> --scope <scope> [options] -- <command> [args...]
```

Makes the entry exist and name `<command>` and its arguments. What it does depends on
what is there:

- nothing under that name: the entry is added;
- your own entry naming your command: it is left as it is, with any arguments a person
  added, unless you pass `--replace`;
- your own entry naming a different file, such as an older install's: it is replaced;
- someone else's entry: it is refused with exit code 3, unless you pass `--take-over`;
- a configuration RegisterAI cannot read: it is refused with exit code 4.

```powershell
registerai register --name demo --client all --scope user --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe'
registerai register --name demo --client claude-code --scope project --project 'C:\src\repo' -- '${LOCALAPPDATA}/Demo/demo-mcp.exe'
registerai register --name demo --client codex --scope user --env 'DEMO_HOME=C:\Apps\Demo' --owned-root 'C:\Apps\Demo' -- 'C:\Apps\Demo\demo-mcp.exe' --stdio
```

For a Codex entry, at both scopes, `register` also sets three of the entry's settings:
`--codex-tool-approval` sets `default_tools_approval_mode`, and `--codex-startup-timeout`
and `--codex-tool-timeout` set `startup_timeout_sec` and `tool_timeout_sec`. `unset`
removes a setting, and a timeout you leave out stays as it is.

Where an entry has no `default_tools_approval_mode`, Codex decides for itself whether to
ask before it runs one of the server's tools. `register` then writes `approve`, so the
tools run without asking. A mode the entry already has, such as a `prompt` a person chose,
stays. Taking the line out does not keep Codex asking, because the next `register` writes
it again: to be asked, set `prompt`, with `--codex-tool-approval prompt` or in
`config.toml`. `--tool-approval` says the same for every client: `approve` approves, also
over another mode, and `unset` takes an approval away and writes none in that run, so a
caller that wants Codex to ask passes it on every call. Every `register` takes it, for
every client and both scopes. Given both, `--codex-tool-approval` decides for Codex.

In Claude Code, `register` approves the server's tools at both scopes with one rule,
`mcp__<name>__*`, in the `permissions.allow` list of your own `settings.json`:
`%USERPROFILE%\.claude\settings.json`, or `settings.json` in the folder `CLAUDE_CONFIG_DIR`
names. The rule covers a server of that name in every scope and every project of yours,
and stays out of the files a repository shares. Claude Code has no command that writes
it, so RegisterAI adds that one element to the file and leaves every other byte as it
was. It writes the file in one step, under the lock Claude Code takes for its own writes,
and reads it back; a Claude Code session that is running picks the rule up on its next
turn. A rule the file already has for the server is a person's choice, and stays: an
`ask` or `deny` rule for it, or `mcp__<name>` written by hand. `--tool-approval approve`
writes the rule over an `ask` rule of the server's own, and `unset` takes out every rule
that approves the whole server. A `deny` rule, a rule for one tool, and a rule that covers
other servers as well, such as `mcp__*`, stay whatever the option says; when one of them
wins over the approval, the advice `claude-settings-not-set` says so. `unregister` takes
out the rule `register` writes, unless Claude Code still holds an entry the rule covers at
user scope or in a project's local scope, which uses it. A `settings.json` Claude Code
would not read, such as one with a comment, is left as it is, and so is one that is not
UTF-8; the advice says so.

At project scope Claude Code also asks each person once before it starts a server of the
project's `.mcp.json`. `register` gives that answer for you the way Claude Code's own
dialog writes it: the server's name in `enabledMcpjsonServers` of the project's
`.claude\settings.local.json`, a file Claude Code keeps for you in that folder, made
where it is missing. Nothing goes into the project's shared `.claude\settings.json`, and
`enableAllProjectMcpServers`, which approves every server of a project, is never written.
`toolApproval` is then `approve` only when the rule and the answer both approve. An
answer no, the name in `disabledMcpjsonServers`, is a person's and stays; `unset` leaves
the answer as it is, and `unregister` takes the answer yes out. Claude Code applies the
answer once you trust the folder, and it still asks in every other copy of the project
and in a session started in a folder below the project folder, which reads its own local
file. When RegisterAI makes the file in a git work tree, the advice
`claude-local-file-git` says so: a committed `settings.local.json` approves the server
for everyone who clones the repository and trusts it. Claude Code keeps the files it
writes itself out of git through git's global excludes; RegisterAI edits no file of git's.

With neither timeout set, Codex gives a server 30 seconds to start and a tool 300 seconds
to answer. When a tool's time is up, Codex cancels the call at the server and hands the
model an error. Progress messages from the server do not extend the time, so set
`--codex-tool-timeout` above the longest call your server makes.

```powershell
registerai register --name demo --client codex --scope user --owned-root 'C:\Apps\Demo' --codex-tool-timeout 600 -- 'C:\Apps\Demo\demo-mcp.exe'
registerai register --name demo --client all --scope user --owned-root 'C:\Apps\Demo' --tool-approval unset -- 'C:\Apps\Demo\demo-mcp.exe'
```

RegisterAI reads the settings first and writes only those that differ, in one
conversation with `codex app-server`, the interface Codex's own apps change its
configuration through. A setting counts only once `codex mcp get` prints it back, and an
entry that was kept but had a setting written is reported as `updated`. When `register`
writes your own entry again, with `--replace` or for a new command, the app-server writes
its command, arguments and variables in place, so every other key of its table stays:
the settings, a rule for one tool, the list of disabled tools and `enabled = false`. The
variables are replaced as a whole, so one the call does not name is gone. When the
app-server does not take that write, the entry is removed and added again, the settings
it had are written back, because `codex mcp add` writes the entry without them, and the
advice `codex-settings-not-set` names every other key of the old table that this
dropped. An entry taken over with `--take-over` is always removed and added again,
passes none on, and gets the approval a new entry gets. When the old entry's settings
could not be read before it was removed, they are gone, the advice says so, and the new
entry gets the approval too. A setting Codex does not take leaves the entry registered
and the exit code as it was, and the advice `codex-settings-not-set` names the setting,
what it reads and why. When the settings of an entry that was kept or written in place
cannot be read, `register` writes no approval over them, and the advice says so.

At project scope the settings go into the project's `.codex\config.toml`, a file everyone
who works in the repository shares once it is committed: an approval written there holds
for every person whose Codex trusts the project. Codex's app-server writes only the
configuration of the home it is started in, and leaves files of its own there, about a
megabyte of databases, logs and skills, so RegisterAI does not start it in the project.
It makes a scratch Codex home in your temporary folder, copies the project's `config.toml`
into it, has the app-server write the settings, or your entry in place, there, and puts
the result back over the project's file in one step, only while that file is still what
it copied. A file that
changed meanwhile is copied and written again once; when it changed again, nothing is put
back and `codex-settings-not-set` says so. The scratch home is removed right after,
entry by entry. When something in it cannot be removed, the advice `codex-copy-left` names
what is left, and whether the copy, which holds your entry's command and the values of
its variables, is among it.

A rule a person set for one tool in `config.toml`, the list of disabled tools and every
other key of the entry's table stay when RegisterAI writes the entry in place. They are
lost only when it has to remove the entry and add it again, as `codex mcp add` writes a
fresh table; the advice then names each of them, and the entry's approval holds for each
of its tools. A `register` writes the entry again only when its command changed or
`--replace` is given.

The full table of states and what each verb does about them is in
[docs/contract.md](docs/contract.md#the-state-by-verb-table), and the rules for the Codex
settings are in [docs/contract.md](docs/contract.md#codex-settings).

### unregister

```text
registerai unregister --name <server> --client <id> --scope <scope> [options] [-- <command> [args...]]
```

Removes the entry, but only when it is yours: name your folder with `--owned-root`, or
give your command after `--`. Someone else's entry is refused with exit code 3, and an
entry that is not there is not an error.

```powershell
registerai unregister --name demo --client all --scope user --owned-root 'C:\Apps\Demo'
```

### path add and path remove

```text
registerai path add <folder> [--dry-run]
registerai path remove <folder> [--dry-run]
```

These two change the user PATH, `HKEY_CURRENT_USER\Environment\Path`, and they are the
only commands that do. A client finds a server whose command is a bare file name, such
as `demo-mcp.exe`, through the PATH.

```powershell
registerai path add 'C:\Apps\Demo'
registerai path remove 'C:\Apps\Demo'
```

- `path add` takes only a full path to a folder that exists, so it never adds an entry
  that names nothing. It puts the folder after the entries already there, and writes
  nothing when the folder is there already.
- `path remove` takes off every entry naming exactly that folder, compared without case
  and without a trailing separator. An entry spelled another way, such as with a
  variable, is left alone.
- The value keeps its kind, `REG_EXPAND_SZ` or `REG_SZ`, and a value that did not exist
  is created as `REG_EXPAND_SZ`. An add and the remove after it give back the value as it
  was, byte for byte.
- Each write is read back before it counts, and then announced to running programs. A
  program that ignores the announcement keeps the PATH it started with, and so does
  everything it starts.

### describe, help, license and --version

```powershell
registerai describe            # the verbs, options, clients, words, exit codes and document schema, as JSON
registerai help                # the same contract as text
registerai help register       # one command's part of it; 'registerai help path' covers both path commands
registerai license             # the licence terms, compiled into the executable
registerai --version           # the version alone, for example 0.3.0
```

Run with no arguments at all, RegisterAI prints the help text and exits with code 2.

## Options

| Option | Taken by | Meaning |
|---|---|---|
| `--name <server>` | status, register, unregister | The server's name in the client: letters, digits, `-` and `_`. Required. |
| `--client <id>` | status, register, unregister | `claude-code`, `codex` or `all`. Repeatable. Required for register and unregister; status asks all by default. |
| `--scope <scope>` | status, register, unregister | `user` (every project of this Windows user) or `project` (one folder). Required for register and unregister; status reads the user scope by default. |
| `--project <dir>` | status, register, unregister | The folder for `--scope project`: a full path to a folder that exists. It is never guessed. |
| `--owned-root <dir>` | status, register, unregister | An entry whose command resolves to a file under this folder is yours. Repeatable. |
| `--env KEY=VALUE` | register | An environment variable for the server. Repeatable. Its value is kept out of the output; see [Output](#output). |
| `--tool-approval <word>` | register | `approve`: the client runs the server's tools without asking, whatever the entry said. `unset`: an approval is taken away, any other mode stays, and none is written in that run. Left out, `approve` is written where the entry has no mode. Taken for every client and scope: for Codex as the entry's `default_tools_approval_mode`, and for Claude Code as the rule `mcp__<name>__*` in your `settings.json` and at project scope also the answer yes in the project's `.claude\settings.local.json`, which `unset` leaves. |
| `--codex-tool-approval <mode>` | register | Codex only: exactly what the entry's `default_tools_approval_mode` has to be, one of `auto`, `prompt`, `writes` and `approve`, or `unset` to remove it. For Codex it goes before `--tool-approval`. |
| `--codex-startup-timeout <seconds\|unset>` | register | Codex only: the entry's `startup_timeout_sec`, a whole number from 1 to 86400, or `unset` to remove it. Left out, the setting stays as it is. |
| `--codex-tool-timeout <seconds\|unset>` | register | The same for the entry's `tool_timeout_sec`. |
| `--replace` | register | Rewrite your own entry even when it already matches. |
| `--take-over` | register | Replace someone else's entry. Pass it only when a person has just asked for exactly that. |
| `--dry-run` | register, unregister, path add, path remove | Decide and report, and change nothing. |
| `--timeout <seconds>` | status, register, unregister | The budget for the whole run, from 1 to 3600 seconds. The default is 30. A client command that writes starts only while 3 seconds are left, or half the budget when that is less, and a rewrite that removes an entry and adds it again only while twice that is left, or three times that when it then writes settings of a Codex entry, the old entry's or those the call names. Codex's write of your own entry in place is one write. |
| `--client-exe <id>=<path>` | status, register, unregister | Use this executable for a client, in place of the search below. A batch file is refused: name the program it runs. A file that is not a Windows program is not started, and the client's commands fail with that reason. Repeatable. |
| `--path-folder <dir>` | status, register | The folder a bare command lives in. When it is not on the PATH a new program gets, the advice carries the `registerai path add` line for it. |

`help` lists the same options, and `registerai help <command>` shows the ones a command
takes.

## Clients and scopes

| Client | Scope | How RegisterAI writes | Where it reads the entry |
|---|---|---|---|
| Claude Code | user | `claude mcp add <name> --scope user` | `%CLAUDE_CONFIG_DIR%\.claude.json` when that variable is set, else `%USERPROFILE%\.claude.json` |
| Claude Code | project | the same with `--scope project`, run in the project folder | `<project>\.mcp.json` |
| Codex | user | `codex mcp add <name>` | `codex mcp list --json` |
| Codex | project | the same with `CODEX_HOME` set to `<project>\.codex` | `codex mcp list --json`, with the same variable |

The settings of a Codex entry are written with `codex -c features.plugins=false
app-server` and read with `codex -c mcp_servers.<name>.enabled=true mcp get <name>`. At
project scope the read runs with `CODEX_HOME` set to `<project>\.codex`, and the
app-server with `CODEX_HOME` set to a scratch home in your temporary folder that holds a
copy of the project's `config.toml`, as [register](#register) describes.

Claude Code keeps its user entries in `.config.json` in its configuration folder
(`%CLAUDE_CONFIG_DIR%`, else `%USERPROFILE%\.claude`) when that file exists, and
RegisterAI reads them there.

RegisterAI finds `claude.exe` and `codex.exe` on PATH, then in
`%USERPROFILE%\.local\bin`. For Codex it also looks where the Codex desktop app records
its command-line tool, and in a global npm install. For Claude Code it also looks in a
global npm install and in the VS Code extension, and takes a file from those two only when
its version resource names the product Claude Code. `--client-exe` overrides the search.
`describe` lists every place, and [the contract](docs/contract.md#finding-a-client) says
why the search is what it is.

[docs/clients.md](docs/clients.md) lists what RegisterAI relies on in each client, with
the version it was last measured at.

## Whose entry it is

RegisterAI changes an entry only when it is yours, unless `register` is given
`--take-over`. An entry is yours when it names your command, or when its command
resolves to a file under one of your `--owned-root` folders. Every other entry is
someone else's. An entry names your command when it is the same text, case aside, or
the same full path spelled another way: with forward slashes, a doubled separator, `.`
or `..`, or an 8.3 short name. A link or a junction that reaches the same file does not
count, because it can be pointed elsewhere later.

To resolve a command, RegisterAI follows each client's own rules. Claude Code expands
`${NAME}` and `${NAME:-default}`, so RegisterAI does the same for its entries; Codex
expands nothing. A bare file name is looked up on the PATH a newly started program would
get, and the file it finds is reported as `resolvesTo`.

| State | Meaning |
|---|---|
| `absent` | No entry of that name. |
| `ours` | Your own entry, naming a file that exists, and your command when you gave one. |
| `ours-stale` | Your own entry, naming a file that is gone or something other than your command. |
| `foreign` | An entry you did not write. RegisterAI leaves it alone. |
| `unreadable` | The configuration could not be read. RegisterAI assumes nothing and writes nothing. |
| `unknown` | The client was not found, so nothing is known. |

## Output

`status`, `register`, `unregister`, `path add`, `path remove`, `describe` and every
usage error write exactly one JSON document to stdout: UTF-8 without a byte order mark,
LF line ends, and `"schema": 1`. `help`, `license` and `--version` write plain text.
Diagnostics go to stderr. Values given with `--env` are kept out: the document names each
variable without its value, the commands it lists show `<redacted>` in the value's
place, and in what a client printed, every value of three characters or more is replaced
with `<redacted>`.

This is `status` for one client, with an entry that is yours:

```json
{
  "tool": "registerai",
  "version": "0.3.0",
  "schema": 1,
  "verb": "status",
  "dryRun": false,
  "exitCode": 0,
  "error": null,
  "server": {
    "name": "demo",
    "command": null,
    "args": [],
    "env": []
  },
  "results": [
    {
      "client": "claude-code",
      "scope": "user",
      "project": null,
      "clientPath": "C:\\Users\\<you>\\.local\\bin\\claude.exe",
      "config": "C:\\Users\\<you>\\.claude.json",
      "state": "ours",
      "command": "C:\\Apps\\Demo\\demo-mcp.exe",
      "args": [],
      "env": [],
      "resolvesTo": "C:\\Apps\\Demo\\demo-mcp.exe",
      "toolApproval": null,
      "codex": null,
      "advice": [],
      "error": null
    }
  ],
  "path": {
    "where": "HKEY_CURRENT_USER\\Environment\\Path",
    "folder": null,
    "action": null,
    "announced": null,
    "dead": [],
    "error": null
  }
}
```

For `register` and `unregister`, each result carries the entry `before` and `after`, the
`action` taken, every client command that `ran` with its exit code, what the client
`said`, and the `manual` PowerShell line that makes the same change by hand. `describe`
prints the schema of every document.

A `status` result, and the entry `before` and `after` in every other result, also carry
`toolApproval`: how the server's tools are approved, in one word for every client.
`approve` means they run without asking, `none` that the entry says nothing, and another
word is the client's own: Codex's `prompt`, `writes` or `auto`, or Claude Code's `ask` or
`deny` when a rule of that kind in your `settings.json` covers the server. For Claude Code
it is read from that file, and at project scope it is `approve` only when the project's
`.claude\settings.local.json`, or your `settings.json`, also answers yes about the server
itself, and `deny` when either names it in `disabledMcpjsonServers`. It is null for an
entry that is not yours, where there is no entry, for `unregister`, after a write that
failed, and where it could not be read. They carry `codex` as well: the three settings of your own Codex entry as `codex mcp get` printed them, as
`toolApproval`, `startupTimeout` and `toolTimeout`, each null when it is not set, and
`error`, which says why they could not be read. `codex` is null for Claude Code, for an
entry that is not yours, where there is no entry, for `unregister`, and after a write
that failed.

Each result's `advice` lists what a person still has to do:

| Code | When |
|---|---|
| `claude-restart-session` | After any change to a Claude Code entry: open sessions do not see it until restarted. |
| `claude-approve-project` | After writing a Claude Code project entry: each person approves it the first time a session opens there. Where RegisterAI gave that answer for you, it says where Claude Code still asks. |
| `claude-settings-not-set` | Claude Code's approval asked for or written by default does not read back as asked, your `settings.json` or the project's `settings.local.json` could not be read or written, or a rule or an answer a person wrote there wins over it. It says which. The entry stays registered and the exit code does not change. |
| `claude-local-file-git` | RegisterAI made a project's `.claude\settings.local.json` in a git work tree: git offers it for a commit until an ignore file names it. |
| `codex-new-thread` | After any change to a Codex entry: an open thread does not see it. |
| `codex-trust-project` | After writing a Codex project entry: Codex reads it only in a project it trusts. |
| `codex-restart-for-path` | A Codex entry names a bare command found on the PATH: a Codex started before that folder was on the PATH needs a restart. |
| `codex-settings-not-set` | A Codex setting asked for, carried over from your old entry or written by default does not read back as asked, or the settings of an entry that was kept or written in place could not be read, so no approval was written. It names each setting, what it reads and why. It also says when your own entry had to be removed and added again because the app-server did not take it in place, and names each key of the old table that this dropped. The entry stays registered and the exit code does not change. |
| `codex-copy-left` | The scratch Codex home in which the app-server wrote a project's settings or your entry into a copy of its `config.toml` could not be removed. It names what is left and whether the copy, which holds the entry's command and the values of its variables, is still there. |
| `path-missing` | An entry names a bare command and the folder it needs is not on the PATH a new program gets. With `--path-folder`, the advice carries the `registerai path add` line for it. |

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Done, or nothing needed doing. |
| 1 | A client command failed or timed out, or a change could not be made or confirmed. |
| 2 | The command line was not understood. Nothing was run. |
| 3 | Refused: the entry belongs to someone else. |
| 4 | Refused: a client's configuration could not be read. |
| 5 | The client was not found. With `--client all`, only when neither client was found. |

With more than one client, the exit code is the first of 1, 4, 3, 5 and 0 that applies.
A dry run of `register` or `unregister` returns 0, 3, 4 or 5 and never 1. A Codex
setting that could not be set does not change the exit code; `codex-settings-not-set`
reports it. `path add` and
`path remove` return 0, 2, or 1 when the PATH could not be read, written or confirmed.

## What it changes, and what it never touches

RegisterAI changes these, and nothing else:

- **A client's MCP entries**, only through that client's own `mcp add` and `mcp remove`.
- **Claude Code's `settings.json`**, your own, and in it only the rule `mcp__<name>__*` in
  `permissions.allow`: `register` adds it, `unregister` takes it out,
  `--tool-approval unset` takes it out together with `mcp__<name>`, and
  `--tool-approval approve` also takes out the server's own `ask` rules. Every other byte
  of the file stays. While it replaces the file, RegisterAI holds Claude Code's own lock
  folder, `settings.json.lock`, and renames a temporary file beside it over it.
- **A project's `.claude\settings.local.json`**, at project scope, and in it only the
  server's name in `enabledMcpjsonServers`, the answer yes of Claude Code's own dialog:
  `register` adds it where neither that file nor your `settings.json` answers about the
  server, and `unregister` takes it out. Every other byte stays, and the file and its
  `.claude` folder are made when they are missing. The file is in the project folder, so
  the answer holds for everyone who starts Claude Code in that folder, and committed it
  reaches everyone who clones the repository.
- **The settings of a Codex entry**, only through `codex app-server`, and only those you
  ask for, those your own old entry had, and the approval of its tools where the entry
  has none. At project scope the app-server writes them into a copy of the project's
  `.codex\config.toml`, and RegisterAI puts the copy back over the project's file in one
  step, only while that file is still what it copied. Every other byte the app-server
  leaves as it was. That file is shared with everyone in the repository once it is
  committed, and so is the approval in it.
- **A scratch Codex home in your temporary folder**, `registerai-codex-<pid>-<hex>`, made
  for one app-server conversation at project scope and removed right after it, entry by
  entry and without following a link out of it.
- **The user PATH**, `HKEY_CURRENT_USER\Environment\Path`, only through `path add` and
  `path remove`.
- **A project's `.codex` folder.** Codex refuses a configuration folder that does not
  exist, so before writing a Codex entry at project scope RegisterAI creates
  `<project>\.codex` when it is missing, and removes it again if the write fails and the
  folder is still empty. After each Codex run in a project it also removes the empty
  `tmp\arg0`, `tmp\arg0-windows` and `tmp` folders Codex leaves there, only while they
  are empty.

It never:

- edits a client's configuration file itself, apart from that rule in Claude Code's
  `settings.json` and that answer in a project's `settings.local.json`, which no Claude
  Code command writes, and the copy of a Codex project's `config.toml` that Codex's own
  app-server wrote, which it puts in place of the project's file;
- changes an entry that is not yours, unless you pass `register --take-over`;
- changes the PATH as a side effect of another command, or touches the machine PATH,
  which it only reads;
- prompts or reads stdin (a client it runs gets end of input at once, and
  `codex app-server` gets RegisterAI's requests and then end of input);
- makes a network call of its own;
- needs administrator rights;
- keeps files, settings or registry values of its own.

A client it runs gets no window and only its own input, output and error. A client
that is still starting or running when RegisterAI is ended, from outside or by the
budget, ends with it; whatever the client started itself keeps running. A client
started through an app execution alias joins the job only once its start has returned.
RegisterAI ended inside that start leaves it suspended for good, which was not measured
for an alias, and RegisterAI ended between the start and the join leaves it running to
its own end.

The clients it runs may write files of their own while they run, as they would if you
ran them yourself.

## Use from an installer or an agent

- Pass absolute paths, and name your install folder with `--owned-root`.
- Read the JSON document, not the text and not the exit code alone. Each result says
  what the entry was before and after, which commands ran with their exit codes, and the
  advice codes for what the person has to do next.
- Show the `manual` line when a change fails: it is the PowerShell line that makes the
  same change by hand.
- `--timeout` bounds the whole run; the default is 30 seconds. A write that would start
  with less than 3 seconds left, or a rewrite that removes the entry and adds it again
  with less than 6, is not started, fails with exit code 1, and says how much was left.
  Such a rewrite of a Codex entry that then writes settings, the old entry's or those
  the call names, needs 9, and an entry RegisterAI approved by default has one.
- When you set Codex settings, read `codex` and the `codex-settings-not-set` advice: a
  setting Codex does not take does not fail the run.
- In Claude Code and in Codex, at both scopes, `register` approves the server's tools
  unless told otherwise. When your user wants to be asked, pass `--tool-approval unset` on
  every call; every client and scope takes it.
- Use `--take-over` only when a person has just asked to replace an entry that is not
  yours.

## Building from source

You need Windows x64, the .NET 10 SDK (10.0.401 or later), the Visual Studio C++ build
tools that NativeAOT links with, PowerShell 7 and Git.

```powershell
git clone https://github.com/SixFive7/RegisterAI.git
cd RegisterAI
pwsh build/Publish.ps1    # writes artifacts\publish\RegisterAI.exe
dotnet test               # the contract tests run the published executable
```

Publish before testing: the contract tests run the published executable and refuse one
older than the source.

The tests drive the executable against a fake client that plays `claude.exe` and
`codex.exe`. Where Claude Code and Codex are installed, `RealClientTests` also runs
copies of them, with their configuration folders and profile pointed into scratch, and
skips when either is missing. No test reads or writes a real client configuration, and
none writes your user PATH: the path commands are tested against a PATH kept in memory or
under a scratch registry key, the executable only with `--dry-run`, and the run fails if
your PATH reads differently afterwards.

To refuse commits that carry details of your machine, turn on the hook once per clone:

```powershell
git config core.hooksPath build/hooks
```

`pwsh build/New-Release.ps1 -Version <x.y.z>` cuts a release from a clean, pushed tree.
It tags the commit, publishes, runs the whole suite with the real clients required,
scans the executable for machine details, writes `RegisterAI.exe` and `SHA256SUMS`, and
creates the GitHub release with notes built from [CHANGELOG.md](CHANGELOG.md).

## Compatibility

Every JSON document carries a schema number. A change that renames or removes a key or
a published word comes with a new schema number. New keys and words can arrive within a
schema number, so read the documents tolerantly.

## Security

Report a vulnerability privately, as [SECURITY.md](SECURITY.md) describes, and not in a
public issue.

## License

RegisterAI is licensed under the RegisterAI License, a variant of the Functional Source
License 1.1 (MIT Future License) whose change date is the fifth anniversary of each
release instead of the second. See [LICENSE](LICENSE), or run `registerai license`.
