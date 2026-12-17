using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Agents.LocalState;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

internal static class AgentSystemV2Tests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

    public static void Run(Action<string, bool> check)
    {
        IdentityAndMultiSource(check);
        OutOfOrderAndDedup(check);
        ConcurrentAskRegistry(check);
        NewNativeProtocols(check);
        HarnessesAndWslCoverage(check);
        LocalStateAndUsageLink(check);
        PrivacyAndProcessAncestry(check);
        AdversarialReviewRegressions(check);
        Pr558ReviewHardeningRegressions(check);
        Pr620And621ReviewHardeningRegressions(check);
        PerformanceBudget(check);
    }

    private static void IdentityAndMultiSource(Action<string, bool> check)
    {
        var sessions = new AgentSessions();
        var win = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", State = AgentSessionStates.Working, Title = "win task", Context = "repo-a" };
        var wslUbu = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Distro = "Ubuntu-24.04", State = AgentSessionStates.Approval, Title = "wsl task", Context = "repo-b" };
        var wslDeb = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Distro = "Debian", State = AgentSessionStates.Done, Body = "deb ok" };
        var ssh = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Env = AgentEnvironments.Ssh, RemoteHost = "prod-01", State = AgentSessionStates.Working, Title = "ssh task" };

        sessions.Apply(win, T0);
        sessions.Apply(wslUbu, T0.AddSeconds(1));
        sessions.Apply(wslDeb, T0.AddSeconds(2));
        sessions.Apply(ssh, T0.AddSeconds(3));

        bool isolated = sessions.Count == 4
            && sessions.Find(AgentIdentity.FormatKey("claude", "windows", "", "s1"))?.Prompt == "win task"
            && sessions.Find(AgentIdentity.FormatKey("claude", "wsl", "Ubuntu-24.04", "s1"))?.State == AgentState.Approval
            && sessions.Find(AgentIdentity.FormatKey("claude", "wsl", "Debian", "s1"))?.State == AgentState.Done
            && sessions.Find(AgentIdentity.FormatKey("claude", "ssh", "prod-01", "s1"))?.RemoteHost == "prod-01";
        check("AgentV2 Identity: Windows, multi-WSL distros and SSH sessions with identical native ID stay isolated", isolated);

        bool parsed = AgentIdentity.TryParseKey(AgentIdentity.FormatKey("codex", "wsl", "Ubuntu", "abc"), out var id1)
            && id1 is { Harness: "codex", Environment: "wsl", Namespace: "Ubuntu", NativeSessionId: "abc" }
            && AgentIdentity.TryParseKey("codex\u0001abc", out var id2)
            && id2 is { Harness: "codex", Environment: "windows", Namespace: "", NativeSessionId: "abc", IsDefaultLocal: true };
        check("AgentV2 Identity: canonical key round-trips both legacy local and scoped remote formats", parsed);

        // Multi-source fusion: Extension enriches host/workspace without downgrading live Hook state; ReadOnly cannot authorize actions.
        var extEnrich = new NoticeMessage
        {
            Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1",
            State = AgentSessionStates.Idle, SourceKind = AgentSourceKinds.Extension, ReadOnly = true,
            HostApp = "vscode", HostPid = 4242, HostHwnd = 9999, Workspace = @"D:\Projects\Alpha"
        };
        sessions.Apply(extEnrich, T0.AddSeconds(5));
        var merged = sessions.Find("claude", "s1")!;
        bool fused = merged.State == AgentState.Working
            && merged.HostApp == "vscode" && merged.HostPid == 4242 && merged.HostHwnd == 9999
            && merged.WorkspacePath == @"D:\Projects\Alpha" && !merged.IsReadOnly;
        check("AgentV2 MultiSource: extension enriches host/workspace without overwriting live hook state", fused);

        // Read-only ask is stripped by AgentAsks.FromPipe so fake approvals can never be created.
        var fakeAsk = new NoticeMessage
        {
            Type = NoticeTypes.Notify, AppName = "Cline", ReplaceId = "agent:cline:t1", Title = "Run bash",
            Wait = true, SourceKind = AgentSourceKinds.LocalState, ReadOnly = true,
            Actions = [new() { Key = AgentHook.Allow, Label = "Allow" }]
        };
        var (input, wait) = AgentAsks.FromPipe(fakeAsk, new DeckSettings(), _ => null);
        check("AgentV2 Authority: read-only local-state source never yields actionable approval buttons or waits",
            !input.Awaited && input.Actions.Count == 0 && wait is null);
    }

    private static void OutOfOrderAndDedup(Action<string, bool> check)
    {
        var sessions = new AgentSessions();
        var e1 = new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-1", Seq = 10, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Title = "build", CreatedAt = T0 };
        bool first = sessions.Apply(e1, T0);
        bool dup = sessions.Apply(e1, T0.AddSeconds(1));
        bool oldSeq = sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-old", Seq = 9, AppId = "claude", Session = "s1", State = AgentSessionStates.Done }, T0.AddSeconds(2));
        bool done = sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-done", Seq = 11, AppId = "claude", Session = "s1", State = AgentSessionStates.Done, Body = "ok", TurnId = "t1", CreatedAt = T0.AddSeconds(5) }, T0.AddSeconds(5));
        // Late out-of-order PostToolUse from the same finished turn must not regress Done -> Working.
        bool late = sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-late", Seq = 12, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Call = "abc123", TurnId = "t1", CreatedAt = T0.AddSeconds(4) }, T0.AddSeconds(6));
        bool stillDone = sessions.Find("claude", "s1")?.State == AgentState.Done;
        // A fresh prompt starts the next turn cleanly.
        bool nextTurn = sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-next", Seq = 13, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Title = "next task", CreatedAt = T0.AddSeconds(10) }, T0.AddSeconds(10));
        check("AgentV2 Ordering: deduplicates EventId, rejects stale Seq, and blocks late async Working from regressing Done",
            first && !dup && !oldSeq && done && !late && stillDone && nextTurn && sessions.Find("claude", "s1")?.State == AgentState.Working);
    }

    private static void ConcurrentAskRegistry(Action<string, bool> check)
    {
        var reg = new AgentAskRegistry();
        string sessionKey = "claude\u0001s1";
        string rk1 = AgentKeys.For("claude", "s1", "req-1");
        string rk2 = AgentKeys.For("claude", "s1", "req-2");
        reg.Register(sessionKey, rk1, "claude", "s1", "req-1", AgentAskKind.Approval, "Bash A", "dotnet build", "Bash", "stampA", false, T0, TimeSpan.FromMinutes(10));
        reg.Register(sessionKey, rk2, "claude", "s1", "req-2", AgentAskKind.Approval, "Bash B", "dotnet test", "Bash", "stampB", true, T0.AddSeconds(1), TimeSpan.FromMinutes(10));

        bool bothPending = reg.PendingCount(sessionKey) == 2 && reg.AllPending().Count == 2;
        bool win1 = reg.TrySettle(sessionKey, rk1, AgentAskStatus.Answered, AgentHook.Allow, T0.AddSeconds(2), out var settled1);
        bool doubleClick = reg.TrySettle(sessionKey, rk1, AgentAskStatus.Answered, AgentHook.Deny, T0.AddSeconds(3), out _);
        bool siblingStillPending = reg.PendingCount(sessionKey) == 1 && reg.Find(sessionKey, rk2)?.IsPending == true;
        bool handBack = reg.TryHandBack(sessionKey, rk2, T0.AddSeconds(4), out var handed) && handed?.Status == AgentAskStatus.HandedBack;
        bool noneLeft = reg.PendingCount(sessionKey) == 0;

        bool keyParse = AgentKeys.AskFull(rk1) is ("claude", "s1", "req-1")
            && AgentKeys.Ask(rk1) is ("claude", "s1")
            && AgentKeys.AskFull("agent:claude:s1") is ("claude", "s1", null);
        check("AgentV2 Concurrency: parallel asks coexist, enforce single-winner settlement, support HandBack and parse scoped ReplaceId",
            bothPending && win1 && settled1?.ActionKey == AgentHook.Allow && !doubleClick && siblingStillPending && handBack && noneLeft && keyParse);

        // SettleByCall closes only matching stamp, leaving sibling pending.
        reg.Register(sessionKey, rk1, "claude", "s1", "req-1", AgentAskKind.Approval, "A", "a", "Bash", "call1", false, T0, TimeSpan.FromMinutes(1));
        reg.Register(sessionKey, rk2, "claude", "s1", "req-2", AgentAskKind.Approval, "B", "b", "Bash", "call2", false, T0, TimeSpan.FromMinutes(1));
        var closed = reg.SettleByCall(sessionKey, "call1", AgentAskStatus.NativeHandled, T0.AddSeconds(1));
        var expired = reg.PruneExpired(T0.AddMinutes(2));
        check("AgentV2 Concurrency: SettleByCall isolates sibling asks and PruneExpired cleans timed-out waits",
            closed.Count == 1 && closed[0].RequestId == "req-1" && expired.Count == 1 && expired[0].RequestId == "req-2" && reg.PendingCount(sessionKey) == 0);
    }

    private static void NewNativeProtocols(Action<string, bool> check)
    {
        static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();
        static NoticeMessage Chosen(string key) => new() { Type = NoticeTypes.Result, Result = NoticeWaits.Action, ActionKey = key };

        // GitHub Copilot
        var copilotAsk = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"preToolUse","session_id":"c1","tool_use_id":"tu1","cwd":"D:\\repo","toolName":"run_in_terminal","toolArgs":{"command":"npm test"}}"""), chinese: false);
        var copilotErr = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"errorOccurred","session_id":"c1","error":"rate limited"}"""), chinese: false);
        check("AgentV2 Copilot: preToolUse returns permissionDecision allow/deny, scoped RequestId, and errorOccurred maps to Failed",
            copilotAsk.Ask is { Wait: true, Holds: true, ReplaceId: "agent:copilot:c1#tu1" }
            && copilotAsk.Reply(Chosen(AgentHook.Allow)) == """{"permissionDecision":"allow"}"""
            && (copilotAsk.Reply(Chosen(AgentHook.Deny))?.Contains("\"permissionDecision\":\"deny\"") ?? false)
            && copilotErr.Report?.State == AgentSessionStates.Failed && copilotErr.Notice?.Category == "error");

        // Windsurf Cascade (exit code 2 blocking on Deny)
        var wsAsk = AgentHook.Plan(AgentHookFormats.Windsurf, "windsurf", "Windsurf",
            Json("""{"agent_action_name":"pre_run_command","trajectory_id":"w1","tool_info":{"command_line":"rm -rf tmp"}}"""), chinese: false);
        var wsDone = AgentHook.Plan(AgentHookFormats.Windsurf, "windsurf", "Windsurf",
            Json("""{"agent_action_name":"post_cascade_response","trajectory_id":"w1","tool_info":{"response":"Completed."}}"""), chinese: false);
        check("AgentV2 Windsurf: pre_run_command blocks via exit code 2 + stderr on Deny and post_cascade_response finishes turn",
            wsAsk.Ask is { Wait: true, Holds: true, Code: "rm -rf tmp" }
            && wsAsk.ExitCode?.Invoke(Chosen(AgentHook.Deny)) == 2
            && wsAsk.ExitCode?.Invoke(Chosen(AgentHook.Allow)) == 0
            && !string.IsNullOrEmpty(wsAsk.Stderr?.Invoke(Chosen(AgentHook.Deny)))
            && wsDone.Report?.State == AgentSessionStates.Done);

        // Gemini CLI (strict JSON stdout decision)
        var gemAsk = AgentHook.Plan(AgentHookFormats.GeminiCli, "gemini-cli", "Gemini CLI",
            Json("""{"hook_event_name":"BeforeTool","session_id":"g1","tool_name":"write_file","tool_input":{"file_path":"a.cs"}}"""), chinese: false);
        check("AgentV2 Gemini CLI: BeforeTool emits clean JSON decision allow/deny on stdout",
            gemAsk.Ask is { Wait: true, Holds: true }
            && gemAsk.Reply(Chosen(AgentHook.Allow)) == """{"decision":"allow"}"""
            && (gemAsk.Reply(Chosen(AgentHook.Deny))?.Contains("\"decision\":\"deny\"") ?? false));

        // Cursor enhanced preToolUse / beforeShellExecution + subagentStart
        var curAsk = AgentHook.Plan(AgentHookFormats.Cursor, "cursor", "Cursor",
            Json("""{"hook_event_name":"beforeShellExecution","conversation_id":"cur1","command":"git status"}"""), chinese: false);
        var curSub = AgentHook.Plan(AgentHookFormats.Cursor, "cursor", "Cursor",
            Json("""{"hook_event_name":"subagentStart","conversation_id":"cur1","agent_id":"sub1","agent_type":"explore"}"""), chinese: false);
        check("AgentV2 Cursor: beforeShellExecution supports permission allow/deny and subagentStart reports subagent activity",
            curAsk.Ask is { Wait: true, Holds: true, Code: "git status" }
            && curAsk.Reply(Chosen(AgentHook.Allow)) == """{"permission":"allow"}"""
            && (curAsk.Reply(Chosen(AgentHook.Deny))?.Contains("\"permission\":\"deny\"") ?? false)
            && curSub.Report is { State: AgentSessionStates.Working, SubagentId: "sub1", SubagentType: "explore" });

        // Augment Code, Kiro, ACP
        var augAsk = AgentHook.Plan(AgentHookFormats.Augment, "augment", "Augment Code",
            Json("""{"hook_event_name":"PreToolUse","session_id":"a1","tool_name":"shell","tool_input":{"command":"pytest"}}"""), chinese: false);
        var kiroAsk = AgentHook.Plan(AgentHookFormats.Kiro, "kiro", "Kiro",
            Json("""{"hook_event_name":"PreToolUse","session_id":"k1","tool_name":"fs_write","tool_input":{"path":"app.ts"}}"""), chinese: false);
        var acpPerm = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","id":7,"method":"session/requestPermission","params":{"sessionId":"acp-1","toolName":"bash","command":"gradle test"}}"""), chinese: false);
        check("AgentV2 Augment/Kiro/ACP: exit-2 hooks and ACP JSON-RPC envelopes parse cleanly",
            augAsk.ExitCode?.Invoke(Chosen(AgentHook.Deny)) == 2
            && kiroAsk.ExitCode?.Invoke(Chosen(AgentHook.Deny)) == 2
            && acpPerm.Report is { State: AgentSessionStates.Approval, ActiveTool: "bash" }
            && acpPerm.Notice is { ReplaceId: "agent:acp:acp-1#7" });
    }

    private static void HarnessesAndWslCoverage(Action<string, bool> check)
    {
        string[] expectedIds = ["copilot", "windsurf", "gemini-cli", "augment", "kiro", "dsh"];
        bool catalogHasAll = expectedIds.All(id => AgentHarnesses.Find(id) is not null);
        bool wslHasAll = expectedIds.All(id => WslAgentHarnesses.Evidence(AgentHarnesses.Find(id)!, @"\\wsl.localhost\Ubuntu\home\me").Any());

        const string brim = @"C:\BrimDeck\brim.exe";
        var kiro = AgentHarnesses.Find("kiro")!;
        string kiroJson = AgentHarnesses.Installed(kiro, null, brim)!;
        bool kiroRoundTrip = AgentHarnesses.State(kiro, kiroJson, brim) == HookState.Installed
            && AgentHarnesses.Removed(kiro, kiroJson) == ""
            && JsonNode.Parse(kiroJson)?["version"]?.GetValue<string>() == "v1";

        // TomlHooks comment resilience (Minor #14)
        var kimi = AgentHarnesses.Find("kimi")!;
        string kimiInstalled = AgentHarnesses.Installed(kimi, "", brim)!;
        string commented = kimiInstalled.Replace("event = \"Stop\"", "event = \"Stop\"\n# user note");
        string afterRemove = AgentHarnesses.Removed(kimi, commented)!;
        bool tomlResilient = !afterRemove.Contains("brim.exe", StringComparison.Ordinal);

        // WslTranscriptWatcher.Rollback completeness (Minor #15)
        var watcher = new WslTranscriptWatcher();
        var obs1 = watcher.ObserveTracked(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude", Session = "s1", Context = "p1", State = AgentSessionStates.Working }, T0);
        var obs2 = watcher.ObserveTracked(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Other", Session = "s1", Context = "p2", State = AgentSessionStates.Working, Title = "new" }, T0.AddSeconds(5));
        watcher.Rollback(obs2!.Value);
        bool rollbackGen = watcher.IsCurrent("claude\u0001s1", obs1!.Value.Generation);

        check("AgentV2 Harnesses/WSL: 22 harnesses registered, WSL discovers dsh+new tools, Kiro v1 round-trips, TOML comments & WSL rollback work",
            catalogHasAll && wslHasAll && kiroRoundTrip && tomlResilient && rollbackGen);
    }

    private static void LocalStateAndUsageLink(Action<string, bool> check)
    {
        string temp = Path.Combine(Path.GetTempPath(), "BrimDeck-AgentV2-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Real temp Cline task file + partial corrupt file
            string clineDir = Path.Combine(temp, "Roaming", "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks", "task-101");
            Directory.CreateDirectory(clineDir);
            File.WriteAllText(Path.Combine(clineDir, "ui_messages.json"), """
                [
                  {"ts": 1797200000000, "type": "say", "say": "task", "text": "Refactor parser"},
                  {"ts": 1797200005000, "type": "say", "say": "api_req_started", "text": "{\"tokensIn\":1200,\"tokensOut\":450,\"cost\":0.025}"},
                  {"ts": 1797200010000, "type": "ask", "ask": "command", "text": "dotnet test"}
                ]
                """);
            string corruptDir = Path.Combine(temp, "Roaming", "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks", "task-partial");
            Directory.CreateDirectory(corruptDir);
            File.WriteAllText(Path.Combine(corruptDir, "ui_messages.json"), "[{\"ts\":1797200000000,\"type\":\"say\"");

            // Real temp Continue sessions.json
            string contDir = Path.Combine(temp, "Home", ".continue", "sessions");
            Directory.CreateDirectory(contDir);
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            File.WriteAllText(Path.Combine(contDir, "sessions.json"), $"[{{\"sessionId\":\"cnt-1\",\"title\":\"Explain mutex\",\"workspaceDirectory\":\"D:\\\\repo\",\"dateCreated\":{nowMs}}}]");

            var reader = new LocalAgentStateReader();
            var list = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), DateTimeOffset.UtcNow);
            var cline = list.FirstOrDefault(o => o.Harness == "cline");
            var cont = list.FirstOrDefault(o => o.Harness == "continue");

            // Real temp Claude JSONL transcript for AgentUsageLinker
            string transcript = Path.Combine(temp, "claude-session.jsonl");
            File.WriteAllLines(transcript,
            [
                """{"type":"assistant","message":{"id":"m1","model":"claude-sonnet-4","usage":{"input_tokens":1000,"cache_read_input_tokens":500,"output_tokens":200}}}""",
                """{"type":"assistant","message":{"id":"m1","model":"claude-sonnet-4","usage":{"input_tokens":1000,"cache_read_input_tokens":500,"output_tokens":200}}}""",
                """{"type":"assistant","message":{"id":"m2","model":"claude-sonnet-4","usage":{"input_tokens":300,"output_tokens":150}}}"""
            ]);
            var session = new AgentSession("claude", "Claude Code", "s1", AgentState.Done, "app", "", "", T0, T0) { Transcript = transcript };
            var usage = AgentUsageLinker.ReadTranscriptUsage(session);
            var snap = new ProviderSnapshot(ProviderId.Claude);
            snap.Metrics = [UsageMetric.FromQuota(new Quota("5h", 35, null))];
            var (rem, qLabel) = AgentUsageLinker.MatchProviderQuota(session, [snap]);

            check("AgentV2 LocalState & UsageLink: reads real Cline/Continue files safely, tolerates partial JSON, and links exact transcript tokens + quota",
                cline is { Prompt: "Refactor parser", TokenInput: 1200, TokenOutput: 450, HostApp: "vscode" }
                && cline.ToNoticeMessage() is { ReadOnly: true, SourceKind: AgentSourceKinds.LocalState }
                && cont is { Prompt: "Explain mutex", SessionId: "cnt-1" }
                && usage is { Model: "claude-sonnet-4", TokenInput: 1800, TokenOutput: 350 }
                && rem == 65 && qLabel == "5h");
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    private static void PrivacyAndProcessAncestry(Action<string, bool> check)
    {
        string raw = @"Authorization: Bearer eyJhbGciOi.secret123 sk-1234567890abcdef C:\Users\alice\repo /home/bob/src";
        string sanitized = AgentPrivacy.SanitizeForDiagnostics(raw);
        bool privacyOk = !sanitized.Contains("secret123") && !sanitized.Contains("sk-1234567890abcdef")
            && !sanitized.Contains("alice") && !sanitized.Contains("bob")
            && sanitized.Contains("[REDACTED]") && sanitized.Contains("<user>");

        bool hostsOk = ProcessAncestry.ClassifyExecutable("Code.exe") == "vscode"
            && ProcessAncestry.ClassifyExecutable("idea64.exe") == "idea"
            && ProcessAncestry.ClassifyExecutable("pycharm64") == "pycharm"
            && ProcessAncestry.ClassifyExecutable("Cursor.exe") == "cursor"
            && ProcessAncestry.ClassifyExecutable("Windsurf.exe") == "windsurf"
            && ProcessAncestry.ClassifyExecutable("WindowsTerminal.exe") == "windows-terminal"
            && ProcessAncestry.DisplayName("idea") == "IntelliJ IDEA";
        check("AgentV2 Privacy & ProcessAncestry: redacts secrets/usernames and classifies mainstream IDEs & terminals", privacyOk && hostsOk);
    }

    private static void AdversarialReviewRegressions(Action<string, bool> check)
    {
        static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();
        static NoticeMessage Chosen(string key) => new() { Type = NoticeTypes.Result, Result = NoticeWaits.Action, ActionKey = key };
        var dismissed = new NoticeMessage { Type = NoticeTypes.Result, Result = NoticeWaits.Dismissed };
        var expired = new NoticeMessage { Type = NoticeTypes.Result, Result = NoticeWaits.Expired };

        // #1: CamelCase wire interop for VS Code & JetBrains companion extensions
        const string vscodeWire = """{"version":1,"type":"agent","eventId":"vsc-1","seq":1,"appId":"vscode","appName":"Visual Studio Code","session":"ide-vscode-1","state":"idle","context":"repo","workspace":"D:\\repo","env":"windows","hostApp":"vscode","sourceKind":"extension","readOnly":true}""";
        var wireMsg = NoticeProtocol.Deserialize(System.Text.Encoding.UTF8.GetBytes(vscodeWire));
        check("AgentV2 Review #1: camelCase VS Code/JetBrains bridge JSON deserializes & passes NoticeProtocol.Validate",
            wireMsg is { Type: NoticeTypes.Agent, AppId: "vscode", SourceKind: AgentSourceKinds.Extension, ReadOnly: true, HostApp: "vscode", Workspace: @"D:\repo" }
            && NoticeProtocol.Validate(wireMsg) is null);

        // #2 & #12: Copilot official schema (powershell/bash, timeoutSec, --event), stringified toolArgs, fail-safe/fail-closed
        const string brimWin = @"C:\BrimDeck\brim.exe";
        const string brimPosix = "/home/me/.local/bin/brim";
        var copilot = AgentHarnesses.Find("copilot")!;
        string copWinJson = AgentHarnesses.Installed(copilot, null, brimWin)!;
        string copPosixJson = AgentHarnesses.Installed(copilot, null, brimPosix)!;
        var copWinNode = JsonNode.Parse(copWinJson)!["hooks"]!["preToolUse"]![0]!.AsObject();
        var copPosixNode = JsonNode.Parse(copPosixJson)!["hooks"]!["preToolUse"]![0]!.AsObject();
        bool copSchemaOk = copWinNode["type"]?.GetValue<string>() == "command"
            && (copWinNode["powershell"]?.GetValue<string>().Contains("--event preToolUse") ?? false)
            && copWinNode["timeoutSec"]?.GetValue<int>() == AgentHarnesses.WaitingTimeoutSeconds
            && (copPosixNode["bash"]?.GetValue<string>().Contains("--event preToolUse") ?? false)
            && AgentHarnesses.State(copilot, copWinJson, brimWin) == HookState.Installed
            && JsonNode.Parse(AgentHarnesses.Removed(copilot, copWinJson)!)!["hooks"] is null;
        var parsedCli = BrimCommandLine.Parse(["hook", "copilot", "--event", "preToolUse"]);
        var copStringArgs = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"session_id":"c2","toolName":"bash","toolArgs":"{\"command\":\"git diff\"}"}"""), chinese: false, eventOverride: "preToolUse");
        var curPlan = AgentHook.Plan(AgentHookFormats.Cursor, "cursor", "Cursor",
            Json("""{"hook_event_name":"beforeShellExecution","conversation_id":"cur2","command":"npm test"}"""), chinese: false);
        var wsPlan = AgentHook.Plan(AgentHookFormats.Windsurf, "windsurf", "Windsurf",
            Json("""{"agent_action_name":"pre_run_command","trajectory_id":"w2","tool_info":{"command_line":"del *"}}"""), chinese: false);
        check("AgentV2 Review #2/#12: Copilot official schema + --event + stringified toolArgs + fail-safe/fail-closed replies",
            copSchemaOk
            && parsedCli.Hook?.Event == "preToolUse"
            && copStringArgs.Ask?.Code == "git diff"
            && copStringArgs.Reply(dismissed) == """{"permissionDecision":"ask"}"""
            && copStringArgs.Reply(expired) == """{"permissionDecision":"ask"}"""
            && curPlan.Reply(dismissed) == """{"permission":"ask"}"""
            && curPlan.Reply(Chosen(AgentHook.Terminal)) == """{"permission":"ask"}"""
            && wsPlan.Ask?.Actions?.All(a => a.Key != AgentHook.Terminal) == true
            && wsPlan.ExitCode?.Invoke(dismissed) == 2
            && wsPlan.ExitCode?.Invoke(expired) == 2
            && wsPlan.ExitCode?.Invoke(Chosen(AgentHook.Allow)) == 0);

        // #3 & #5: Millisecond timeouts for Gemini CLI & Augment, and no duplicate Cursor preToolUse
        var gemini = AgentHarnesses.Find("gemini-cli")!;
        var augment = AgentHarnesses.Find("augment")!;
        var cursor = AgentHarnesses.Find("cursor")!;
        var gemInstalled = JsonNode.Parse(AgentHarnesses.Installed(gemini, null, brimWin)!)!;
        var augInstalled = JsonNode.Parse(AgentHarnesses.Installed(augment, null, brimWin)!)!;
        int gemWaitMs = gemInstalled["hooks"]!["BeforeTool"]![0]!["hooks"]![0]!["timeout"]!.GetValue<int>();
        int gemFastMs = gemInstalled["hooks"]!["AfterTool"]![0]!["hooks"]![0]!["timeout"]!.GetValue<int>();
        int augWaitMs = augInstalled["hooks"]!["PreToolUse"]![0]!["hooks"]![0]!["timeout"]!.GetValue<int>();
        check("AgentV2 Review #3/#5: Gemini CLI & Augment write millisecond timeouts and Cursor avoids duplicate preToolUse",
            gemWaitMs == AgentHarnesses.WaitingTimeoutSeconds * 1000
            && gemFastMs == 10_000
            && augWaitMs == AgentHarnesses.WaitingTimeoutSeconds * 1000
            && cursor.Hooks.Any(h => h.Event == "beforeShellExecution")
            && cursor.Hooks.All(h => h.Event != "preToolUse"));

        // #4: ACP spec-compliant params.toolCall
        var acpNested = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","id":9,"method":"session/requestPermission","params":{"sessionId":"s9","toolCall":{"toolCallId":"tc9","title":"Run tests","kind":"execute","rawInput":{"command":"cargo test"}}}}"""),
            chinese: false);
        check("AgentV2 Review #4: ACP parses nested params.toolCall title/kind/toolCallId/rawInput",
            acpNested.Report is { State: AgentSessionStates.Approval, ActiveTool: "Run tests" }
            && acpNested.Notice is { ReplaceId: "agent:acp:s9#tc9", Code: "cargo test" });

        // #7, #10, #11: Workspace host enrichment, parallel PendingCalls preservation, WSL Restore Namespace
        var sessions = new AgentSessions();
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Working, Title = "t", Workspace = @"D:\repo" }, T0);
        bool enriched = sessions.EnrichHostByWorkspace(wireMsg!) && sessions.Count == 1 && sessions.Find("claude", "p1")?.HostApp == "vscode";

        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Approval, Call = "call-A" }, T0.AddSeconds(1));
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Approval, Call = "call-B" }, T0.AddSeconds(2));
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Working, Call = "call-B" }, T0.AddSeconds(3));
        var afterB = sessions.Find("claude", "p1");
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Working, Call = "call-A" }, T0.AddSeconds(4));
        var afterA = sessions.Find("claude", "p1");

        var restored = new AgentSessions();
        var legacyWsl = new AgentSession("claude", "Claude Code", "w1", AgentState.Working, "app", "hi", "", T0, T0) { Environment = AgentEnvironments.Wsl, Namespace = "", Distro = "Ubuntu-24.04" };
        restored.Restore([legacyWsl], T0.AddMinutes(1), TimeSpan.FromHours(1));
        var rWsl = restored.Find(AgentIdentity.FormatKey("claude", AgentEnvironments.Wsl, "Ubuntu-24.04", "w1"));
        check("AgentV2 Review #7/#10/#11: Extension enriches workspace without phantom rows, PendingCalls preserves sibling asks, WSL Restore preserves distro namespace",
            enriched
            && afterB is { State: AgentState.Approval, Call: "call-A" } && afterB.PendingCalls.Contains("call-A")
            && afterA is { State: AgentState.Working, Call: null, PendingAskCount: 0 }
            && rWsl is { Namespace: "Ubuntu-24.04", ConnectionHealth: AgentConnectionHealth.Restored });

        // #13, #14, #20: ReadOnly non-wait strips actions; empty SettleByCall safety; MaxPendingAsks cap
        var roMsg = new NoticeMessage
        {
            Type = NoticeTypes.Notify, AppName = "Cline", Title = "Check", ReadOnly = true, SourceKind = AgentSourceKinds.LocalState,
            Actions = [new NoticeActionInfo { Key = "allow", Label = "Allow" }]
        };
        var (roInput, _) = AgentAsks.FromPipe(roMsg, new DeckSettings(), _ => null);
        var reg = new AgentAskRegistry();
        reg.Register("s", "agent:c:s#1", "c", "s", "1", AgentAskKind.Approval, "t", "cmd", "Bash", "c1", false, T0, TimeSpan.FromMinutes(5));
        bool emptySafe = reg.SettleByCall("s", "", AgentAskStatus.NativeHandled, T0.AddSeconds(1)).Count == 0
            && reg.SettleByCall("s", null, AgentAskStatus.NativeHandled, T0.AddSeconds(1)).Count == 0
            && reg.PendingCount("s") == 1;
        for (int i = 0; i < 145; i++)
            reg.Register("cap", "agent:c:cap#" + i, "c", "cap", "r" + i, AgentAskKind.Approval, "t", "x", null, null, false, T0.AddSeconds(i), TimeSpan.FromMinutes(30));
        check("AgentV2 Review #13/#14/#20: ReadOnly non-wait strips actions, SettleByCall ignores empty callStamp, and PendingAsks is capped at 128",
            roInput.Actions.Count == 0 && emptySafe && reg.AllPending().Count == AgentAskRegistry.MaxPendingAsks);

        // #19: NTFS old-dir/new-file mtime, cached WorkingSilence downgrade, Continue newest-first sort & bad timestamp safety
        string temp = Path.Combine(Path.GetTempPath(), "BrimDeck-AgentV2-Rev19-" + Guid.NewGuid().ToString("N"));
        try
        {
            var baseNow = DateTimeOffset.UtcNow;
            string clineDir = Path.Combine(temp, "Roaming", "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks", "old-dir-new-file");
            Directory.CreateDirectory(clineDir);
            string uiFile = Path.Combine(clineDir, "ui_messages.json");
            long tsNow = baseNow.ToUnixTimeMilliseconds();
            File.WriteAllText(uiFile, $"[{{\"ts\":{tsNow},\"type\":\"say\",\"say\":\"task\",\"text\":\"Live task\"}},{{\"ts\":{tsNow},\"type\":\"ask\",\"ask\":\"command\",\"text\":\"npm run\"}}]");
            Directory.SetLastWriteTimeUtc(clineDir, baseNow.AddDays(-3).UtcDateTime);
            File.SetLastWriteTimeUtc(uiFile, baseNow.UtcDateTime);

            string contDir = Path.Combine(temp, "Home", ".continue", "sessions");
            Directory.CreateDirectory(contDir);
            var contItems = new List<string>();
            for (int i = 0; i < 10; i++)
                contItems.Add($"{{\"sessionId\":\"c-{i}\",\"title\":\"T{i}\",\"dateCreated\":{baseNow.AddMinutes(-20 + i).ToUnixTimeMilliseconds()}}}");
            contItems.Add("{\"sessionId\":\"bad-ts\",\"title\":\"Bad\",\"dateCreated\":9999999999999999}");
            File.WriteAllText(Path.Combine(contDir, "sessions.json"), "[" + string.Join(",", contItems) + "]");

            var reader = new LocalAgentStateReader();
            var firstScan = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), baseNow);
            var firstCline = firstScan.FirstOrDefault(o => o.Harness == "cline");
            var secondScan = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), baseNow.AddMinutes(45));
            var secondCline = secondScan.FirstOrDefault(o => o.Harness == "cline");
            var contList = firstScan.Where(o => o.Harness == "continue").ToList();

            var sFail = new AgentSession("claude", "Claude Code", "f1", AgentState.Failed, "app", "", "err", T0, T0);
            var sWork = new AgentSession("claude", "Claude Code", "w1", AgentState.Working, "app", "go", "", T0, T0.AddSeconds(10));
            var stack = AgentStacks.Of([sWork, sFail]);
            check("AgentV2 Review #19: LocalState checks file mtime over dir mtime, downgrades cached stale working, skips corrupt Continue ts, and AgentStacks fronts Failed",
                firstCline is { State: AgentSessionStates.Approval }
                && secondCline is { State: AgentSessionStates.Idle }
                && contList.Count == 6
                && contList[0].SessionId == "c-9"
                && !contList.Any(c => c.SessionId == "bad-ts")
                && !contList.Any(c => c.SessionId == "c-0")
                && stack is { Label: AgentLabel.Failed, Front.Id: "f1" });
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    private static void Pr558ReviewHardeningRegressions(Action<string, bool> check)
    {
        static JsonElement Json(string raw) { using var doc = JsonDocument.Parse(raw); return doc.RootElement.Clone(); }

        var reg = new AgentAskRegistry();
        string winKey = AgentIdentity.FormatKey("claude", AgentEnvironments.Windows, "", "s1");
        string ubuKey = AgentIdentity.FormatKey("claude", AgentEnvironments.Wsl, "Ubuntu-24.04", "s1");
        reg.Register(winKey, "agent:claude:s1#r1", "claude", "s1", "r1", AgentAskKind.Approval, "Win", "cmd", "Bash", "c1", true, T0, TimeSpan.FromMinutes(1));
        reg.Register(ubuKey, "agent:claude:s1#r1", "claude", "s1", "r1", AgentAskKind.Approval, "Ubu", "cmd", "Bash", "c1", true, T0.AddSeconds(1), TimeSpan.FromMinutes(1));
        bool winSettled = reg.TrySettle(winKey, "agent:claude:s1#r1", AgentAskStatus.Answered, AgentHook.Allow, T0.AddSeconds(2), out _);
        check("AgentV2 PR558 #1: AgentAskRegistry isolates Windows and WSL sessions sharing the same ReplaceKey",
            winSettled && reg.PendingCount(winKey) == 0 && reg.PendingCount(ubuKey) == 1 && reg.Find(ubuKey, "agent:claude:s1#r1")?.IsPending == true);

        var wsSessions = new AgentSessions();
        wsSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Distro = "Ubuntu", State = AgentSessionStates.Working, Workspace = "/home/me/repo", Context = "repo" }, T0);
        wsSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Distro = "Debian", State = AgentSessionStates.Working, Workspace = "/home/me/repo", Context = "repo" }, T0);
        wsSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "w1", State = AgentSessionStates.Working, Workspace = @"D:\a\repo", Context = "repo" }, T0);
        wsSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "w2", State = AgentSessionStates.Working, Workspace = @"D:\b\repo", Context = "repo" }, T0);
        wsSessions.EnrichHostByWorkspace(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "vscode", Session = "ide-1", State = AgentSessionStates.Idle, Env = AgentEnvironments.Wsl, Distro = "Ubuntu", Workspace = "/home/me/repo", Context = "repo", HostApp = "vscode", SourceKind = AgentSourceKinds.Extension, ReadOnly = true });
        wsSessions.EnrichHostByWorkspace(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "vscode", Session = "ide-2", State = AgentSessionStates.Idle, Env = AgentEnvironments.Windows, Workspace = @"D:\a\repo", Context = "repo", HostApp = "vscode", SourceKind = AgentSourceKinds.Extension, ReadOnly = true });
        check("AgentV2 PR558 #2: EnrichHostByWorkspace isolates namespaces and never cross-matches differing non-empty workspace paths",
            wsSessions.Find(AgentIdentity.FormatKey("claude", AgentEnvironments.Wsl, "Ubuntu", "s1"))?.HostApp == "vscode"
            && wsSessions.Find(AgentIdentity.FormatKey("claude", AgentEnvironments.Wsl, "Debian", "s1"))?.HostApp is null
            && wsSessions.Find("claude", "w1")?.HostApp == "vscode"
            && wsSessions.Find("claude", "w2")?.HostApp is null);

        var claudeFail = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"StopFailure","session_id":"s1","error":"rate_limit"}"""), false);
        var cursorFail = AgentHook.Plan(AgentHookFormats.Cursor, "cursor", "Cursor", Json("""{"hook_event_name":"stop","conversation_id":"c1","status":"error"}"""), false);
        var kimiFail = AgentHook.Plan(AgentHookFormats.Kimi, "kimi", "Kimi Code", Json("""{"hook_event_name":"StopFailure","session_id":"k1","error_message":"timeout"}"""), false);
        var agyFail = AgentHook.Plan(AgentHookFormats.Antigravity, "antigravity", "Antigravity", Json("""{"hookEventName":"Stop","conversationId":"a1","terminationReason":"error","error":"quota"}"""), false);
        check("AgentV2 PR558 #3: Claude/Cursor/Kimi/Antigravity error terminations emit Failed state",
            claudeFail.Report?.State == AgentSessionStates.Failed
            && cursorFail.Report?.State == AgentSessionStates.Failed
            && kimiFail.Report?.State == AgentSessionStates.Failed
            && agyFail.Report?.State == AgentSessionStates.Failed);

        var subSessions = new AgentSessions();
        subSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Approval, Call = "c1", RequestId = "tu-1" }, T0);
        var subStopPlan = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"SubagentStop","session_id":"p1","agent_id":"sub-1","agent_type":"Explore"}"""), false);
        var bareSubStop = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"SubagentStop","session_id":"p1"}"""), false);
        bool subAccepted = false;
        if (subStopPlan.Report is not null) subSessions.Apply(subStopPlan.Report, T0.AddSeconds(1), out subAccepted);
        check("AgentV2 PR558 #4: SubagentStop preserves parent session active Approval and drops bare stop pings",
            bareSubStop.Report is null && !subAccepted && subSessions.Find("claude", "p1")?.State == AgentState.Approval);

        var dupCallSessions = new AgentSessions();
        var planA = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"PermissionRequest","session_id":"s1","tool_use_id":"tu-1","tool_name":"Bash","tool_input":{"command":"npm test"}}"""), false);
        var planB = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"PermissionRequest","session_id":"s1","tool_use_id":"tu-2","tool_name":"Bash","tool_input":{"command":"npm test"}}"""), false);
        dupCallSessions.Apply(planA.Report!, T0);
        dupCallSessions.Apply(planB.Report!, T0.AddSeconds(1));
        var regDup = new AgentAskRegistry();
        regDup.Register(winKey, planA.Ask!.ReplaceId!, "claude", "s1", "tu-1", AgentAskKind.Approval, "A", "npm test", "Bash", planA.Report!.Call, false, T0, TimeSpan.FromMinutes(1));
        regDup.Register(winKey, planB.Ask!.ReplaceId!, "claude", "s1", "tu-2", AgentAskKind.Approval, "B", "npm test", "Bash", planB.Report!.Call, false, T0.AddSeconds(1), TimeSpan.FromMinutes(1));
        // Ambiguous Call-only completion (no RequestId) when 2 asks share CallStamp must settle neither.
        bool ambiguousRegistryBlocked = regDup.SettleByCall(winKey, planA.Report!.Call, AgentAskStatus.NativeHandled, T0.AddSeconds(2)).Count == 0
            && regDup.PendingCount(winKey) == 2;
        dupCallSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", State = AgentSessionStates.Working, Call = planA.Report!.Call }, T0.AddSeconds(2), out bool ambiguousSessionAccepted);
        bool ambiguousSessionBlocked = !ambiguousSessionAccepted && dupCallSessions.Find("claude", "s1") is { State: AgentState.Approval, PendingCalls.Count: 2 };
        dupCallSessions.Apply(planA.Answered!, T0.AddSeconds(3), out bool partialAccepted);
        var afterOne = dupCallSessions.Find("claude", "s1");
        bool settledA = regDup.TrySettleByRequestId(winKey, "tu-1", AgentAskStatus.NativeHandled, T0.AddSeconds(3), out var askA);
        dupCallSessions.Apply(planB.Answered!, T0.AddSeconds(4));
        var afterBoth = dupCallSessions.Find("claude", "s1");
        check("AgentV2 PR558 #5: concurrent identical-call approvals isolate RequestId completions and block ambiguous Call-only settlement",
            planA.Report!.Call == planB.Report!.Call && ambiguousRegistryBlocked && ambiguousSessionBlocked
            && partialAccepted && afterOne is { State: AgentState.Approval, PendingCalls.Count: 1 }
            && settledA && askA?.RequestId == "tu-1" && regDup.PendingCount(winKey) == 1
            && afterBoth is { State: AgentState.Working, PendingAskCount: 0 });

        string longSession = new('x', 240);
        string key1 = AgentKeysWire.For("claude", longSession, "req-1");
        string key2 = AgentKeysWire.For("claude", longSession, "req-2");
        string sess225 = new('x', 225);
        string longReq = new('x', 20);
        string literalHashReq = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(longReq)))[..16].ToLowerInvariant();
        string kLong = AgentKeysWire.For("claude", sess225, longReq);
        string kLit = AgentKeysWire.For("claude", sess225, literalHashReq);
        string kPref = AgentKeysWire.For("claude", sess225, "h:" + literalHashReq);
        check("AgentV2 PR558 #6: AgentKeysWire.For bounds long keys and domain-separates hashed vs literal RequestId",
            key1.Length <= NoticeProtocol.MaxField && key2.Length <= NoticeProtocol.MaxField && key1 != key2
            && NoticeProtocol.Clip(key1, NoticeProtocol.MaxField) == key1
            && kLong != kLit && kLong != kPref && kLit != kPref
            && kLong.Length <= NoticeProtocol.MaxField && kLit.Length <= NoticeProtocol.MaxField && kPref.Length <= NoticeProtocol.MaxField
            && AgentKeys.AskFull(key1) is ("claude", _, { Length: > 0 })
            && AgentKeys.AskFull(key2) is ("claude", _, { Length: > 0 }));

        var badEnvMsg = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Env = "wls" };
        var badEnvCli = BrimCommandLine.Parse(["agent", "report", "--tool", "Claude", "--session", "s1", "--state", "working", "--env", "wls"]);
        check("AgentV2 PR558 #7: unknown Env values are rejected instead of silently collapsing to windows",
            NoticeProtocol.Validate(badEnvMsg) == "bad-env" && badEnvCli.Kind == NotifyCommandKind.Error && !AgentEnvironments.TryNormalize("wls", null, out _));

        var gateSessions = new AgentSessions();
        gateSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "e1", Seq = 10, AppId = "claude", Session = "s1", State = AgentSessionStates.Approval, Call = "cA" }, T0, out bool accInit);
        gateSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "e2", Seq = 9, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Call = "cA" }, T0.AddSeconds(1), out bool accStaleSeq);
        gateSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "e1", Seq = 11, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Call = "cA" }, T0.AddSeconds(2), out bool accDup);
        gateSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "e3", Seq = 12, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Call = "cA", SourceKind = AgentSourceKinds.LocalState, HostApp = "vscode" }, T0.AddSeconds(3), out bool accWeak);
        check("AgentV2 PR558 #8: Apply exposes stateAccepted=false for stale Seq, duplicate EventId, and metadata-only authority downgrades",
            accInit && !accStaleSeq && !accDup && !accWeak && gateSessions.Find("claude", "s1")?.State == AgentState.Approval);

        var hub = new NoticeHub();
        var winNotice = NoticeIntake.FromPipe(new NoticeMessage { AppId = "claude", AppName = "Claude Code", Session = "s1", ReplaceId = "agent:claude:s1#r1", Title = "Win approval", Wait = true });
        var sshNotice = NoticeIntake.FromPipe(new NoticeMessage { AppId = "claude", AppName = "Claude Code", Session = "s1", Env = AgentEnvironments.Ssh, RemoteHost = "prod-01", ReplaceId = "agent:claude:s1#r1", Title = "SSH approval", Wait = true });
        var outWin = hub.Receive(winNotice, T0);
        var outSsh = hub.Receive(sshNotice, T0.AddSeconds(1));
        check("AgentV2 PR558 #9: NoticeIntake stamps canonical AgentSessionKey and NoticeHub isolates Windows vs SSH approvals",
            winNotice.AgentSessionKey == AgentIdentity.FormatKey("claude", AgentEnvironments.Windows, "", "s1")
            && sshNotice.AgentSessionKey == AgentIdentity.FormatKey("claude", AgentEnvironments.Ssh, "prod-01", "s1")
            && outWin.Receipt == NoticeReceipt.Accepted && outSsh.Receipt == NoticeReceipt.Accepted && hub.Notices.Count == 2);
    }

    private static void Pr620And621ReviewHardeningRegressions(Action<string, bool> check)
    {
        static JsonElement Json(string raw) { using var doc = JsonDocument.Parse(raw); return doc.RootElement.Clone(); }

        // PR #620 regressions
        var copNoId1 = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"preToolUse","session_id":"c-par","toolName":"bash","toolArgs":{"command":"echo 1"}}"""), chinese: false);
        var copNoId2 = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"preToolUse","session_id":"c-par","toolName":"bash","toolArgs":{"command":"echo 2"}}"""), chinese: false);
        var copToolCallId = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"preToolUse","session_id":"c-par","toolCallId":"tc-42","toolName":"bash","toolArgs":{"command":"npm test"}}"""), chinese: false);
        var copPostToolCallId = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"postToolUse","session_id":"c-par","toolCallId":"tc-42","toolName":"bash","toolArgs":{"command":"npm test"}}"""), chinese: false);
        var augment = AgentHarnesses.Find("augment")!;
        var augPrompt = AgentHook.Plan(AgentHookFormats.Augment, "augment", "Augment Code",
            Json("""{"hook_event_name":"PromptSubmit","session_id":"a2","user_prompt":"fix mcp matcher"}"""), chinese: false);
        bool augHooksOk = augment.Hooks.Any(h => h.Event == "PromptSubmit")
            && augment.Hooks.All(h => h.Event != "UserPromptSubmit")
            && augment.Hooks.Where(h => h.Event is "PreToolUse" or "PostToolUse").All(h => h.Matcher == ".*");
        var kiro = AgentHarnesses.Find("kiro")!;
        var kiroEnvPaths = new AgentPaths(@"C:\Users\u", @"C:\Users\u\AppData\Roaming", @"C:\Users\u\AppData\Local",
            v => v == "KIRO_HOME" ? @"D:\custom-kiro" : null);
        var kiroRelPaths = new AgentPaths(@"C:\Users\u", @"C:\Users\u\AppData\Roaming", @"C:\Users\u\AppData\Local",
            v => v == "KIRO_HOME" ? "relative-path" : null);
        bool kiroHomeOk = kiro.SettingsFile(kiroEnvPaths) == @"D:\custom-kiro\hooks\brimdeck.json"
            && kiro.Evidence(kiroEnvPaths).Contains(@"D:\custom-kiro")
            && kiro.SettingsFile(kiroRelPaths) == @"C:\Users\u\.kiro\hooks\brimdeck.json";
        var gemAfter = AgentHook.Plan(AgentHookFormats.GeminiCli, "gemini-cli", "Gemini CLI",
            Json("""{"hook_event_name":"AfterAgent","session_id":"g1","prompt_response":"Completed."}"""), chinese: false);
        var gemBefore = AgentHook.Plan(AgentHookFormats.GeminiCli, "gemini-cli", "Gemini CLI",
            Json("""{"hook_event_name":"BeforeTool","session_id":"g1","tool_name":"run_shell_command","tool_input":{"command":"ls"}}"""), chinese: false);
        var acpProgress = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s9","update":{"sessionUpdate":"tool_call_update","toolCallId":"tc-other","status":"in_progress"}}}"""),
            chinese: false);
        var acpCompleted = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s9","update":{"sessionUpdate":"tool_call_update","toolCallId":"tc9","status":"completed"}}}"""),
            chinese: false);
        check("AgentV2 PR620 regressions: Copilot parallel IDs, Augment PromptSubmit/.* matcher, Kiro KIRO_HOME, Gemini prompt_response, ACP terminal toolCallUpdate",
            !string.IsNullOrEmpty(copNoId1.Ask?.RequestId) && copNoId1.Ask!.ReplaceId != copNoId2.Ask?.ReplaceId
            && copToolCallId.Ask?.ReplaceId == "agent:copilot:c-par#tc-42"
            && copToolCallId.Ask?.Actions?.FirstOrDefault(a => a.Key == AgentHook.Allow)?.Label == "Allow"
            && string.IsNullOrEmpty(copToolCallId.Ask?.Body)
            && copPostToolCallId.Report?.RequestId == "tc-42"
            && augPrompt.Report is { State: AgentSessionStates.Working, Title: "fix mcp matcher" } && augHooksOk && kiroHomeOk
            && gemAfter.Report is { State: AgentSessionStates.Done, Body: "Completed." }
            && gemBefore.Ask?.Actions?.FirstOrDefault(a => a.Key == AgentHook.Allow)?.Label == "Pass hook"
            && acpProgress.Report is null && acpCompleted.Report is { State: AgentSessionStates.Working, RequestId: "tc9" });

        // PR #621 regressions
        string temp = Path.Combine(Path.GetTempPath(), "BrimDeck-Full-PR621-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            string bigTranscript = Path.Combine(temp, "big-claude.jsonl");
            using (var sw = new StreamWriter(bigTranscript))
            {
                sw.WriteLine("""{"type":"assistant","message":{"id":"m-early","model":"claude-opus-4","usage":{"input_tokens":500,"output_tokens":10}}}""");
                sw.WriteLine("""{"type":"assistant","message":{"id":"m-early","model":"claude-opus-4","usage":{"input_tokens":500,"output_tokens":40}}}""");
                string pad = new('x', 4000);
                for (int i = 0; i < 160; i++) sw.WriteLine("{\"type\":\"progress\",\"pad\":\"" + pad + "\"}");
                sw.WriteLine("""{"type":"assistant","message":{"id":"m-late","model":"claude-opus-4","usage":{"input_tokens":200,"output_tokens":60}}}""");
            }
            var bigSession = new AgentSession("claude", "Claude Code", "s-big", AgentState.Done, "app", "", "", T0, T0) { Transcript = bigTranscript };
            var bigUsage = AgentUsageLinker.ReadTranscriptUsage(bigSession);

            var localSnap = new ProviderSnapshot(ProviderId.Claude)
            {
                Configurations = [ProviderCatalog.LocalQuota],
                Metrics = [UsageMetric.FromQuota(new Quota("Local", 20, null))]
            };
            var onlineEmpty = new ProviderSnapshot(ProviderId.Claude);
            var (remNoLocal, _) = AgentUsageLinker.MatchProviderQuota(bigSession, [onlineEmpty, localSnap]);
            var localSettings = new DeckSettings
            {
                Apps = [new AppEntry { Id = ProviderId.Claude, Enabled = true, QuotaSource = ProviderId.Claude, UsageSource = ProviderId.Claude, QuotaOnline = false }]
            };
            var (remOptInLocal, _) = AgentUsageLinker.MatchProviderQuota(bigSession, [onlineEmpty, localSnap], localSettings);

            var now = DateTimeOffset.UtcNow;
            string tasksRoot = Path.Combine(temp, "Roaming", "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks");
            for (int i = 0; i < 70; i++)
            {
                string d = Path.Combine(tasksRoot, $"newer-{i:D3}");
                Directory.CreateDirectory(d);
                string f = Path.Combine(d, "ui_messages.json");
                File.WriteAllText(f, $"[{{\"ts\":{now.AddDays(-2).ToUnixTimeMilliseconds()},\"type\":\"say\",\"say\":\"task\",\"text\":\"Old {i}\"}}]");
                File.SetLastWriteTimeUtc(f, now.AddDays(-2).UtcDateTime);
                Directory.SetLastWriteTimeUtc(d, now.AddMinutes(-i).UtcDateTime);
            }
            string activeOldDir = Path.Combine(tasksRoot, "active-old-dir");
            Directory.CreateDirectory(activeOldDir);
            string activeUi = Path.Combine(activeOldDir, "ui_messages.json");
            long tsNow = now.ToUnixTimeMilliseconds();
            File.WriteAllText(activeUi, $$"""
                [
                  {"ts": {{tsNow}}, "type": "say", "say": "task", "text": "Fix lock retry"},
                  {"ts": {{tsNow}}, "type": "say", "say": "api_req_started", "text": "{\"tokensIn\":null,\"tokensOut\":\"bad\",\"cost\":null}"},
                  {"ts": {{tsNow}}, "type": "say", "say": "api_req_started", "text": "{\"tokensIn\":300,\"tokensOut\":120,\"cost\":0.01}"}
                ]
                """);
            Directory.SetLastWriteTimeUtc(activeOldDir, now.AddDays(-10).UtcDateTime);
            File.SetLastWriteTimeUtc(activeUi, now.UtcDateTime);

            var reader = new LocalAgentStateReader();
            List<LocalAgentObservation> lockedScan;
            using (new FileStream(activeUi, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                lockedScan = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), now);
            }
            var unlockedObs = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), now)
                .FirstOrDefault(o => o.SessionId == "vscode:active-old-dir");

            var sessions = new AgentSessions();
            bool a1 = unlockedObs is not null && sessions.Apply(unlockedObs.ToNoticeMessage(), T0);
            var st1 = sessions.Find("cline", "vscode:active-old-dir");
            bool a2 = unlockedObs is not null && sessions.Apply(unlockedObs.ToNoticeMessage(), T0.AddSeconds(15));
            var st2 = sessions.Find("cline", "vscode:active-old-dir");

            var usageGate = new AgentUsageGate();
            long preTok = usageGate.Begin("claude\u0001s-reuse");
            usageGate.Invalidate("claude\u0001s-reuse");
            long newTok = usageGate.Begin("claude\u0001s-reuse");
            bool gateOk = newTok > preTok && usageGate.TryAccept("claude\u0001s-reuse", newTok) && !usageGate.TryAccept("claude\u0001s-reuse", preTok);

            var hwndSessions = new AgentSessions();
            hwndSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s-h", State = AgentSessionStates.Working, HostApp = "vscode", HostPid = 4200, HostHwnd = 98765, Workspace = @"D:\work\app", SourceKind = AgentSourceKinds.Hook }, T0);
            hwndSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s-h", State = AgentSessionStates.Idle, HostApp = "vscode", Workspace = @"D:\work\app", SourceKind = AgentSourceKinds.Extension, ReadOnly = true }, T0.AddSeconds(2));
            bool hwndOk = hwndSessions.Find("claude", "s-h") is { HostHwnd: 98765, HostSourceKind: AgentSourceKinds.Extension, HostHwndSourceKind: AgentSourceKinds.Hook };

            check("AgentV2 PR621 regressions: full transcript final usage, LocalQuota alignment, >64 dirs, lock retry, null JSON, local idempotency, privacy, token boundary, monotonic gate & hwnd provenance",
                bigUsage is { Model: "claude-opus-4", TokenInput: 700, TokenOutput: 100 }
                && remNoLocal is null && remOptInLocal == 80
                && !lockedScan.Any(o => o.SessionId == "vscode:active-old-dir")
                && unlockedObs is { TokenInput: 300, TokenOutput: 120 }
                && a1 && !a2 && st1 is { Turns.Count: 1 } && st2 is { Turns.Count: 1 } && st2.Since == st1.Since
                && AgentPrivacy.SafeSessionTitle("Secret", "Claude Code", "alice", true) == "Claude Code"
                && AgentPrivacy.TitleMatchesWorkspace("app - Visual Studio Code", "app", @"D:\work\app")
                && !AgentPrivacy.TitleMatchesWorkspace("app-test - Visual Studio Code", "app", @"D:\work\app")
                && gateOk && hwndOk);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }

    private static void PerformanceBudget(Action<string, bool> check)
    {
        var sessions = new AgentSessions();
        var swApply = Stopwatch.StartNew();
        for (int i = 0; i < 10_000; i++)
        {
            sessions.Apply(new NoticeMessage
            {
                Type = NoticeTypes.Agent,
                EventId = "perf-" + i,
                AppId = "claude",
                AppName = "Claude Code",
                Session = "s-" + (i % 200),
                State = (i % 4) switch { 0 => AgentSessionStates.Working, 1 => AgentSessionStates.Approval, 2 => AgentSessionStates.Working, _ => AgentSessionStates.Done },
                Title = i % 4 == 0 ? "task " + i : null,
                Context = "proj"
            }, T0.AddMilliseconds(i));
        }
        swApply.Stop();

        var swRead = Stopwatch.StartNew();
        int total = 0;
        for (int i = 0; i < 10_000; i++) total += sessions.All.Count;
        swRead.Stop();

        Console.WriteLine($"BENCH AgentV2: 10000 Apply={swApply.ElapsedMilliseconds}ms, 10000 CachedAll(200 sessions)={swRead.ElapsedMilliseconds}ms");
        check("AgentV2 Performance: 10k event ingest < 1500ms and 10k cached All reads < 100ms",
            total == 2_000_000 && swApply.ElapsedMilliseconds < 1500 && swRead.ElapsedMilliseconds < 100);
    }
}
