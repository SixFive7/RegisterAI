# Supported harnesses

| Harness | Id | Newest version tried |
|---|---|---|
| [**Claude Code**](claude-code.md) | `claude-code` | 2.1.358, on 2026-12-26 |
| [**Codex**](codex.md) | `codex` | codex-cli 0.180.0-alpha.5.1, on 2026-12-25 |
| [**DeepSeek Harness**](deepseek-harness.md), a preview | `deepseek-harness` | 0.4.0-rc.1, on 2026-12-27 |

Every command works on all of them, and with a later version also on those it adds. You need the id only for
`--harness`, `--except-harness` and `--harness-exe`, which are seldom needed.

## Side by side

| | Claude Code | Codex | DeepSeek Harness |
|---|---|---|---|
| The entry is written with | `claude mcp add` and `claude mcp remove` | `codex mcp add`, `codex mcp remove` and `codex app-server` | One line that RegisterAI writes |
| The entry is in | `%USERPROFILE%\.claude.json` | `%USERPROFILE%\.codex\config.toml` | `%USERPROFILE%\.dsh\cordis.patch.yml` |
| A variable that moves it | `CLAUDE_CONFIG_DIR` | `CODEX_HOME` | `DSH_HOME` |
| Files RegisterAI writes itself | `settings.json`, one rule in it | None | `cordis.patch.yml`, one line in it |
| Replaces variables in a command | Yes: `${NAME}` and `${NAME:-default}` | No | No |
| The approval is | One rule in the user's `settings.json` | A key of the entry | None: it runs tools without asking |
| Own words for `--tool-approval` | None | `auto`, `prompt`, `writes` | None |
| `--startup-timeout`, `--tool-timeout` | No | Yes | Yes |
| Says when an entry is switched off | No: it keeps that per project | Yes | Yes |
| A change is seen by | A new session; the approval after your next message in an open one | A new thread | A new session at the latest |

Every page has the same ten headings in the same order, so an answer is in the same place in each.
[Adding a harness](../adding-a-harness.md#5-write-its-page) lists them.
