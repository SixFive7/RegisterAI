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
- In the user's own Claude Code `settings.json`, the rule `mcp__<name>__*` in
  `permissions.allow`, which lets Claude Code run every tool of a server of that name
  without asking. `register` adds it where the file says nothing about the server,
  `--tool-approval approve` adds it over the server's own `ask` rules, and
  `--tool-approval unset` and `unregister` take it out. A `deny` rule, a rule for one tool
  and a rule that covers other servers as well stay. No other byte of the file changes.
  The rule names the server, not its program: it holds for a server of that name in every
  scope and every project of that person, one a project's `.mcp.json` defines included.
  In an interactive session Claude Code asks each person once whether to use a project's
  server; a `claude -p` run starts a project's servers without that question, as Claude
  Code's documentation says and as measured on 2026-12-21 at Claude Code 2.1.353, so
  there the rule alone decides whether a tool asks.
- At project scope, in the project's `.claude\settings.local.json`, the server's name in
  `enabledMcpjsonServers`, which is the answer yes Claude Code's dialog asks each person
  for before it starts a server of the project's `.mcp.json`. `register` adds it where
  neither that file nor the user's `settings.json` answers about the server, and
  `unregister` takes it out; an answer no in `disabledMcpjsonServers` stays, and
  `enableAllProjectMcpServers` is never written. No other byte of the file changes, and
  the file and its `.claude` folder are made when they are missing. The answer holds in
  that folder for everyone who starts Claude Code there once the folder is trusted, and
  it names the server, not its program, as the dialog's own answer does: when the
  folder's `.mcp.json` later names another program under that name, Claude Code starts it
  without asking, as read in its program text of 2.1.289. Committed to a repository, the
  file approves the server for everyone who clones it and trusts the folder, so in a git
  work tree the advice names a file RegisterAI made there.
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
