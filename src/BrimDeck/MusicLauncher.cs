using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

internal enum MusicPlayerKind { Netease, QqMusic, Kugou, SodaMusic, AppleMusic }

// A player the empty music page can open: a program file, or a packaged application's entry id (Apple Music). Its names are
// taken from the current language when the page is built, so a language change reaches the tiles too.
internal sealed record MusicPlayerTarget(MusicPlayerKind Kind, string? Executable, string? AppUserModelId)
{
    public bool IsStoreApp => AppUserModelId is not null;
}

internal readonly record struct MusicLaunchResult(bool Ok, string? Error);

// Finds the players installed on this PC once, and opens one when its tile is clicked. Opening is all it does: no playback
// command, no key press and no player state is touched, so the player decides whether it resumes what it played before.
internal static class MusicLauncher
{
    private static readonly object Gate = new();
    private static IReadOnlyList<MusicPlayerTarget>? _players;
    private static long _playersAt = long.MinValue / 2;
    private static Task<IReadOnlyList<MusicPlayerTarget>>? _loading;
    private static int _generation;
    private const long CacheFor = 300_000;

    public static Task<IReadOnlyList<MusicPlayerTarget>> DetectAsync()
    {
        lock (Gate)
        {
            if (_players is not null && Environment.TickCount64 - _playersAt < CacheFor) return Task.FromResult(_players);
            if (_loading is not null) return _loading;
            var done = new TaskCompletionSource<IReadOnlyList<MusicPlayerTarget>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _loading = done.Task;
            _ = LoadAsync(done, _generation);
            return done.Task;
        }
    }

    private static async Task LoadAsync(TaskCompletionSource<IReadOnlyList<MusicPlayerTarget>> done, int generation)
    {
        try
        {
            var players = await Task.Run(DetectAsyncCore).ConfigureAwait(false);
            lock (Gate)
            {
                if (generation == _generation) { _players = players; _playersAt = Environment.TickCount64; _loading = null; }
            }
            done.TrySetResult(players);
        }
        catch (Exception ex)
        {
            lock (Gate) if (generation == _generation) _loading = null;
            done.TrySetException(ex);
        }
    }

    private static async Task<IReadOnlyList<MusicPlayerTarget>> DetectAsyncCore()
    {
        var chosen = (Application.Current as App)?.Settings?.MusicPlayerPaths;
        var players = new List<MusicPlayerTarget>(5);
        if (PlayerPath(MusicPlayerKind.Netease, chosen, NeteaseProcess.FindInstalled) is { } netease)
            players.Add(new(MusicPlayerKind.Netease, netease, null));
        if (PlayerPath(MusicPlayerKind.QqMusic, chosen, QqMusicInstall.FindExecutable) is { } qq)
            players.Add(new(MusicPlayerKind.QqMusic, qq, null));
        if (PlayerPath(MusicPlayerKind.Kugou, chosen, () => KugouInstall.Find()?.Launcher) is { } kugou)
            players.Add(new(MusicPlayerKind.Kugou, kugou, null));
        if (PlayerPath(MusicPlayerKind.SodaMusic, chosen, SodaMusicInstall.FindExecutable) is { } soda)
            players.Add(new(MusicPlayerKind.SodaMusic, soda, null));
        string? apple = Chosen(chosen, MusicPlayerKind.AppleMusic);
        if (apple is null)
            try { apple = await AppleMusicInstall.FindAppUserModelIdAsync().ConfigureAwait(false); } catch { }
        if (apple is not null)
            players.Add(new(MusicPlayerKind.AppleMusic, null, apple));
        return players;
    }

    // A path chosen in settings takes the place of the detected one while its file is there; a file since moved or deleted
    // falls back to the detection, so a wrong path never hides a player that is installed.
    private static string? PlayerPath(MusicPlayerKind kind, IReadOnlyDictionary<string, string>? chosen, Func<string?> detect)
        => Chosen(chosen, kind) is { } path && File.Exists(path) ? path : TryFind(detect);

    // The path the user chose for this player, if any. Apple Music's is its application id, not a file.
    private static string? Chosen(IReadOnlyDictionary<string, string>? chosen, MusicPlayerKind kind)
        => chosen is not null && chosen.TryGetValue(kind.ToString(), out var path) && !string.IsNullOrWhiteSpace(path) ? path.Trim() : null;

    // What the automatic detection finds for one player, for the settings' path box: the player's program, or Apple Music's
    // application id. Null when nothing was found.
    public static Task<string?> FindPathAsync(MusicPlayerKind kind) => Task.Run(async () =>
    {
        switch (kind)
        {
            case MusicPlayerKind.Netease: return TryFind(NeteaseProcess.FindInstalled)?.Trim();
            case MusicPlayerKind.QqMusic: return TryFind(QqMusicInstall.FindExecutable)?.Trim();
            case MusicPlayerKind.Kugou: return TryFind(() => KugouInstall.Find()?.Launcher)?.Trim();
            case MusicPlayerKind.SodaMusic: return TryFind(SodaMusicInstall.FindExecutable)?.Trim();
            default:
                try { return (await AppleMusicInstall.FindAppUserModelIdAsync().ConfigureAwait(false))?.Trim(); } catch { return null; }
        }
    });

    // A path changed in settings is used from the next detection's start, not after the cache's five minutes.
    public static void Invalidate()
    {
        lock (Gate) { _generation++; _players = null; _playersAt = long.MinValue / 2; _loading = null; }
    }

    // The full name the tooltip and screen reader use, in the current language.
    public static string FullName(MusicPlayerKind kind) => kind switch
    {
        MusicPlayerKind.Netease => Loc.T("网易云音乐", "NetEase Cloud Music"),
        MusicPlayerKind.QqMusic => Loc.T("QQ 音乐", "QQ Music"),
        MusicPlayerKind.Kugou => Loc.T("酷狗音乐", "KuGou Music"),
        MusicPlayerKind.SodaMusic => Loc.T("汽水音乐", "Soda Music"),
        _ => "Apple Music"
    };

    // One player's installation being unreadable must not hide the others.
    private static string? TryFind(Func<string?> find)
    {
        try { return find(); }
        catch { return null; }
    }

    // The player's own icon, built into the application. Read once and kept frozen, so the page can hand it to every rebuild.
    public static ImageSource? Art(MusicPlayerKind kind)
    {
        int index = (int)kind;
        lock (ArtGate)
        {
            if (ArtLoaded[index]) return ArtCache[index];
            ArtLoaded[index] = true;
            string name = kind switch { MusicPlayerKind.Netease => "netease", MusicPlayerKind.QqMusic => "qqmusic", MusicPlayerKind.Kugou => "kugou", MusicPlayerKind.SodaMusic => "sodamusic", _ => "applemusic" };
            try
            {
                using var stream = typeof(MusicLauncher).Assembly.GetManifestResourceStream("BrimDeck.MusicPlayers." + name + ".png");
                if (stream is null) return null;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return ArtCache[index] = image;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                return null;
            }
        }
    }

    private static readonly object ArtGate = new();
    private static readonly ImageSource?[] ArtCache = new ImageSource?[5];
    private static readonly bool[] ArtLoaded = new bool[5];

    public static Task<MusicLaunchResult> LaunchAsync(MusicPlayerTarget player) => Task.Run(() =>
    {
        try
        {
            if (player.AppUserModelId is { Length: > 0 } aumid)
            {
                // A packaged application starts through the shell's Apps folder, never by its program file.
                var shell = new ProcessStartInfo(@"shell:AppsFolder\" + aumid) { UseShellExecute = true };
                using var started = Process.Start(shell);
                return new(true, null);
            }
            if (player.Executable is not { Length: > 0 } path || !File.Exists(path))
                return new(false, Loc.T("找不到播放器程序。", "The player's program could not be found."));
            var info = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path) };
            using var process = Process.Start(info);
            return process is null ? new MusicLaunchResult(false, Loc.T("系统没有启动该程序。", "Windows did not start the program.")) : new(true, null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException or IOException
            or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new MusicLaunchResult(false, ex.Message);
        }
    });
}