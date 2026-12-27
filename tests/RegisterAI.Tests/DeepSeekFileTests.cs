// SPDX-FileCopyrightText: 2026 Jori Huisman
// SPDX-License-Identifier: LicenseRef-RegisterAI-FSL-1.1-MIT-5yr

using System.Text;
using System.Text.Json.Nodes;
using RegisterAI.Harnesses.DeepSeek;

namespace RegisterAI.Tests;

/// <summary>RegisterAI's own line in cordis.patch.yml. Every other byte of that file stays as it was.</summary>
internal sealed class DeepSeekFileTests
{
    private const string Line = """- {"insert":[{"id":"mcp-server-demo","name":"@deepseek-ai/dsh-mcp-client","config":{"serverName":"demo","transport":"stdio","command":"C:\\Apps\\Demo\\demo-mcp.exe","args":["--stdio"],"env":{"DEMO_HOME":"C:\\Apps\\Demo"}}}]}""";
    private const string Long = """--a-long-argument with blanks in it x C:\\Apps\\Demo\\ and more --\\\\Apps\\\\ words after that blank C:\\Apps\\Demo\\a\\very\\long\\path\\without\\a\\blank\\in\\it""";
    private const string Key = """-----BEGIN-----\nMIIBOgIBAAJBAKj34GkxFhD90vcNLYLInFEX6Ppy1tPf9Cnzj4p4WGeK \n\n  indented\n-----END-----\n""";

    /// <summary>How the harness's own library breaks Line, with Long, Key, a time limit and a switch in it, seen on 2026-12-26 at 0.3.0-rc.4. A % is the one blank at the end of a line.</summary>
    private const string Broken = """
        - {
            "insert":
              [
                {
                    "id": "mcp-server-demo",
                    "name": "@deepseek-ai/dsh-mcp-client",
                    "config":
                      {
                        "serverName": "demo",
                        "transport": "stdio",
                        "command": "C:\\Apps\\Demo\\demo-mcp.exe",
                        "args":
                          [
                            "--stdio",
                            "--a-long-argument with blanks in it x C:\\Apps\\Demo\\
                              and more --\\\\Apps\\\\ words after that blank
                              C:\\Apps\\Demo\\a\\very\\long\\path\\without\\a\\blank\\in\
                              \\it"
                          ],
                        "env":
                          {
                            "KEY": "-----BEGIN-----

                              MIIBOgIBAAJBAKj34GkxFhD90vcNLYLInFEX6Ppy1tPf9Cnzj4p4WGeK\%


                              \  indented

                              -----END-----\n",
                            "DEMO_HOME": "C:\\Apps\\Demo"
                          },
                        "toolCallTimeoutMs": 600000
                      },
                    "disabled": true
                  }
              ]
          }
        """;

    private static readonly Request Demo = new() { Verb = Verb.Register, Name = "demo", Command = @"C:\Apps\Demo\demo-mcp.exe", Arguments = ["--stdio"], Environment = [KeyValuePair.Create("DEMO_HOME", @"C:\Apps\Demo")] };

    /// <summary>
    /// A file that is empty stops the harness, so [] is written when no row is left. In these texts @ is RegisterAI's line and
    /// ~ is a carriage return.
    /// </summary>
    [Test]
    [Arguments(null, "@\n", "[]\n")]
    [Arguments("", "@\n", "[]\n")]
    [Arguments("[]\n", "@\n", "[]\n")]
    [Arguments("[]", "@\n", "[]\n")]
    [Arguments("# mine\n\n[]\n# end\n", "# mine\n\n@\n# end\n", "# mine\n\n[]\n# end\n")]
    [Arguments("# mine\n", "# mine\n@\n", "# mine\n[]\n")]
    [Arguments("---\n- id: a # why\n  disabled: true\n# end\n", "---\n- id: a # why\n  disabled: true\n# end\n@\n", "---\n- id: a # why\n  disabled: true\n# end\n")]
    [Arguments("- id: a", "- id: a\n@\n", "- id: a\n")]
    [Arguments("  - id: a\n", "  - id: a\n  @\n", "  - id: a\n")]
    [Arguments("# x~\n- id: a~\n", "# x~\n- id: a~\n@~\n", "# x~\n- id: a~\n")]
    [Arguments("-\n  id: a\n", "-\n  id: a\n@\n", "-\n  id: a\n")]
    public async Task TheLineGoesInAndOutAndTheRestStays(string? before, string with, string without)
    {
        var added = DeepSeekFile.Edit(before is null ? null : Bytes(before), "demo", Written);
        var again = DeepSeekFile.Edit(added.Bytes, "demo", Written);
        var removed = DeepSeekFile.Edit(added.Bytes, "demo", _ => null);

        await Assert.That(Shown(added)).IsEqualTo(with.Replace("@", Line, StringComparison.Ordinal));
        await Assert.That(again).IsEqualTo(Planned.Unchanged);
        await Assert.That(Shown(removed)).IsEqualTo(without);
    }

    [Test]
    [Arguments("a: 1\n", "it does not begin with a list")]
    [Arguments("[{id: a}]\n", "it does not begin with a list")]
    [Arguments("[]\n- id: a\n", "it does not begin with a list")]
    [Arguments("\u00ef\u00bb\u00bf- id: a\n", "it does not begin with a list")]
    [Arguments("- id: caf\u00e9\n", "it is not UTF-8")]
    public async Task AFileOfAnotherKindIsRefused(string before, string problem)
    {
        var planned = DeepSeekFile.Edit(Encoding.Latin1.GetBytes(before), "demo", Written);

        await Assert.That(planned.Bytes).IsNull();
        await Assert.That(planned.Problem!).StartsWith(problem);
    }

    /// <summary>What a person added to the line stays in it. Of two copies the harness takes the last, so that one is kept.</summary>
    [Test]
    public async Task AChangedEntryTakesThePlaceOfTheOldLine()
    {
        var old = Line.Replace("\"env\"", "\"cwd\":\"work\",\"startupTimeoutMs\":9000,\"toolCallTimeoutMs\":8000,\"env\"", StringComparison.Ordinal).Replace("}]}", ",\"disabled\":true}]}", StringComparison.Ordinal);
        var file = Bytes($"# a\n{Line}\n# b\n- id: x\n{old}\n- id: y\n");
        var entry = Demo with { Command = "x", Arguments = [], Environment = [], Settings = new Dictionary<Setting, int?> { [Setting.StartupTimeout] = null, [Setting.ToolTimeout] = 600 } };

        await Assert.That(Shown(DeepSeekFile.Edit(file, "demo", own => DeepSeekFile.Row(entry, own)))).IsEqualTo(
            "# a\n# b\n- id: x\n- {\"insert\":[{\"id\":\"mcp-server-demo\",\"name\":\"@deepseek-ai/dsh-mcp-client\",\"config\":{\"serverName\":\"demo\",\"transport\":\"stdio\",\"command\":\"x\",\"args\":[],\"cwd\":\"work\",\"toolCallTimeoutMs\":600000,\"env\":{}},\"disabled\":true}]}\n- id: y\n");
    }

    /// <summary>The settings editor of the harness writes the whole file again and breaks RegisterAI's line over more than one. No value in it may change.</summary>
    [Test]
    [Arguments("", "")]
    [Arguments("  ", "~")]
    public async Task ALineTheHarnessBrokeUpIsStillTheOwnOne(string list, string end)
    {
        var broken = Bytes($"- id: x\n{Broken.Replace('%', ' ')}\n- id: y\n".Replace("\n", "\n" + list, StringComparison.Ordinal).Replace("\n", end + "\n", StringComparison.Ordinal).Insert(0, list).TrimEnd(' '));
        var line = Line.Replace("\"--stdio\"", $"\"--stdio\",\"{Long}\"", StringComparison.Ordinal).Replace("\"env\":{", $"\"env\":{{\"KEY\":\"{Key}\",", StringComparison.Ordinal).Replace("}}]}", ",\"toolCallTimeoutMs\":600000},\"disabled\":true}]}", StringComparison.Ordinal);

        await Assert.That(Shown(DeepSeekFile.Edit(broken, "demo", _ => null))).IsEqualTo($"{list}- id: x{end}\n{list}- id: y{end}\n");
        await Assert.That(Shown(DeepSeekFile.Edit(broken, "demo", own => own))).IsEqualTo($"{list}- id: x{end}\n{list}{line}{end}\n{list}- id: y{end}\n");
        await Assert.That(DeepSeekFile.Edit(broken, "other", _ => null).Bytes).IsNull();
    }

    /// <summary>A row is RegisterAI's own only when nothing stands beside it, it holds this one server, and it can be written back without a loss.</summary>
    [Test]
    [Arguments("- insert:\n    - id: mcp-server-demo\n      name: '@deepseek-ai/dsh-mcp-client'\n      config:\n        serverName: demo")]
    [Arguments("@ # why")]
    [Arguments("  @")]
    [Arguments("mcp-server-demo mcp-server-other")]
    [Arguments("\"serverName\":\"demo\" \"serverName\":\"other\"")]
    [Arguments("dsh-mcp-client dsh-mcp-manager/server")]
    [Arguments("}]} },{\"id\":\"b\"}]}")]
    [Arguments("}]} }],\"id\":\"b\"}")]
    [Arguments("[{\"id\" [{\"id\":\"b\",\"id\"")]
    [Arguments("mcp-server-demo \\ud800")]
    [Arguments("\"env\" \"\\ud800\":1,\"env\"")]
    [Arguments("\"env\" \"x\":{\"y\":\"\\ud800\"},\"env\"")]
    public async Task ALineThatIsNotRegisterAIsOwnIsLeft(string line)
    {
        // Two words mean RegisterAI's line with the second in the place of the first. Anything else is the text itself.
        var held = line.Split(' ') is [var part, var other] && Line.Contains(part, StringComparison.Ordinal) ? Line.Replace(part, other, StringComparison.Ordinal) : line.Replace("@", Line, StringComparison.Ordinal);
        var planned = DeepSeekFile.Edit(Bytes($"- id: a\n  config:\n    text: |\n{held}\n"), "demo", _ => null);

        await Assert.That(planned.Bytes).IsNull();
        await Assert.That(planned.Problem!).Contains("by hand");
    }

    /// <summary>A blank DSH_HOME does not count, and a ~ at its start is the profile folder.</summary>
    [Test]
    [Arguments(null, @"X:\me\.dsh")]
    [Arguments("  ", @"X:\me\.dsh")]
    [Arguments(@"X:\other", @"X:\other")]
    [Arguments("~", @"X:\me")]
    [Arguments("~/dsh", @"X:\me\dsh")]
    [Arguments(@"~\dsh", @"X:\me\dsh")]
    public async Task TheHomeFolderIsTheHarnesssOwn(string? moved, string home) =>
        await Assert.That(DeepSeekFile.Home(moved, @"X:\me")).IsEqualTo(home);

    private static JsonObject Written(JsonObject? own) => DeepSeekFile.Row(Demo, own);

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text.Replace('~', '\r'));

    private static string? Shown(Planned planned) => planned.Problem ?? (planned.Bytes is { } bytes ? Encoding.UTF8.GetString(bytes).Replace('\r', '~') : "unchanged");
}
