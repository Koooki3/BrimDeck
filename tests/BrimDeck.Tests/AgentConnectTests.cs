using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

// The texts of the window that connects a tool BrimDeck does not list (AgentConnect): the hooks are those BrimDeck installs in a
// tool built on Claude Code, and every name, however odd, comes out of the shell or the command line as it was typed.
internal static class AgentConnectTests
{
    private const string Brim = @"C:\Program Files\BrimDeck\brim.exe";

    // Names with a space, quotes, backslashes, shell characters and Chinese, and one that starts with a dash.
    private static readonly string[] Names = ["My Agent", "我的 工具", "Say \"hi\"", @"C:\tools\", @"a\\""b", "it's $HOME `x`", "A&B | <c>", "-dash", "Ünïcødé 🙂"];

    public static void Run(Action<string, bool> check)
    {
        var codeAgent = AgentHarnesses.Find("codeagent")!;
        var theirs = JsonNode.Parse(AgentHarnesses.Installed(codeAgent, null, "C:/B/brim.exe")!)!["hooks"]!.AsObject();
        var ours = JsonNode.Parse(AgentConnect.HooksJson("C:/B/brim.exe", "My Agent"))!["hooks"]!.AsObject();
        static string Shape(JsonObject events) => string.Join(";", events.Select(e => e.Key + ":" + string.Join(",", e.Value!.AsArray().Select(g =>
            (string?)g!["matcher"] + "|" + string.Join("+", g["hooks"]!.AsArray().Select(h => (string?)h!["type"] + "/" + (int)h!["timeout"]! + "/" + (h.AsObject().ContainsKey("async") ? "async" : "")))))));
        check("Connect: the hooks have CodeAgent's events, matchers, order and timeouts", Shape(ours) == Shape(theirs) && ours.Count == codeAgent.Hooks.Count
            && codeAgent.Hooks.SequenceEqual(AgentConnect.Hooks));
        check("Connect: reports run for 10 seconds, an approval and a question wait for the island",
            (int)ours["SessionStart"]![0]!["hooks"]![0]!["timeout"]! == 10 && (int)ours["PermissionRequest"]![0]!["hooks"]![0]!["timeout"]! == AgentHarnesses.WaitingTimeoutSeconds
            && (string?)ours["PreToolUse"]![0]!["matcher"] == "AskUserQuestion" && (int)ours["PreToolUse"]![0]!["hooks"]![0]!["timeout"]! == 1860
            && ours.Select(e => e.Key).TakeLast(2).SequenceEqual(["PermissionRequest", "PreToolUse"]));
        check("Connect: brim is written as BrimDeck writes it for a tool that runs hooks through Git Bash",
            AgentConnect.HookCommand(Brim, "My Agent") == "\"C:/Program Files/BrimDeck/brim.exe\" hook claude --name \"My Agent\""
            && AgentConnect.HookCommand(@"C:\PROGRA~1\BrimDeck\brim.exe", "X") == "C:/PROGRA~1/BrimDeck/brim.exe hook claude --name \"X\""
            && AgentConnect.HookCommand("brim.exe", "X") == "brim.exe hook claude --name \"X\""
            && (string?)theirs["Stop"]![0]!["hooks"]![0]!["command"] == "C:/B/brim.exe hook claude --name CodeAgent --id codeagent");
        check("Connect: a name is put on one line and trimmed; nothing typed gives the placeholder",
            AgentConnect.Name("  My Agent \t", "工具名称") == "My Agent" && AgentConnect.Name("", "工具名称") == "工具名称" && AgentConnect.Name("   ", "Tool name") == "Tool name"
            && AgentConnect.Name(null, "P") == "P" && AgentConnect.Name("a\nb", "P") == "a b");
        check("Connect: a plain name stays in double quotes, one with a shell's characters goes in single quotes",
            AgentConnect.ShellQuote("My Agent") == "\"My Agent\"" && AgentConnect.ShellQuote("我的 工具") == "\"我的 工具\"" && AgentConnect.ShellQuote("Bob's") == "\"Bob's\""
            && AgentConnect.ShellQuote("Say \"hi\"") == "'Say \"hi\"'" && AgentConnect.ShellQuote("it's $HOME") == "'it'\\''s $HOME'");

        foreach (var name in Names)
        {
            string json = AgentConnect.HooksJson(Brim, name);
            string command = (string)JsonNode.Parse(json)!["hooks"]!["Stop"]![0]!["hooks"]![0]!["command"]!;
            check("Connect: Git Bash reads the hook's name back as typed: " + name, command == AgentConnect.HookCommand(Brim, name) && Bash(command) is [_, "hook", "claude", "--name", var said] && said == name);
            check("Connect: the JSON keeps Chinese readable: " + name, !name.Any(c => c > 127 && !char.IsSurrogate(c)) || json.Contains(name.Split(' ')[0]));

            var report = BrimCommandLine.Parse(Argv(AgentConnect.ReportCommand(Brim, name, "SESSION", "working"))[1..]);
            check("Connect: agent report reads the tool's name back as typed: " + name,
                Argv(AgentConnect.ReportCommand(Brim, name, "SESSION", "working"))[0] == Brim
                && report.Kind == NotifyCommandKind.Send && report.Message is { AppName: var tool, Session: "SESSION", State: "working" } && tool == name.Trim());
            var ask = BrimCommandLine.Parse(Argv(AgentConnect.AskCommand(Brim, name, "请求运行命令", "npm test", "允许", "拒绝"))[1..]);
            check("Connect: notify send names the tool and waits for allow or deny: " + name,
                ask.Kind == NotifyCommandKind.Send && ask.Message is { AppName: var source, Title: "请求运行命令", Body: "npm test", Wait: true, TimeoutMs: 300_000, Actions: [{ Key: "allow", Label: "允许" }, { Key: "deny", Label: "拒绝" }] }
                && source == name);
        }
        foreach (var state in AgentConnect.States)
            check("Connect: every state the list offers is one agent report takes: " + state,
                BrimCommandLine.Parse(Argv(AgentConnect.ReportCommand(Brim, "X", "1", state))[1..]).Message?.State == state);
        check("Connect: the list offers each state once", AgentConnect.States.Count == AgentSessionStates.All.Count && AgentConnect.States.ToHashSet().SetEquals(AgentSessionStates.All));
    }

    // A Windows command line taken apart as a program's arguments are (CommandLineToArgvW, as .NET does it for brim.exe).
    private static string[] Argv(string line)
    {
        // The first word is read as a program's path, without the rules of the rest; a stand-in keeps those rules for all.
        var argv = CommandLineToArgvW("x " + line, out int count);
        try { return [.. Enumerable.Range(1, count - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!)]; }
        finally { LocalFree(argv); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string line, out int count);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    // Words as bash takes a simple command apart: blanks between words, '…' as it is, "…" with \ before " \ $ ` taken away.
    // Only what AgentConnect writes is read; an unquoted $ or ` would not be (and fails the test).
    private static string[] Bash(string line)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        bool any = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == ' ') { if (any) words.Add(word.ToString()); word.Clear(); any = false; continue; }
            any = true;
            if (c == '\'') { int end = line.IndexOf('\'', i + 1); word.Append(line[(i + 1)..end]); i = end; continue; }
            if (c == '"')
            {
                for (i++; line[i] != '"'; i++)
                {
                    if (line[i] is '$' or '`') return [];
                    if (line[i] == '\\' && line[i + 1] is '"' or '\\' or '$' or '`') i++;
                    word.Append(line[i]);
                }
                continue;
            }
            if (c == '\\') { word.Append(line[++i]); continue; }
            if (c is '$' or '`' or '"') return [];
            word.Append(c);
        }
        if (any) words.Add(word.ToString());
        return [.. words];
    }
}
