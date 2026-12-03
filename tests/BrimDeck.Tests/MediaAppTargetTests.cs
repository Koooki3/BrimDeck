using BrimDeck.Core;

internal static class MediaAppTargetTests
{
    internal static void Run(Action<string, bool> check)
    {
        check("Media session ids map to player process names",
            MediaAppTarget.ProcessName("cloudmusic.exe") == "cloudmusic" && MediaAppTarget.ProcessName("D:\\Tencent\\QQMusic\\QQMusic.exe") == "QQMusic"
            && MediaAppTarget.ProcessName("Chrome") == "chrome" && MediaAppTarget.ProcessName("MSEdge") == "msedge"
            && MediaAppTarget.ProcessName("foobar2000.exe") == "foobar2000"
            && MediaAppTarget.ProcessName("AppleInc.AppleMusicWin_nzyj5cx40ttqa!App") == "AMPLibraryAgent");
        check("An application id of the application's own choosing names no process",
            MediaAppTarget.ProcessName("BroNekoX.QueMusic") == "" && MediaAppTarget.ProcessName("Vendor.Product.Player") == ""
            && MediaAppTarget.ProcessName("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify") == "");
        // Issue #401: a session the panel names after QQ Music, NetEase or KuGou belongs to that player's connection, so it is
        // not listed a second time beside the connection's own entry with the same song.
        string Named(string id) => MediaAppTarget.DisplayName(id, _ => null);
        string[] qq = ["QQMusic.exe", @"D:\Tencent\QQMusic\QQMusic.exe", @"D:\Apps!\QQMusic.exe", "qqmusic.exe", "QQMusic", "Tencent.QQMusic"];
        check("Every session named after QQ Music belongs to QQ Music's connection",
            qq.All(id => Named(id) == "QQ 音乐" && MediaAppTarget.SessionOf(id, "QQMusic")));
        string[] netease = ["cloudmusic.exe", @"C:\Program Files\NetEase\CloudMusic\cloudmusic.exe", @"D:\Apps!\CloudMusic\cloudmusic.exe", "cloudmusic"];
        check("Every session named after NetEase or KuGou belongs to that player's connection",
            netease.All(id => Named(id) == "网易云音乐" && MediaAppTarget.SessionOf(id, "cloudmusic"))
            && Named("kugou") == "酷狗音乐" && MediaAppTarget.SessionOf("kugou", "kugou"));
        check("Another player's session stays its own",
            !MediaAppTarget.SessionOf("Chrome", "QQMusic") && !MediaAppTarget.SessionOf("MSEdge", "cloudmusic") && !MediaAppTarget.SessionOf("foobar2000.exe", "QQMusic")
            && !MediaAppTarget.SessionOf("Spotify.exe", "kugou") && !MediaAppTarget.SessionOf("cloudmusic.exe", "QQMusic") && !MediaAppTarget.SessionOf("QQMusic.exe", "kugou")
            && !MediaAppTarget.SessionOf("BroNekoX.QueMusic", "QQMusic")
            && MediaAppTarget.ProcessName(@"C:\Tools\NetEase\foobar2000.exe") == "foobar2000"
            && !MediaAppTarget.SessionOf(@"C:\Tools\NetEase\foobar2000.exe", "cloudmusic")
            && !MediaAppTarget.SessionOf(@"D:\Tools\QQMusic\foobar2000.exe", "QQMusic"));
        // A "!" in a folder's name does not make an executable's path a packaged id; a packaged id has no path separator.
        check("An executable's path names its process even when a folder's name has a \"!\"",
            MediaAppTarget.ProcessName(@"D:\Apps!\foobar2000.exe") == "foobar2000" && MediaAppTarget.ProcessName("D:/Apps!/foobar2000.exe") == "foobar2000"
            && MediaAppTarget.ProcessName("Vendor.Player_8wekyb3d8bbwe!Player.exe") == "" && MediaAppTarget.ProcessName(@"D:\Apps!\Player") == "");

        MediaAppProcess P(int pid, string name, string appId = "", string? family = null) => new(pid, name, family, appId);
        var queMusic = new MediaAppOwner(null, MediaAppTarget.ProcessName("BroNekoX.QueMusic"), "BroNekoX.QueMusic");
        check("A player is found by the id Windows resolves for its process, not by a name cut from the id",
            MediaAppTarget.Plays(queMusic, P(1, "QueMusic", "BroNekoX.QueMusic"))
            && !MediaAppTarget.Plays(queMusic, P(2, "BroNekoX")) && !MediaAppTarget.Plays(queMusic, P(3, "QueMusic", "Probe.Other.Player")));
        var browser = new MediaAppOwner(null, "chrome", "Chrome");
        check("A browser's audio process is found by its id or its executable",
            MediaAppTarget.Plays(browser, P(4, "chrome", "Chrome")) && MediaAppTarget.Plays(browser, P(5, "chrome"))
            && !MediaAppTarget.Plays(browser, P(6, "msedge", "MSEdge")));
        var foobar = new MediaAppOwner(null, MediaAppTarget.ProcessName("foobar2000.exe"), "foobar2000.exe");
        check("A player reporting its executable is found by its executable, not by the path id Windows derives",
            MediaAppTarget.Plays(foobar, P(7, "foobar2000", @"{6D809377-6AF0-444B-8957-A3773F02200E}\foobar2000\foobar2000.exe"))
            && !MediaAppTarget.Plays(foobar, P(8, "foobar")));
        var spotifyStore = new MediaAppOwner(null, MediaAppTarget.ProcessName("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"), "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify");
        check("A packaged player is found by its package, whichever of its processes plays",
            MediaAppTarget.Plays(spotifyStore, P(9, "Spotify", family: "SpotifyAB.SpotifyMusic_zpdnekdrzrea0"))
            && !MediaAppTarget.Plays(spotifyStore, P(10, "SpotifyAB")));
        check("A known process plays, and so do the other processes of its executable",
            MediaAppTarget.Plays(new(42, "cloudmusic", "cloudmusic.exe"), P(42, "cloudmusic"))
            && MediaAppTarget.Plays(new(42, "cloudmusic", "cloudmusic.exe"), P(43, "cloudmusic"))
            && !MediaAppTarget.Plays(new(42, "cloudmusic", "cloudmusic.exe"), P(44, "chrome")));

        IgnoredMediaApp[] ignored = [new("Chrome"), new("cloudmusic.exe"), new("kugou"), new("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify")];
        check("An ignored app's sessions are left out by their id",
            MediaAppTarget.Ignores(ignored, "chrome", "chrome") && MediaAppTarget.Ignores(ignored, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "")
            && !MediaAppTarget.Ignores(ignored, "MSEdge", "msedge") && !MediaAppTarget.Ignores(ignored, "SpotifyAB.Other_zpdnekdrzrea0!Spotify", ""));
        check("A player read through its own connection is left out by the process its ignored id names",
            MediaAppTarget.Ignores(ignored, "", "cloudmusic") && MediaAppTarget.Ignores(ignored, "", "kugou")
            && !MediaAppTarget.Ignores(ignored, "", "QQMusic") && !MediaAppTarget.Ignores([], "Chrome", "chrome"));
        check("An id of the application's own choosing is matched only by itself",
            MediaAppTarget.Ignores([new("BroNekoX.QueMusic")], "BroNekoX.QueMusic", "") && !MediaAppTarget.Ignores([new("BroNekoX.QueMusic")], "", "BroNekoX"));

        var settings = new DeckSettings { IgnoredMediaApps = [new(" Chrome ", "Google Chrome"), new("chrome", "Again"), new(""), null!] };
        settings.Normalize();
        var copy = settings.Copy(); copy.IgnoredMediaApps.Add(new("kugou"));
        check("Ignored apps are kept once each by id, and a settings copy keeps its own list",
            settings.IgnoredMediaApps is [{ AppId: "Chrome", Name: "Google Chrome" }] && copy.IgnoredMediaApps.Count == 2);

        string? Listed(string id) => id == "BroNekoX.QueMusic" ? "QueMusic" : null;
        check("A player is named by its well-known name, the name Windows lists it under, or its executable",
            MediaAppTarget.DisplayName("cloudmusic.exe", Listed) == "网易云音乐" && MediaAppTarget.DisplayName("Chrome", Listed) == "Google Chrome"
            && MediaAppTarget.DisplayName("BroNekoX.QueMusic", Listed) == "QueMusic" && MediaAppTarget.DisplayName("foobar2000.exe", Listed) == "foobar2000"
            && MediaAppTarget.DisplayName("Vendor.Product.Player", Listed) == "Vendor.Product.Player");
        check("QueMusic keeps its name when Windows lists none, so its local lyrics are found",
            MediaAppTarget.DisplayName("BroNekoX.QueMusic", _ => null) == "QueMusic");
        check("A packaged application id names its package family",
            new MediaAppOwner(null, "x", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify").PackageFamily == "SpotifyAB.SpotifyMusic_zpdnekdrzrea0"
            && new MediaAppOwner(null, "chrome", "Chrome").PackageFamily is null);

        MediaAppWindow W(int handle, int pid, string name, string title = "Window", bool visible = true, bool minimized = false, bool tool = false,
            bool owned = false, bool cloaked = false, string appId = "", string? family = null) =>
            new(handle, pid, name, family, appId, visible, minimized, tool, owned, cloaked, title);
        var chrome = new MediaAppOwner(null, "chrome", "Chrome");
        check("The topmost ordinary window of the player is chosen",
            MediaAppTarget.Choose(chrome, [W(1, 9, "notepad"), W(2, 5, "chrome"), W(3, 6, "chrome")])?.Handle == 2);
        check("Hidden, untitled, tool and owned windows are skipped",
            MediaAppTarget.Choose(chrome, [W(1, 5, "chrome", visible: false), W(2, 5, "chrome", title: ""), W(3, 5, "chrome", tool: true), W(4, 5, "chrome", owned: true), W(5, 5, "chrome")])?.Handle == 5);
        check("A minimized window is still a target", MediaAppTarget.Choose(chrome, [W(7, 5, "chrome", minimized: true)])?.Handle == 7);
        check("A window cloaked by the shell is chosen only without another",
            MediaAppTarget.Choose(chrome, [W(1, 5, "chrome", cloaked: true), W(2, 5, "chrome")])?.Handle == 2
            && MediaAppTarget.Choose(chrome, [W(1, 5, "chrome", cloaked: true)])?.Handle == 1);
        check("A player with only a tray icon has no target",
            MediaAppTarget.Choose(new(null, "cloudmusic", "cloudmusic.exe"), [W(1, 4, "cloudmusic", visible: false), W(2, 9, "chrome")]) is null);
        check("A known process id wins over the process name",
            MediaAppTarget.Choose(new(42, "cloudmusic", "cloudmusic.exe"), [W(1, 41, "cloudmusic"), W(2, 42, "cloudmusic")])?.Handle == 2);
        var spotify = new MediaAppOwner(null, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify");
        check("A packaged application is found by its window's id or its package family",
            MediaAppTarget.Choose(spotify, [W(1, 3, "ApplicationFrameHost", appId: "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify")])?.Handle == 1
            && MediaAppTarget.Choose(spotify, [W(2, 8, "Spotify", family: "SpotifyAB.SpotifyMusic_zpdnekdrzrea0")])?.Handle == 2
            && MediaAppTarget.Choose(spotify, [W(3, 8, "Spotify")]) is null);
        check("A player whose process carries its id is found by that id",
            MediaAppTarget.Choose(queMusic, [W(1, 3, "BroNekoX"), W(2, 4, "QueMusic", appId: "BroNekoX.QueMusic")])?.Handle == 2);
    }
}
