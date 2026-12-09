using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core;

// The layered transparency settings (Compact/Expanded Surface, Rim, Content): opaque by default, clamped to their limits,
// migrated from legacy single SurfaceTransparency, and isolated per profile.
internal static class SurfaceTransparencyTests
{
    public static void Run(Action<string, bool> check)
    {
        var defaults = new DeckSettings();
        check("the surface, rim and content start opaque",
            defaults.CompactSurfaceTransparency == 0 && defaults.ExpandedSurfaceTransparency == 0
            && defaults.CompactRimTransparency == 0 && defaults.ExpandedRimTransparency == 0
            && defaults.CompactContentTransparency == 0 && defaults.ExpandedContentTransparency == 0
            && !defaults.SeeThrough);

        var old = JsonSerializer.Deserialize<DeckSettings>("{}")!; old.Normalize();
        check("a file without the setting keeps the surface opaque",
            old.CompactSurfaceTransparency == 0 && old.ExpandedSurfaceTransparency == 0 && !old.SeeThrough);

        var high = new DeckSettings
        {
            CompactSurfaceTransparency = 150, ExpandedSurfaceTransparency = 150,
            CompactRimTransparency = 120, ExpandedRimTransparency = 120,
            CompactContentTransparency = 95, ExpandedContentTransparency = 95
        };
        high.Normalize();
        var low = new DeckSettings
        {
            CompactSurfaceTransparency = -20, ExpandedSurfaceTransparency = -20,
            CompactRimTransparency = -15, ExpandedRimTransparency = -15,
            CompactContentTransparency = -5, ExpandedContentTransparency = -5
        };
        low.Normalize();
        check("the layered transparencies are held to their ranges",
            high.CompactSurfaceTransparency == DeckSettings.MaxSurfaceTransparency
            && high.ExpandedSurfaceTransparency == DeckSettings.MaxSurfaceTransparency
            && high.CompactRimTransparency == 100 && high.ExpandedRimTransparency == 100
            && high.CompactContentTransparency == DeckSettings.MaxContentTransparency
            && high.ExpandedContentTransparency == DeckSettings.MaxContentTransparency
            && low.CompactSurfaceTransparency == 0 && low.ExpandedSurfaceTransparency == 0
            && low.CompactRimTransparency == 0 && low.ExpandedRimTransparency == 0
            && low.CompactContentTransparency == 0 && low.ExpandedContentTransparency == 0);

        var kept = new DeckSettings
        {
            CompactSurfaceTransparency = 0, ExpandedSurfaceTransparency = 100,
            CompactRimTransparency = 0, ExpandedRimTransparency = 75,
            CompactContentTransparency = 15, ExpandedContentTransparency = 40
        };
        kept.Normalize();
        var imported = JsonSerializer.Deserialize<DeckSettings>(JsonSerializer.Serialize(kept.Copy()))!;
        imported.Normalize();
        check("independent layered settings preserve values through copy and JSON round trip",
            imported.SurfaceTransparencyOf(false) == 0 && imported.SurfaceTransparencyOf(true) == 100
            && imported.RimTransparencyOf(false) == 0 && imported.RimTransparencyOf(true) == 75
            && imported.ContentTransparencyOf(false) == 15 && imported.ContentTransparencyOf(true) == 40
            && imported.SeeThrough);

        var alt = new DeckProfile
        {
            Name = "Alt",
            Values = JsonNode.Parse("{\"CompactSurfaceTransparency\":35,\"ExpandedSurfaceTransparency\":35}")!.AsObject()
        };
        imported.Profiles.Add(alt);
        var shown = Profiles.For(imported, alt.Id);
        var switched = Profiles.Switch(imported, alt.Id);
        check("another profile uses its own layered transparencies",
            shown.CompactSurfaceTransparency == 35 && shown.ExpandedSurfaceTransparency == 35
            && switched.CompactSurfaceTransparency == 35 && switched.ExpandedSurfaceTransparency == 35
            && switched.ExpandedRimTransparency == 0);
        var back = Profiles.Switch(switched, imported.CurrentProfile);
        check("returning to the first profile restores its overrides",
            back.CompactSurfaceTransparency == 0 && back.ExpandedSurfaceTransparency == 100
            && back.CompactRimTransparency == 0 && back.ExpandedRimTransparency == 75
            && back.CompactContentTransparency == 15 && back.ExpandedContentTransparency == 40);
    }
}
