using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using BrimDeck.Core;

namespace BrimDeck;

// Moves the data while BrimDeck is closed: BrimDeck writes the request, starts itself with Switch and exits; this process waits
// for it to end, copies the files, checks every copy, switches to the new place, deletes the old files (unless kept) and opens
// BrimDeck again, which then says how it went. Anything that fails before the switch is taken back, and BrimDeck opens on the
// data where it was. Moving with BrimDeck closed means nothing writes while the files are copied.
internal static class DataMover
{
    public const string Switch = "--move-data";
    private static string MutexName => "Local\\BrimDeck.Moving." + Environment.UserName;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    // A move is under way: BrimDeck does not open meanwhile.
    public static bool Running
    {
        get
        {
            try { if (Mutex.TryOpenExisting(MutexName, out var mutex)) { mutex.Dispose(); return true; } }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return true; }
            return false;
        }
    }

    // Writes the request and starts the move; the caller exits BrimDeck once this returns true.
    public static bool Start(DataMoveRequest request)
    {
        try
        {
            Directory.CreateDirectory(DataHome.Default);
            File.WriteAllText(Path.Combine(DataHome.Default, DataHome.MoveRequestFile), JsonSerializer.Serialize(request with { Pid = Environment.ProcessId }, Json));
            File.Delete(Path.Combine(DataHome.Default, DataHome.MoveResultFile));
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Switch) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
    }

    // The result of the last move, taken once: the file goes as it is read.
    public static DataMoveResult? TakeResult()
    {
        string path = Path.Combine(DataHome.Default, DataHome.MoveResultFile);
        try
        {
            if (!File.Exists(path)) return null;
            var result = JsonSerializer.Deserialize<DataMoveResult>(File.ReadAllText(path), Json);
            File.Delete(path);
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { try { File.Delete(path); } catch (Exception) { } return null; }
    }

    // The move's own process (Program): returns its exit code.
    public static int Run()
    {
        // While this mutex exists BrimDeck does not open (Running); it is closed before BrimDeck is opened again.
        var mutex = new Mutex(true, MutexName, out bool first);
        if (!first) { mutex.Dispose(); return 1; }
        DataMoveResult? result = null;
        try
        {
            DataHome.Load();
            string requestPath = Path.Combine(DataHome.Default, DataHome.MoveRequestFile);
            DataMoveRequest? request;
            try { request = JsonSerializer.Deserialize<DataMoveRequest>(File.ReadAllText(requestPath), Json); File.Delete(requestPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { request = null; }
            if (request is null) return 1;
            Loc.Use(request.Language);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var window = new DataMoveWindow(Enum.TryParse<SettingsTheme>(request.Theme, out var theme) ? theme : SettingsTheme.System);
            var stop = new CancellationTokenSource();
            window.CancelRequested += stop.Cancel;
            app.Startup += (_, _) =>
            {
                window.Show();
                Task.Run(() => DataMoveJob.Run(request, window, Native.DiskSpace.FreeFor, WaitForExit, stop.Token)).ContinueWith(task =>
                {
                    result = task.IsCompletedSuccessfully ? task.Result : DataMoveJob.Failed(request, DataMove.Other, "", task.Exception?.GetBaseException().Message ?? "");
                    app.Dispatcher.BeginInvoke(() => { window.Close(); app.Shutdown(); });
                }, TaskScheduler.Default);
            };
            app.Run();
            try { File.WriteAllText(Path.Combine(DataHome.Default, DataHome.MoveResultFile), JsonSerializer.Serialize(result, Json)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return result?.Ok == true ? 0 : 1;
        }
        finally
        {
            mutex.ReleaseMutex(); mutex.Dispose();
            Reopen();
        }
    }

    // BrimDeck closes first; nothing is touched before it has.
    private static bool WaitForExit(int pid)
    {
        try { using var app = Process.GetProcessById(pid); return app.WaitForExit(TimeSpan.FromSeconds(60)); }
        catch (ArgumentException) { return true; }
        catch (InvalidOperationException) { return true; }
    }

    private static void Reopen()
    {
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory })?.Dispose(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }
}
