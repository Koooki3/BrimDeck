using System.IO;
using System.Runtime.InteropServices;
using Windows.Management.Deployment;

namespace BrimDeck.Native;

// Apple Music is a packaged (Store) application: its program under WindowsApps cannot be started by path, but the package's
// application entry can be started by its application user model id ("shell:AppsFolder\<id>"). The package is looked for by its
// name rather than by a fixed family name, which differs between the Store's regions.
internal static class AppleMusicInstall
{
    private static readonly object Gate = new();
    private static string? _cached;
    private static long _cachedAt = long.MinValue / 2;
    private static bool _checked;
    private const long CacheFor = 300_000;

    public static async Task<string?> FindAppUserModelIdAsync()
    {
        lock (Gate)
            if (_checked && Environment.TickCount64 - _cachedAt < CacheFor) return _cached;
        string? found = null;
        try
        {
            var manager = new PackageManager();
            foreach (var package in manager.FindPackagesForUser(""))
            {
                if (!package.Id.Name.StartsWith("AppleInc.AppleMusic", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var entry in await package.GetAppListEntriesAsync())
                {
                    if (string.IsNullOrWhiteSpace(entry.AppUserModelId)) continue;
                    found = entry.AppUserModelId;
                    break;
                }
                if (found is not null) break;
            }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or IOException or NotSupportedException or System.Security.SecurityException) { }
        lock (Gate) { _checked = true; _cachedAt = Environment.TickCount64; _cached = found; }
        return found;
    }
}
