using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using BrimDeck.Native;

namespace BrimDeck;

// What closes the planner's event form and the panel around it (issue 326: the form, then the panel, closed with the pointer on
// them). Written only from the form's opening until a while after it closes, to planner-trace.log in the data folder (a full file is
// moved to planner-trace.1.log): each event with the foreground app, whether the panel is active, the pointer and, for a closing,
// the calls that led to it. Nothing is written while no form is open.
internal static class PlannerTrace
{
    private static readonly TimeSpan After = TimeSpan.FromSeconds(15);
    private const long Limit = 262144;
    private static bool _open, _headed;
    private static DateTime _until;

    public static bool Watching => _open || DateTime.UtcNow < _until;

    public static void FormOpened(string what) { _open = true; Note("form opened: " + what); }

    // why: who closed it; the calls behind it are written too.
    public static void FormClosed(string why)
    {
        if (!_open) return;
        Note("form closed: " + why, stack: true);
        _open = false;
        _until = DateTime.UtcNow + After;
    }

    public static void Note(string what, bool stack = false)
    {
        if (!Watching) return;
        try
        {
            var line = new StringBuilder();
            line.Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append("  ").Append(what);
            line.Append(" | fg=").Append(Foreground());
            var cursor = WindowsHost.Cursor();
            line.Append(" | cursor=").Append((int)cursor.X).Append(',').Append((int)cursor.Y);
            if (stack) line.Append(" | by ").Append(Calls());
            Write(line.ToString());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    // The foreground window's process and class (no title).
    private static string Foreground()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return "none";
        GetWindowThreadProcessId(window, out var pid);
        string name = pid == Environment.ProcessId ? "BrimDeck" : AppIdentity.NameAndPath((int)pid).Name is { Length: > 0 } found ? found : "pid " + pid;
        var type = new StringBuilder(64);
        GetClassName(window, type, type.Capacity);
        return $"{name} ({type})" + (IsZoomed(window) ? " maximized" : "");
    }

    // BrimDeck's own calls that led here, nearest first.
    private static string Calls()
    {
        var frames = new StackTrace(2, false).GetFrames();
        var names = new List<string>();
        foreach (var frame in frames)
        {
            if (frame.GetMethod() is not { DeclaringType: { } type } method || type.Namespace?.StartsWith("BrimDeck", StringComparison.Ordinal) != true) continue;
            if (type == typeof(PlannerTrace)) continue;
            names.Add(type.Name + "." + method.Name);
            if (names.Count == 14) break;
        }
        return string.Join(" < ", names);
    }

    private static void Write(string line)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BrimDeck");
        var file = Path.Combine(folder, "planner-trace.log");
        try
        {
            Directory.CreateDirectory(folder);
            if (File.Exists(file) && new FileInfo(file).Length >= Limit) File.Move(file, Path.Combine(folder, "planner-trace.1.log"), true);
            if (!_headed)
            {
                _headed = true;
                var version = typeof(PlannerTrace).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
                File.AppendAllText(file, $"---- BrimDeck {version}, {DateTime.Now:yyyy-MM-dd} ----" + Environment.NewLine);
            }
            File.AppendAllText(file, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32")] private static extern bool IsZoomed(IntPtr window);
}
