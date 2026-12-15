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
and 8.3 short names are set aside. A needless rewrite is not harmless, because
`codex mcp add` writes a fresh table and drops every setting a person added to the old
one. A link or a junction that reaches the same file today is not the same path: it can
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

## Confirming a write

Every write is followed by the same read that preceded it. A register counts only
when the entry reads back with the command, arguments and environment names asked
for; an unregister only when the entry reads back absent. Otherwise the action is
`failed` and the exit code is 1, whatever the client's own exit code was.

## Codex settings

`register` sets three keys of a Codex entry's table: `default_tools_approval_mode` with
`--codex-tool-approval`, `startup_timeout_sec` with `--codex-startup-timeout` and
`tool_timeout_sec` with `--codex-tool-timeout`. An option that is not given leaves its
key alone, and `unset` removes the key. `CodexSettingsTests` holds these rules against
the client model, and `RealClientTests` runs the real Codex through them.

- **Written through Codex's own interface.** Codex has no `mcp` command for these keys,
  and RegisterAI never edits `config.toml`, so it writes them the way Codex's own apps
  do: `config/value/write` requests to `codex app-server` over its standard input and
  output. Each request is answered before the next is sent, and every answer arrives
  before the input ends, because the app-server stops taking requests when its input
  ends. All of a run's writes go to one app-server. A write of `startup_timeout_sec`
  also removes `startup_timeout_ms`, the older key Codex reads in its place.
- **Plugins switched off for that app-server.** It is started as
  `codex -c features.plugins=false app-server`. Otherwise the app-server syncs Codex's
  curated plugins at its start with `git ls-remote`, RegisterAI ends the app-server's
  input a moment later, the app-server exits, and the git stays behind holding the
  handles it inherited, RegisterAI's own output among them, so a program that reads
  RegisterAI's output to its end waits for that git. The override is a layer of that one
  process and is not written to `config.toml`.
- **Read back before it counts.** The read is the text that
  `codex -c mcp_servers.<name>.enabled=true mcp get <name>` prints. It is the one read
  that shows all three keys without starting an app-server, which keeps `status` a read:
  `mcp list --json` and `mcp get --json` print the two timeouts and not the approval
  mode. The `enabled=true` override makes a disabled entry print its settings, and is not
  written anywhere.
- **Written only on a difference.** The settings are read first, and only those that
  differ are written. When every setting reads as asked, no app-server is started.
  Seconds are compared as numbers, so `60` and `60.0` are the same.
- **Carried over from the caller's own entry.** `codex mcp add` writes a fresh table, so
  a rewrite of the caller's own entry writes back every setting the old one had that the
  caller did not name. A foreign entry taken over passes nothing on: its settings were
  somebody else's, and an approval mode is a grant this caller was never given. When the
  old entry's settings could not be read, the advice says they are gone.
- **User scope only.** At `--scope project` the options are a usage error, because the
  app-server keeps state files in the home it runs with, and at project scope that home
  is the project's own `.codex` folder. A setting carried over at project scope is
  reported and not written.
- **A setting that does not take is reported, not failed.** The entry is added, kept or
  replaced as the table above says, and the action and the exit code are the entry's. A
  setting that does not read back as asked gets the advice `codex-settings-not-set`,
  which names the key, what was asked, what it reads and why: Codex refused the write,
  the app-server could not be started or stopped answering, the read failed, a layer
  above the user configuration overrides the key, or Codex took the write and does not
  print it back, which is how a Codex that does not know the key answers.

## Advice

| Code | When |
|---|---|
| `claude-restart-session` | After any change to a Claude Code entry. |
| `claude-approve-project` | After writing a Claude Code project entry. |
| `codex-new-thread` | After any change to a Codex entry. |
| `codex-trust-project` | After writing a Codex project entry. |
| `codex-restart-for-path` | A Codex entry names a bare command that the new-program PATH finds. |
| `codex-settings-not-set` | A Codex setting asked for or carried over does not read back as asked; it names each one, what it reads and why. |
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
