using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Native;

namespace BrimDeck;

// "Agent" (AgentsSettingsPage): finds the coding agents installed on this PC and turns each on or off, which adds BrimDeck's
// hooks to its settings or takes them out again. The tools' table says where each tool's approvals and questions are answered,
// and what is still to do once one is on (SettingsAgents.Tools.cs); the styles of the tools' notices and the way to connect a
// tool that is not listed follow (AgentStylesSection, OtherToolsSection).
public sealed partial class SettingsWindow
{
    internal const int AgentsSettingsPage = 21;
    // Why the last turning on (On) or off of a tool failed, by the tool's id, until the tool is turned on or off again or the tools
    // are looked for again.
    private readonly Dictionary<string, (bool On, string Reason)> _agentProblems = new(StringComparer.Ordinal);
    // Set once the user looked for the tools while this window is open: the page then says what was found.
    private bool _agentsLooked;

    // brim.exe beside BrimDeck (or the development router BRIMDECK_HOOK_BRIM names), as the hooks run it; the hooks need it, so
    // without it nothing can be turned on.
    private static string BrimFile => BrimCommand.HookFile;

    // Whether each tool's hooks are in place, whether brim.exe is there, and the change of a tool's hooks (on: install; null when
    // done, else why not). The rendering of this page for checking puts its own in their place, so that no file is read or written.
    internal Func<AgentHarness, HookState> AgentHookState = harness => AgentHookFiles.State(harness, AgentPaths.Current(), BrimFile);
    internal Func<bool> AgentBrimPresent = () => File.Exists(BrimFile);
    internal Func<AgentHarness, bool, string?> AgentHookChange = (harness, on)
        => on ? AgentHookFiles.Install(harness, AgentPaths.Current(), BrimFile) : AgentHookFiles.Uninstall(harness, AgentPaths.Current());

    private void AgentsSettings()
    {
        var intro = TextLine(Loc.T("开启后，岛上显示工具的会话状态，并在每轮对话完成时发出通知。审批与提问能否在岛上处理，见下表。",
            "Once a tool is turned on, the island shows its sessions’ state and tells you when a turn finishes. The table shows whether each tool’s approvals and questions can be answered on the island."), 12.5, TextSecondary);
        intro.TextWrapping = TextWrapping.Wrap; intro.Margin = new Thickness(0, 0, 0, 24);
        intro.Inlines.Add(new Run(" "));
        intro.Inlines.Add(InlineLink(Loc.T("使用说明 ↗", "How it works ↗"), Updates.GitHubUpdates.RepositoryUrl + Loc.T("/blob/main/docs/zh-CN/agents.md", "/blob/main/docs/en-US/agents.md")));
        _content.Children.Add(intro);

        bool brim = AgentBrimPresent();
        var found = S.AgentHarnessesFound.Select(AgentHarnesses.Find).OfType<AgentHarness>().ToList();
        var states = found.ToDictionary(h => h.Id, AgentHookState);
        // "重新查找" once there is a list to look again for; until then the empty table holds the button that looks.
        Button? again = null;
        if (found.Count > 0 || _agentsLooked)
        {
            again = ActionButton(Loc.T("重新查找", "Look again"), FindAgents);
            again.Style = (Style)FindResource("SettingsOutlineButton");
        }
        SectionTitle(Loc.T("本机的工具", "Tools on this PC"), again, () => Loc.T(
            $"支持：{SupportedAgents()}。\n不支持：{UnsupportedAgents()}。\n开启时在工具的设置文件中加入 Hooks，关闭时删除。",
            $"Supported: {SupportedAgents()}.\nNot supported: {UnsupportedAgents()}.\nOn adds hooks to the tool’s settings file; off removes them."));
        WatchAgents(found);
        var toolsBlock = Collect(() => AgentToolsGroup(found, states, brim));
        var toolsAnchor = Anchor("notices.agents.tools", toolsBlock);
        Panel.SetZIndex(toolsAnchor, 1);
        Target.Children.Add(toolsAnchor);

        var stylesBlock = Collect(() => AgentStylesSection([.. found.Where(h => states[h.Id] is HookState.Installed or HookState.Outdated)]));
        Target.Children.Add(Anchor("notices.agents.styles", stylesBlock));
        OtherToolsSection();
    }

    // Each name kept on one line where the list wraps ("TRAE CN" broke after "TRAE").
    private static string SupportedAgents() => AgentNames(AgentHarnesses.All.Select(h => h.Name));

    // The tools found but not supported: they are not listed, and are named here. Why each is not is in docs/agents.md.
    private static string UnsupportedAgents() => AgentNames(Loc.IsEnglish
        ? ["DeepSeek Harness", "QwenWork CN", "QwenWork"]
        : ["DeepSeek Harness", "千问办公", "QwenWork"]);

    private static string AgentNames(IEnumerable<string> names) => string.Join(Loc.T("、", ", "), names.Select(name => name.Replace(' ', ' ')));

    // Looks for the tools by their settings folders and program locations, and lists those found.
    private void FindAgents()
    {
        var paths = AgentPaths.Current();
        var found = AgentHarnesses.All.Where(h => AgentHarnesses.Detected(h, paths, p => File.Exists(p) || Directory.Exists(p))).Select(h => h.Id).ToList();
        _agentsLooked = true; _agentProblems.Clear(); _agentFlyout = null;
        Change(s => s.AgentHarnessesFound = found);
        ShowPage(AgentsSettingsPage);
    }

    // Turns each tool on (installs or updates its hooks) or off, then builds the page again with what each now has. A tool turned
    // on, updated or off has a session to report again before it counts as connected. one: the tool's own switch, whose steps
    // (what is left to do in the tool) open once it is on.
    private void TurnAgents(IEnumerable<AgentHarness> harnesses, bool on, bool one = false)
    {
        var changed = new List<string>();
        _agentFlyout = null;
        foreach (var harness in harnesses.ToList())
        {
            _agentProblems.Remove(harness.Id);
            if (AgentHookChange(harness, on) is { } failed) { _agentProblems[harness.Id] = (on, failed); continue; }
            changed.Add(harness.Id);
            if (one && on && harness.Steps.Count > 0) _agentFlyout = harness.Id;
        }
        if (changed.Count > 0 && S.AgentHarnessesSeen.Intersect(changed).Any()) Change(s => s.AgentHarnessesSeen.RemoveAll(changed.Contains));
        ShowPage(AgentsSettingsPage);
    }

    // The first report from a listed tool changes its status to "Connected". A list the user is choosing from
    // keeps its place until it closes, then the page can show the new status.
    private void WatchAgents(IReadOnlyList<AgentHarness> found)
    {
        if (found.Count == 0) return;
        string Seen() => string.Join(",", found.Where(h => S.AgentHarnessesSeen.Contains(h.Id)).Select(h => h.Id));
        string built = Seen();
        var watcher = new Border();
        var retry = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        void Check()
        {
            retry.Stop();
            if (!watcher.IsLoaded || _page != AgentsSettingsPage || Seen() == built) return;
            if (_shownPopups.Count > 0) retry.Start();
            else ShowPage(AgentsSettingsPage);
        }
        void Reported() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, Check);
        retry.Tick += (_, _) => Check();
        watcher.Loaded += (_, _) => { _app.AgentSeen += Reported; Check(); };
        watcher.Unloaded += (_, _) => { _app.AgentSeen -= Reported; retry.Stop(); };
        Target.Children.Add(watcher);
    }
}
