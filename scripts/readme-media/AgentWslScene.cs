using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace ReadmeMedia;

// The "Agent" settings page with WSL distributions: nothing looked for yet and two distributions whose notices are off; tools found
// in one distribution while another is left out; a tool in a stopped distribution not read yet; the switch off; a long name; and
// the English words. The distributions, their tools and the hooks' states are made up here, so no WSL file is read and wsl.exe
// is not run. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task AgentWslScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);

        // distros: installed; enabled: notices on; found: WSL tools listed; installed: their hooks in place; stopped: not read yet.
        async Task Shot(string name, string[] distros, string[] enabled, WslAgentEntry[] found, string[] installed, string[] stopped,
            bool enabledOnly = true, string[]? windows = null, double height = 760, SettingsTheme theme = SettingsTheme.Light)
        {
            _settings.AgentHarnessesFound = [.. windows ?? []];
            _settings.AgentHarnessesSeen = [];
            _settings.NoticeWslDistros = [.. enabled];
            _settings.AgentWslFound = [.. found];
            _settings.AgentWslEnabledOnly = enabledOnly;
            await SettingsPage(name, 21, height: height, theme: theme, prepare: window =>
            {
                Program.SetField(window, "AgentHookState", (Func<AgentHarness, HookState>)(_ => HookState.Installed));
                Program.SetField(window, "AgentBrimPresent", (Func<bool>)(() => true));
                Program.SetField(window, "AgentWslDistros", (Func<IReadOnlyList<string>>)(() => distros));
                Program.SetField(window, "_agentsLooked", found.Length > 0 || windows is { Length: > 0 });
                var states = (Dictionary<string, HookState>)typeof(SettingsWindow).GetField("s_agentWslStates", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
                var brims = (Dictionary<string, bool>)typeof(SettingsWindow).GetField("s_agentWslHasBrim", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
                states.Clear(); brims.Clear();
                var checkedKeys = (HashSet<string>)Program.Field(window, "_agentWslChecked")!;
                var stoppedKeys = (HashSet<string>)Program.Field(window, "_agentWslStopped")!;
                foreach (var entry in found)
                {
                    checkedKeys.Add(entry.Key);
                    if (stopped.Contains(entry.Distro)) { stoppedKeys.Add(entry.Key); continue; }
                    states[entry.Key] = installed.Contains(entry.Key) ? HookState.Installed : HookState.Missing;
                    brims[entry.Key] = true;
                }
            });
        }

        WslAgentEntry claude = new("claude", "Ubuntu", "/home/alice"), codex = new("codex", "Ubuntu", "/home/alice"), arch = new("claude", "Arch", "/home/alice");
        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
        {
            string tail = theme == SettingsTheme.Light ? "light" : "dark";
            await Shot("agent-wsl-unlooked-" + tail, ["Ubuntu", "Debian"], [], [], [], [], theme: theme);
            await Shot("agent-wsl-found-" + tail, ["Ubuntu", "Debian", "Arch"], ["Ubuntu", "Arch"], [claude, codex, arch], [claude.Key], ["Arch"], windows: ["claude"], theme: theme);
        }
        await Shot("agent-wsl-switch-off", ["Ubuntu", "Debian"], [], [claude], [], [], enabledOnly: false);
        await Shot("agent-wsl-long", ["Ubuntu-24.04-Development-Workstation-With-A-Very-Long-Name", "Debian"], [], [], [], []);
        string language = Loc.Language;
        Loc.Use(Loc.English);
        await Shot("agent-wsl-found-en", ["Ubuntu", "Debian", "Arch"], ["Ubuntu", "Arch"], [claude, codex, arch], [claude.Key], ["Arch"], windows: ["claude"]);
        await Shot("agent-wsl-unlooked-en", ["Ubuntu", "Debian"], [], [], [], []);
        Loc.Use(language);
        _settings.NoticeWslDistros = []; _settings.AgentWslFound = []; _settings.AgentWslEnabledOnly = true; _settings.AgentHarnessesFound = [];
    }
}
