using BrimDeck.Core;

internal static class WindowCompositionTests
{
    internal static void Run(Action<string, bool> check)
    {
        check("Composition: a plain theme drawn by the graphics card is composed by DWM",
            WindowComposition.Choose(null, liquid: false, hardware: true, remote: false) == WindowSurface.Composed);
        check("Composition: a liquid glass theme stays layered",
            WindowComposition.Choose("", liquid: true, hardware: true, remote: false) == WindowSurface.Layered);
        check("Composition: software drawing is layered, whatever the theme or the variable (DWM would show black)",
            WindowComposition.Choose(null, false, hardware: false, remote: false) == WindowSurface.Layered
            && WindowComposition.Choose("dwm", false, hardware: false, remote: false) == WindowSurface.Layered);
        check("Composition: a remote session is layered, whatever is forced",
            WindowComposition.Choose("dwm", false, hardware: true, remote: true) == WindowSurface.Layered
            && WindowComposition.Choose(null, false, hardware: true, remote: true) == WindowSurface.Layered);
        check("Composition: BRIMDECK_COMPOSITION=layered forces the layered window for a plain theme",
            WindowComposition.Choose("layered", false, true, false) == WindowSurface.Layered
            && WindowComposition.Choose("LAYERED", false, true, false) == WindowSurface.Layered);
        check("Composition: BRIMDECK_COMPOSITION=dwm forces DWM for a liquid glass theme",
            WindowComposition.Choose("dwm", true, true, false) == WindowSurface.Composed);
        check("Composition: any other value chooses by the theme",
            WindowComposition.Choose("auto", true, true, false) == WindowSurface.Layered
            && WindowComposition.Choose("auto", false, true, false) == WindowSurface.Composed);

        // A theme's rebuild is queued while every panel is closed; before it runs a panel opens (a hover, the hotkey) or a
        // preview starts. It waits for the panel to close, which asks again.
        var rebuild = new SurfaceRebuild();
        bool queued = rebuild.Ask(mismatch: true, urgent: false, open: false);
        bool ran = rebuild.Run(mismatch: true, urgent: false, open: true);
        bool again = rebuild.Ask(mismatch: true, urgent: false, open: false);
        check($"Composition: a rebuild queued while closed waits when a panel opened before it ran (queued {queued}, ran {ran}, asked again on close {again})",
            queued && !ran && again && rebuild.Run(true, false, false));

        // Software drawing asked while the theme's rebuild is queued: that run makes the open panel again, as urgent.
        rebuild = new SurfaceRebuild();
        rebuild.Ask(true, urgent: false, open: false);
        bool second = rebuild.Ask(true, urgent: true, open: true);
        check("Composition: an urgent change asked while a rebuild is queued joins it and runs open or not",
            !second && rebuild.Run(true, urgent: false, open: true));

        // The want went back before the run (a tier change undone, the theme chosen back): nothing is made again.
        rebuild = new SurfaceRebuild();
        rebuild.Ask(true, urgent: true, open: false);
        check("Composition: a queued rebuild no longer needed makes nothing", !rebuild.Run(mismatch: false, urgent: true, open: false));
        check("Composition: an open panel waits for a theme's rebuild", !new SurfaceRebuild().Ask(true, urgent: false, open: true));
    }
}
