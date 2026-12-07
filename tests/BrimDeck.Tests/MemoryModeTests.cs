using System.Text.Json;
using BrimDeck.Core;

// The three memory modes (MemoryPlan) and the switch they replaced (SettingsMigrations.MemoryModeFromSwitch).
internal static class MemoryModeTests
{
    public static void Run(Action<string, bool> check)
    {
        check("Memory modes: a new file takes the balanced mode", new DeckSettings().MemoryMode == MemoryMode.Balanced
            && SettingsMigrations.Read("""{"AppVersion":"1.3.0"}""").MemoryMode == MemoryMode.Balanced);
        check("Memory modes: freeing memory when idle becomes the saver mode",
            SettingsMigrations.Read("""{"AppVersion":"1.3.0","TrimMemoryWhenIdle":true}""").MemoryMode == MemoryMode.Saver
            && SettingsMigrations.Read("""{"AppVersion":"1.2.5","TrimMemoryWhenIdle":true}""").MemoryMode == MemoryMode.Saver);
        check("Memory modes: the switch turned off becomes the balanced mode",
            SettingsMigrations.Read("""{"AppVersion":"1.3.0","TrimMemoryWhenIdle":false}""").MemoryMode == MemoryMode.Balanced);
        check("Memory modes: a saved mode wins over the old switch written beside it",
            SettingsMigrations.Read("""{"AppVersion":"1.3.0","TrimMemoryWhenIdle":true,"MemoryMode":2}""").MemoryMode == MemoryMode.Smooth);
        check("Memory modes: an unknown mode falls back to balanced",
            SettingsMigrations.Read("""{"AppVersion":"1.3.0","MemoryMode":9}""").MemoryMode == MemoryMode.Balanced);

        var smooth = new DeckSettings { MemoryMode = MemoryMode.Smooth };
        var written = JsonSerializer.Serialize(smooth);
        var again = SettingsMigrations.Read(written);
        check("Memory modes: the mode is saved, and the old switch written to match it for older versions",
            again.MemoryMode == MemoryMode.Smooth && written.Contains("\"TrimMemoryWhenIdle\":false")
            && JsonSerializer.Serialize(new DeckSettings { MemoryMode = MemoryMode.Saver }).Contains("\"TrimMemoryWhenIdle\":true"));

        var (saver, balanced, fluent) = (MemoryPlan.For(MemoryMode.Saver), MemoryPlan.For(MemoryMode.Balanced), MemoryPlan.For(MemoryMode.Smooth));
        check("Memory modes: Saver/Balanced trim on idle and scale linger/release/cache aggressiveness across modes",
            saver.TrimWhenIdle && balanced.TrimWhenIdle && !fluent.TrimWhenIdle
            && saver.TrimAfter < balanced.TrimAfter && saver.TrimEvery < balanced.TrimEvery
            && saver.ReadingsLinger < balanced.ReadingsLinger && balanced.ReadingsLinger < fluent.ReadingsLinger && fluent.ReadingsLinger <= TimeSpan.FromMinutes(1)
            && saver.ReleaseAfter >= TimeSpan.FromSeconds(30) && saver.ReleaseAfter < balanced.ReleaseAfter && balanced.ReleaseAfter < fluent.ReleaseAfter
            && saver.MediaLinger == TimeSpan.Zero && saver.MediaLinger < balanced.MediaLinger && balanced.MediaLinger < fluent.MediaLinger
            && saver.RecentCovers < balanced.RecentCovers && balanced.RecentCovers < fluent.RecentCovers);
        check("Memory modes: only Smooth, which does not trim, checks the heap for unused room while collapsed",
            fluent.TidyEvery is { } tidy && tidy > TimeSpan.Zero && saver.TidyEvery is null && balanced.TidyEvery is null
            && fluent.DeepReleaseIdle is { } deep && deep > TimeSpan.Zero && saver.DeepReleaseIdle is null && balanced.DeepReleaseIdle is null);

        // TrimDue schedule: initial startup trim in all modes, smooth stops after, quiet stretch after use, periodic repeat when idle.
        var used = new DateTime(2026, 11, 10, 9, 0, 0, DateTimeKind.Utc);
        check("Memory modes: initial startup trim runs once in every mode and Smooth stops trimming afterward",
            saver.TrimDue(used, null) == used + saver.TrimAfter && balanced.TrimDue(used, null) == used + MemoryPlan.OwedAfter
            && fluent.TrimDue(used, null) == used + MemoryPlan.OwedAfter && saver.TrimAfter < MemoryPlan.OwedAfter && MemoryPlan.OwedAfter < balanced.TrimAfter
            && fluent.TrimDue(used, used) is null && fluent.TrimDue(used.AddHours(1), used) is null);
        check("Memory modes: TrimDue waits the quiet stretch after use and repeats every period while idle",
            balanced.TrimDue(used, used.AddHours(-1)) == used + balanced.TrimAfter && saver.TrimDue(used, used.AddHours(-1)) == used + saver.TrimAfter
            && balanced.TrimDue(used, used.AddMinutes(4)) == used.AddMinutes(4) + balanced.TrimEvery
            && saver.TrimDue(used, used.AddMinutes(4)) == used.AddMinutes(4) + saver.TrimEvery
            && balanced.TrimDue(used.AddMinutes(13), used.AddMinutes(4)) == used.AddMinutes(13) + balanced.TrimAfter);

        check("Memory modes: Saver polls collapsed row every 2s, drops monitor extras, and Smooth enables caches/warm-up",
            saver.ReadingSeconds(1, pageOpen: false) == 2 && saver.ReadingSeconds(1, pageOpen: true) == 1 && balanced.ReadingSeconds(1, pageOpen: false) == 1
            && !saver.LingerExtras && balanced.LingerExtras && fluent.LingerExtras && saver.PointerFarMilliseconds > balanced.PointerFarMilliseconds
            && fluent.KeepCaches && fluent.WarmAtStart && !balanced.KeepCaches && !balanced.WarmAtStart
            && !saver.KeepCaches && !saver.WarmAtStart);
    }
}
