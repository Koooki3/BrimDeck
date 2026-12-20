using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Native;
using BrimDeck.Protocol;

internal static class WindowsApprovalCheck
{
    internal static int Run(string dotnet, string fixture, IAppUpdateBackend updates)
    {
        var app = new App();
        app.InitializeComponent();
        var settings = new DeckSettings { Language = Loc.English, Animations = false, NoticeSoundVolume = 0, NoticesPage = true };
        settings.Normalize();
        var deck = app.UseOffscreen(settings, new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1032), 1);
        app.Updates = new AppUpdates(updates, app.Store.DirectoryPath);
        using var notices = app.Notices!;
        var agents = new AgentCenter(notices, new Pricing(app.Store.DirectoryPath));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(NoticeCenter).GetField("_enabled", flags)!.SetValue(notices, true);
        var handle = typeof(NoticeCenter).GetMethod("HandlePipeAsync", flags)!
            .CreateDelegate<Func<NoticeMessage, Task<NoticePipeServer.Answer>>>(notices);
        string pipeName = "BrimDeck-Codex-Test-" + Guid.NewGuid().ToString("N");
        using var pipe = new NoticePipeServer(handle, pipeName);
        pipe.Start();

        Process RunHook(string kind, string command, string turn = "current")
        {
            var launch = new ProcessStartInfo(dotnet)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
            };
            foreach (string arg in new[] { fixture, "hook", "codex" }) launch.ArgumentList.Add(arg);
            launch.Environment["BRIMDECK_TEST_PIPE"] = pipeName;
            var child = Process.Start(launch) ?? throw new InvalidOperationException("Could not start the isolated CLI.");
            var input = new Dictionary<string, string> { ["command"] = command };
            if (kind == "PermissionRequest") input["description"] = "Read repository status";
            child.StandardInput.Write(JsonSerializer.Serialize(new
            {
                hook_event_name = kind, session_id = "pipe-fixture", turn_id = turn, tool_name = "Bash", tool_input = input
            }));
            child.StandardInput.Close();
            return child;
        }

        try
        {
            using var pending = RunHook("PermissionRequest", "git status");
            bool sawPending = Until(() => notices.Hub.Notices.Any(n => n.SourcePresent)
                && agents.All.SingleOrDefault()?.State == AgentState.Approval);
            if (!Finished(pending) || !sawPending) return Failure("CLI approval did not reach the private pipe and notice handler");
            var notice = notices.Hub.Notices.Single(n => n.SourcePresent);
            notices.Attention.CanShow = _ => true;
            // The deck is offscreen. Put the real received card into the lane as if the deck were visible.
            notices.Attention.Submit(new AttentionItem { Lane = deck.NoticeLane, Kind = AttentionKind.Notice, Key = notice.Id,
                Level = NoticeLevel.Persistent, Payload = notice }, DateTimeOffset.UtcNow);
            notices.Withdraw("fixture-unused");
            if (!notices.Sounds.Looping) return Failure("approval did not request a sound loop");
            Console.WriteLine("PASS: Windows CLI approval reaches the real private-pipe handler, the card and loop request");

            foreach (var (command, turn) in new[] { ("git log", "current"), ("git status", "old") })
            {
                using var unrelated = RunHook("PostToolUse", command, turn);
                if (!Finished(unrelated) || agents.All.Single().State != AgentState.Approval || !notices.Sounds.Looping)
                    return Failure("an unrelated completion cleared a pending approval");
            }
            Console.WriteLine("PASS: a different command or an earlier turn preserves the approval and loop");

            using var complete = RunHook("PostToolUse", "git status");
            if (!Finished(complete) || agents.All.Single().State != AgentState.Working
                || notices.Attention.Current(deck.NoticeLane) is not null || notices.Sounds.Looping)
                return Failure("the matching CLI completion did not clear the session, card and loop");
            Console.WriteLine("PASS: matching Windows CLI completion clears the pending state, card and loop without an approval reply");
            return 0;
        }
        finally { deck.Close(); }
    }

    private static bool Finished(Process process)
    {
        if (!Until(() => process.HasExited))
        {
            process.Kill();
            process.WaitForExit(2000);
            return false;
        }
        return process.ExitCode == 0 && string.IsNullOrWhiteSpace(process.StandardOutput.ReadToEnd());
    }

    private static bool Until(Func<bool> ready)
    {
        var frame = new DispatcherFrame();
        var elapsed = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) => frame.Continue = !ready() && elapsed.Elapsed < TimeSpan.FromSeconds(6);
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        return ready();
    }

    private static int Failure(string message) { Console.Error.WriteLine("FAIL: " + message); return 1; }
}
