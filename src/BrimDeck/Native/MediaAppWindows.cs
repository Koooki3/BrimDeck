using System.Runtime.InteropServices;
using System.Text;
using BrimDeck.Core;

namespace BrimDeck.Native;

// Finds and activates the playing application's top-level window, restoring its hidden main window or launching the
// application when it sits in the tray. This must run inside the click handler: the non-activating island may only hand
// the foreground to another window while it holds the input that was just clicked. Restarting a single-instance player
// loses that input across its own IPC, so a hidden main window is restored directly instead.
internal static class MediaAppWindows
{
    public static nint Find(MediaAppOwner owner) => MediaAppTarget.Choose(owner, Enumerate())?.Handle ?? 0;

    // Three steps, in order: bring the visible window forward; restore a hidden main window if the player hid itself to
    // the tray; launch the application as a last resort when no window of it is left at all. Restoring a hidden window
    // directly keeps the click's foreground permission and does not block the UI thread on process startup (which
    // stalled the cover's press animation).
    public static bool BringToFront(MediaAppOwner owner)
    {
        nint visible = Find(owner);
        if (visible != 0) return Activate(visible);
        nint hidden = FindHidden(owner);
        return hidden != 0 ? Activate(hidden) : Launch(owner);
    }

    // The main window a player hides when it goes to the tray: an ordinary, titled, main-sized top-level window that still
    // belongs to the player's process, in z-order. Helper windows (small, untitled, tool, owned or cloaked) are skipped.
    private static nint FindHidden(MediaAppOwner owner)
    {
        nint found = 0;
        EnumWindows((handle, _) =>
        {
            if (found != 0 || IsWindowVisible(handle)) return true;
            long style = (long)GetWindowLongPtr(handle, GwlExStyle);
            if ((style & WsExToolWindow) != 0 || GetWindow(handle, GwOwner) != 0) return true;
            var title = new StringBuilder(256);
            if (InternalGetWindowText(handle, title, title.Capacity) == 0) return true;
            var rect = new WindowRect();
            if (!GetWindowRect(handle, out rect) || rect.Right - rect.Left < 200 || rect.Bottom - rect.Top < 200) return true;
            DwmGetWindowAttribute(handle, DwmCloaked, out int cloaked, sizeof(int));
            if (cloaked != 0) return true;
            GetWindowThreadProcessId(handle, out uint pid);
            var process = AppIdentity.Describe((int)pid);
            string appId = AppIdOf(handle) is { Length: > 0 } own ? own : process.AppId;
            var window = new MediaAppWindow(handle, (int)pid, process.ProcessName, process.PackageFamily, appId,
                false, false, false, false, false, title.ToString());
            if (MediaAppTarget.Belongs(owner, window)) found = handle;
            return true;
        }, 0);
        return found;
    }

    // Starting the application is the fallback when no window of the player is left at all: a single-instance player
    // wakes from the tray and shows its window again. Packaged applications can only be started through the shell.
    private static bool Launch(MediaAppOwner owner)
    {
        try
        {
            bool packaged = owner.PackageFamily is not null || owner.AppId.Contains('!');
            // FindImage reports a missing image as "", which counts as no launch target: a packaged or id-only owner falls
            // back to shell:AppsFolder, and when neither an image nor an AppId exists there is nothing to launch.
            string path = packaged ? "" : AppIdentity.FindImage(owner, windows: false);
            string shell = packaged || path.Length == 0 && owner.AppId.Length > 0 ? @"shell:AppsFolder\" + owner.AppId : "";
            if (shell.Length == 0 && path.Length == 0) return false;
            nint result = shell.Length > 0
                ? ShellExecuteW(0, "open", shell, null, null, 1)
                : ShellExecuteW(0, "open", path, null, System.IO.Path.GetDirectoryName(path), 1);
            return result > 32;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.FileNotFoundException
            or System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return false;
        }
    }

    private static List<MediaAppWindow> Enumerate()
    {
        var windows = new List<MediaAppWindow>();
        var processes = new Dictionary<uint, MediaAppProcess>();
        EnumWindows((handle, _) =>
        {
            // The cheap tests first, so process and property lookups only run for ordinary visible windows. The title is read
            // from what Windows keeps: asking the window waits for an answer a suspended app's window never gives.
            if (!IsWindowVisible(handle) || GetWindow(handle, GwOwner) != 0 || InternalGetWindowText(handle, new StringBuilder(2), 2) == 0) return true;
            long style = (long)GetWindowLongPtr(handle, GwlExStyle);
            if ((style & WsExToolWindow) != 0) return true;
            GetWindowThreadProcessId(handle, out uint pid);
            if (!processes.TryGetValue(pid, out var process)) processes[pid] = process = AppIdentity.Describe((int)pid);
            DwmGetWindowAttribute(handle, DwmCloaked, out int cloaked, sizeof(int));
            var title = new StringBuilder(256); InternalGetWindowText(handle, title, title.Capacity);
            // A window without an id of its own belongs to the application its process is identified as (QueMusic sets
            // its id for the whole process).
            string appId = AppIdOf(handle) is { Length: > 0 } own ? own : process.AppId;
            windows.Add(new(handle, (int)pid, process.ProcessName, process.PackageFamily, appId, true, IsIconic(handle),
                false, false, cloaked != 0, title.ToString()));
            return true;
        }, 0);
        return windows;
    }

    public static bool Activate(nint handle)
    {
        if (handle == 0) return false;
        // ShowWindowAsync posts the show command without waiting for the window's thread, which a suspended player would
        // block. A minimized window needs SW_RESTORE; a merely hidden one uses SW_SHOW so a maximized window stays maximized.
        if (IsIconic(handle)) ShowWindowAsync(handle, SwRestore);
        else if (!IsWindowVisible(handle)) ShowWindowAsync(handle, SwShow);
        return SetForegroundWindow(handle);
    }

    // The AppUserModelID set on the window itself, which is how a packaged application's frame window names its application.
    private static string AppIdOf(nint handle)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(handle, ref iid, out var store) != 0) return "";
        try
        {
            var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            if (store.GetValue(ref key, out var value) != 0) return "";
            try { return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) ?? "" : ""; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private const int GwlExStyle = -20, SwRestore = 9, SwShow = 5, DwmCloaked = 14;
    private const uint GwOwner = 4;
    private const long WsExToolWindow = 0x80;
    private const ushort VtLpwstr = 31;
    private delegate bool EnumWindowsProc(nint handle, nint parameter);
    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct PropVariant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public nint Pointer; }
    [StructLayout(LayoutKind.Sequential)] private struct WindowRect { public int Left, Top, Right, Bottom; }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint handle);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint handle, uint command);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint handle, out WindowRect rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint handle, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int InternalGetWindowText(nint handle, StringBuilder text, int capacity);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint handle, out uint processId);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint handle, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint handle);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint handle, int attribute, out int value, int size);
    [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(nint handle, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint ShellExecuteW(nint hwnd, string operation, string file, string? parameters, string? directory, int showCmd);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
}
