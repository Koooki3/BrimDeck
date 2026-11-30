using System.Text.Json;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

internal static class AgentApprovalButtonsTests
{
    public static void Run(Action<string, bool> check)
    {
        var input = JsonSerializer.Serialize(new
        {
            session_id = "s-buttons",
            hook_event_name = "PermissionRequest",
            tool_name = "Bash",
            tool_input = new { command = "git status" },
            permission_suggestions = new object[]
            {
                new { type = "addRules", behavior = "allow", destination = "projectSettings", rules = new[] { new { toolName = "Bash", ruleContent = "git status:*" } } },
                new { type = "addDirectories", directories = new[] { "D:/work/repo" }, destination = "session" },
                new { type = "setMode", mode = "acceptEdits", destination = "session" }
            }
        });
        using var doc = JsonDocument.Parse(input);
        var plan = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", doc.RootElement, chinese: true);
        var ask = plan.Ask!;

        var viaPipe = NoticeIntake.FromPipe(ask);
        check("Claude PermissionRequest with 3 suggestions keeps all 5 actions via pipe",
            viaPipe.Actions.Count == 5
            && viaPipe.Actions.Any(a => a.Key == AgentHook.AlwaysAllow + ":2"));

        var viaAgent = NoticeIntake.FromAgent(ask, "Ubuntu-26.04", agentIsServer: true);
        check("Claude PermissionRequest with 3 suggestions keeps all 5 actions via WSL agent",
            viaAgent.Actions.Count == 5
            && viaAgent.Actions.Any(a => a.Key == AgentHook.AlwaysAllow + ":2"));

        // Holding tool with 3 offers + Allow + Deny + Terminal = 6 actions: Terminal must not be truncated.
        var holdingAsk = new NoticeMessage
        {
            AppName = "Qoder IDE",
            ReplaceId = AgentKeysWire.For("qoder", "s-hold"),
            Wait = true,
            Holds = true,
            Actions =
            [
                new() { Key = AgentHook.Allow, Label = "Allow", Style = NoticeActionTypes.Primary },
                new() { Key = AgentHook.Deny, Label = "Deny" },
                new() { Key = AgentHook.AlwaysAllow, Label = "Offer 1" },
                new() { Key = AgentHook.AlwaysAllow + ":1", Label = "Offer 2" },
                new() { Key = AgentHook.AlwaysAllow + ":2", Label = "Offer 3" },
                new() { Key = AgentHook.Terminal, Label = "Handle in Qoder IDE" }
            ]
        };
        var held = NoticeIntake.FromPipe(holdingAsk);
        check("Holding tool approval with 3 offers keeps Terminal button (6 actions)",
            held.Actions.Count == 6
            && held.Actions[^1].Key == AgentHook.Terminal);

        // Plain non-agent CLI notice keeps the 4-button limit.
        var plainCli = new NoticeMessage
        {
            Title = "Build",
            Wait = true,
            Actions =
            [
                new() { Key = "a1", Label = "A1" },
                new() { Key = "a2", Label = "A2" },
                new() { Key = "a3", Label = "A3" },
                new() { Key = "a4", Label = "A4" },
                new() { Key = "a5", Label = "A5" },
                new() { Key = "a6", Label = "A6" }
            ]
        };
        check("Plain non-agent CLI notice keeps 4-button cap",
            NoticeIntake.FromPipe(plainCli).Actions.Count == 4);
    }
}
