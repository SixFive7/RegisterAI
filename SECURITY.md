# Security

## Reporting a vulnerability

Use GitHub's private vulnerability reporting: on this repository's **Security** tab,
choose **Report a vulnerability**. Do not open a public issue for it.

Say which release you ran (`registerai --version`), the command line, and what
happened. The JSON document a run writes helps; it names the `--env` variables and
leaves their values out.

## Supported versions

Fixes ship in a new release. Only the newest release receives them.

## What RegisterAI can change

- A client's MCP entries, only through that client's own `mcp add` and `mcp remove`.
- Three settings of a Codex entry at user scope, `default_tools_approval_mode`,
  `startup_timeout_sec` and `tool_timeout_sec`, only through `codex app-server`, and
  only those asked for or carried over from the caller's own old entry, and the approval.
  A register that does not say otherwise writes `default_tools_approval_mode = "approve"`
  where the entry has no approval mode, which lets Codex run the server's tools without
  asking; a mode the entry has stays, and `--tool-approval unset` writes none. A foreign
  entry taken over passes none of its settings on.
- The user PATH, `HKEY_CURRENT_USER\Environment\Path`, only through `path add` and
  `path remove`.
- A project's `.codex` folder. Before writing a Codex entry at project scope, RegisterAI
  creates it when it is missing, and removes it again when the write fails and the
  folder is still empty.
- The empty `tmp\arg0`, `tmp\arg0-windows` and `tmp` folders a Codex run leaves in a
  project's `.codex` folder, and only while they are empty.

It makes no network call of its own and needs no administrator rights. The executable
is not signed, so check it against the release's `SHA256SUMS` before running it, as
the [README](README.md#install) shows.
