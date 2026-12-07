using System.Text.Json;
using BrimDeck.Core;

internal static class SettingsStoreTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        var defaults = new DeckSettings();
        check("Borderless fullscreen classified independently", ScreenPolicy.Classify(false, true, false, true) == ScreenContext.Borderless);
        check("Auto-hidden taskbar does not turn captioned maximization into fullscreen", ScreenPolicy.Classify(false, true, true, true) == ScreenContext.Maximized);
        check("Exclusive mode wins over window shape", ScreenPolicy.Classify(true, false, true, true) == ScreenContext.Exclusive);
        defaults.Borderless = WindowBehavior.Normal;
        check("Fullscreen override independent", defaults.Behavior(ScreenContext.Borderless) == WindowBehavior.Normal && defaults.Behavior(ScreenContext.Exclusive) == WindowBehavior.Hide);
        defaults.SetEnabled(ProviderId.Codex, false);
        check("Provider toggles independent", defaults.Enabled(ProviderId.Claude) && !defaults.Enabled(ProviderId.Codex) && defaults.EnabledApps.Count == 1);
        defaults.Width = double.NaN; defaults.Height = 99999; defaults.OpenDelay = -10; defaults.Style = (CompactStyle)99; defaults.Normalize();
        check("Invalid settings clamped", double.IsFinite(defaults.Width) && defaults.Height < 99999 && defaults.OpenDelay == 0 && Enum.IsDefined(defaults.Style));
        var chosen = new DeckSettings { QuickSize = PanelSize.Spacious, Width = 1100 };
        chosen.SetEnabled(ProviderId.Cursor, false);
        check("Changing the provider count keeps the chosen panel width", chosen.Width == 1100 && chosen.QuickSize == PanelSize.Spacious);
        var moved = new DeckSettings(); var first = moved.Apps[0]; moved.Apps.RemoveAt(0); moved.Apps.Add(first);
        moved.Apps[0].ThemeColor = "ff8800"; moved.Apps[1].WarningColor = "#zzzzzz"; moved.Apps.Add(new AppEntry { QuotaSource = ProviderId.Codex, ThemeColor = "#000000" });
        moved.Normalize();
        check("Order and duplicate sources are kept while colors are normalized", moved.Apps.Select(app => app.QuotaSource).SequenceEqual([ProviderId.Codex, ProviderId.Antigravity, ProviderId.Cursor, ProviderId.Claude, ProviderId.Codex]) &&
            moved.Apps[0].ThemeColor == "#FF8800" && moved.Apps[1].WarningColor == "" && moved.Apps[1].Warning == AppPresets.WarningColor);
        var copied = moved.Copy(); copied.Apps[0].ThemeColor = "#123456";
        check("Copies do not share application entries", moved.Apps[0].ThemeColor == "#FF8800");
        var store = new SettingsStore(Path.Combine(root, "settings")); store.Save(moved);
        var loaded = store.Load();
        check("Settings roundtrip keeps order and colors", loaded.Apps.Select(app => app.QuotaSource).SequenceEqual(moved.Apps.Select(app => app.QuotaSource)) && loaded.Apps[0].ThemeColor == "#FF8800");
        File.WriteAllText(store.FilePath, "broken json");
        check("Corrupt settings recover visibly", store.Load().Style == CompactStyle.Notch && store.LoadWarning is not null);
        var unreadableCopies = Directory.GetFiles(store.DirectoryPath, "settings.unreadable-*.json");
        check("Corrupt settings are copied aside before defaults replace them", unreadableCopies.Length == 1 && File.ReadAllText(unreadableCopies[0]) == "broken json" &&
            store.LoadWarning!.Contains(Path.GetFileName(unreadableCopies[0])));
        var oldSettings = SettingsMigrations.Read("""{"Width":890,"Claude":false,"CodexHome":"obsolete","ClaudeHome":"obsolete","CursorDatabase":"obsolete","OnlineQuota":false}""");
        oldSettings.Normalize();
        var migrated = JsonSerializer.Serialize(oldSettings);
        check("Old switches migrate into the application list and are not written back", oldSettings.Width == 890 && !oldSettings.Enabled(ProviderId.Claude) && oldSettings.Enabled(ProviderId.Codex) &&
            migrated.Contains("\"Apps\"") && !migrated.Contains("\"Claude\"") && !migrated.Contains("Home") && !migrated.Contains("CursorDatabase") && !migrated.Contains("OnlineQuota"));
        var retired = SettingsMigrations.Read("""{"Apps":[{"QuotaSource":"claude","UsageSource":8},{"QuotaSource":"codex","UsageSource":9},{"QuotaSource":"claude","UsageSource":10}]}""");
        retired.Normalize();
        check("Retired split Claude statistics return to Claude while later sources keep their saved numbers",
            retired.Apps.Select(app => app.UsageSource).SequenceEqual([ProviderId.Claude, ProviderId.Claude, ProviderId.ZCode]));
    }
}
