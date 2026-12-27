# Documentation

New here? The [quick start](../README.md#quick-start) takes a few minutes. After that:

| You want to | Read |
|---|---|
| Register, change and remove servers by hand | [Guide](guide.md) |
| Ship a server with an installer | [For installers](installers.md) |
| Find out why something did not work | [Troubleshooting](troubleshooting.md) |
| Look up a command or an option | [Commands and options](reference/commands.md) |
| Read the JSON, the advice or an exit code | [Output](reference/output.md) |
| Know what is changed, and what never | [Rules](reference/rules.md) and [Security](../SECURITY.md) |
| Know more about one harness | [Supported harnesses](harnesses/README.md) |
| Work on RegisterAI | [Contributing](../CONTRIBUTING.md), [How it works](how-it-works.md) and [Adding a harness](adding-a-harness.md) |

## Words these pages use

| Word | Meaning |
|---|---|
| harness | The program in which a person works with an AI model, and which calls the tools of MCP servers |
| MCP | The Model Context Protocol, the language that a harness and a server speak |
| server | A local MCP server: a program on this PC that a harness starts and that offers tools |
| entry | What a harness has stored about one server, under one name |
| approval | The harness runs the server's tools without asking first |
| session | One conversation in a harness. Some harnesses call it a thread |

The examples use a server `demo` in `C:\Apps\Demo`, which does not exist. They write `registerai` for the
program, which works when its folder is on your PATH. Otherwise write `.\RegisterAI.exe` in its folder, or
its full path.
