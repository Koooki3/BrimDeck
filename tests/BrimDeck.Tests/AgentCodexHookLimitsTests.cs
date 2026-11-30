using System.Text.Json.Nodes;
using BrimDeck.Core.Agents;

internal static class AgentCodexHookLimitsTests
{
    public static void Run(Action<string, bool> check)
    {
        var codex = AgentHarnesses.Find("codex")!;
        var json = AgentHarnesses.Installed(codex, null, @"C:\BrimDeck\brim.exe");
        var root = JsonNode.Parse(json!)!.AsObject();
        var hooks = root["hooks"]!.AsObject();

        JsonObject HandlerOf(string eventName)
            => hooks[eventName]!.AsArray()[0]!.AsObject()["hooks"]!.AsArray()[0]!.AsObject();

        var sessionEnd = HandlerOf("SessionEnd");
        check("Codex SessionEnd hook is synchronous and capped at 3s",
            sessionEnd["async"] is null
            && sessionEnd["timeout"]?.GetValue<int>() is > 0 and <= 3);

        var interrupt = HandlerOf("Interrupt");
        check("Codex Interrupt hook is capped at 3s and keeps async",
            interrupt["async"]?.GetValue<bool>() == true
            && interrupt["timeout"]?.GetValue<int>() is > 0 and <= 3);

        var sessionStart = HandlerOf("SessionStart");
        var stop = HandlerOf("Stop");
        check("Codex SessionStart and Stop keep async and 10s timeout",
            sessionStart["async"]?.GetValue<bool>() == true
            && sessionStart["timeout"]?.GetValue<int>() == 10
            && stop["async"]?.GetValue<bool>() == true
            && stop["timeout"]?.GetValue<int>() == 10);

        var permission = HandlerOf("PermissionRequest");
        check("Codex PermissionRequest keeps waiting timeout without async",
            permission["async"] is null
            && permission["timeout"]?.GetValue<int>() == AgentHarnesses.WaitingTimeoutSeconds);
    }
}
