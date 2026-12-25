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

- A client's MCP entries, only through that client's own `mcp add` and `mcp remove`,
  and the caller's own Codex entry when it is written again, through `codex app-server`,
  which writes its `command`, `args` and `env` in place in one `config/batchWrite` and
  leaves every other key of it as it was. The values of its variables reach the
  app-server through its standard input, where `codex mcp add` takes them on its command
  line.
- Three settings of a Codex entry, `default_tools_approval_mode`,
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
  and a rule that covers other servers as well stay. Every other key and value stays too, in
  the format Claude Code gives the file itself.
  The rule names the server, not its program: it holds for a server of that name in every
  project of that person, one a project's `.mcp.json` defines included.
  In an interactive session Claude Code asks each person once whether to use a project's
  server; a `claude -p` run starts a project's servers without that question, as Claude
  Code's documentation says and as measured on 2026-12-21 at Claude Code 2.1.353, so
  there the rule alone decides whether a tool asks.

For rules that win over that approval it reads, and never writes, an organisation's Claude
Code settings on this PC and the two Claude Code settings files of each project Claude Code
lists. A result names the project folders where such a rule covers the server.

It writes nothing in the registry; it reads the PATH a new program gets and an
organisation's Claude Code settings, and nothing else there. It makes no network call of its own and needs no administrator rights. The
executable is not signed, so check it against the release's `SHA256SUMS` before running
it, as the [README](README.md#install) shows.
