# The clients, as measured

What RegisterAI relies on in each client, with the version it was measured at. Every
fact here is held by a test in `RealClientTests`, which runs this machine's own clients,
copied into scratch, with `CLAUDE_CONFIG_DIR`, `CODEX_HOME`, `USERPROFILE` and `HOME`
pointed into scratch. To re-establish all of it, publish and run the suite; to see one
fact, run its test.

Measured 2026-10-04 at Claude Code 2.1.289 and codex-cli 0.159.0-alpha.12.1, on
Windows 11 x64.

## Claude Code

| Fact | Test |
|---|---|
| `mcp add <name> --scope user --env K=V -- <command> <args>` exits 0 and stores the command, the arguments and the variable exactly as given | `TheRealClientsRegisterReadBackAndRemove(user)` |
| The same with `--scope project`, run in the project folder, writes `<project>\.mcp.json` | `TheRealClientsRegisterReadBackAndRemove(project)` |
| A duplicate add exits 1 with `already exists in user config` | `TheRealClientsSpeakTheDialectTheFakeModels` |
| Removing nothing exits 1 with `No MCP server named "<name>" in user scope`, and at project scope with `... in .mcp.json` | `TheRealClientsSpeakTheDialectTheFakeModels` |
| `${LOCALAPPDATA}` in a command is stored as written at both scopes | `AVariableIsStoredVerbatimAtBothScopes` |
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
| With `CODEX_HOME` set to `<project>\.codex`, add, list and remove act on that folder's `config.toml` | `TheRealClientsRegisterReadBackAndRemove(project)` |
| A run leaves empty `tmp\arg0` folders in its home; RegisterAI removes them from a project, and only while they are empty | `TheRealClientsRegisterReadBackAndRemove(project)` |
| `${LOCALAPPDATA}` in a command is stored as written | `AVariableIsStoredVerbatimAtBothScopes` |

`mcp list --json` prints environment values. RegisterAI keeps only the names.

That Codex does not expand a variable when it starts a server is not held by a test
here. It was measured on 2026-09-24 at codex-cli 0.155.0-alpha.9.2: a command written
with `${LOCALAPPDATA}`, `$LOCALAPPDATA`, `%LOCALAPPDATA%` or `~` started nothing in 48
attempts. RegisterAI's ownership rule follows it: Codex commands are compared as
written.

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
| The published executable sets, changes, carries over and clears the settings, starts no app-server when they read as asked, and leaves only `config.toml` in a project's `.codex` folder | `ThePublishedRegisterSetsTheCodexSettingsOnTheRealCodex` |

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
- Seen in the same homes: a run leaves an empty `tmp\arg0-windows` folder where
  0.159 left `tmp\arg0`. RegisterAI removes both from a project, only while empty.
- Read in Codex's source, not run: the `plugins` feature is there, stable and on by
  default, at rust-v0.123.0, rust-v0.166.0-alpha.6 and rust-v0.178.0-alpha.5. At
  rust-v0.103.0 there is neither that feature nor `default_tools_approval_mode`, and the
  server table does not refuse a key it does not know. The fake client plays such a
  Codex, and one whose app-server is missing, lacks `config/value/write`, never answers,
  crashes, or writes a line that is not JSON before its answers.
