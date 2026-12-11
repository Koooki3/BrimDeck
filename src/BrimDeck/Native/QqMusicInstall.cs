using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace BrimDeck.Native;

// QQ Music keeps no single documented place for its installation. Its installer writes an uninstall entry, it registers the
// qqmusic:// handler, it may be running, and the common folders cover a machine where the entry is missing. Its versions have
// not always used the same executable name, so every place is checked for each known name rather than for QQMusic.exe alone.
internal static class QqMusicInstall
{
    private static readonly string[] Executables = ["QQMusic.exe", "QQMusicQ.exe", "qqmusicex.exe"];
    private static readonly string[] ProtocolClasses = ["qqmusic", "QQMusic"];

    public static string? FindExecutable()
    {
        try
        {
            // The installer's own record is the most exact: it names the program it installed and the folder it went into.
            foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.LocalMachine, RegistryView.Registry64) })
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                if (FromUninstall(root) is { } listed) return listed;
                if (FromTencentKey(root) is { } registered) return registered;
            }
            // The handler remains when the uninstall entry is missing; its command names the same program.
            foreach (var name in ProtocolClasses)
            {
                using var handler = Registry.ClassesRoot.OpenSubKey(name + @"\shell\open\command");
                if (Checked(handler?.GetValue(null) as string) is { } handled) return handled;
            }
            // Started by the user already: the running process knows where it lives, whatever the records say.
            if (Running() is { } running) return running;
            // Last, the folders the installer uses by default.
            return FromCommonFolders();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    private static string? FromUninstall(RegistryKey root)
    {
        using var uninstall = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
        if (uninstall is null) return null;
        foreach (var name in uninstall.GetSubKeyNames())
        {
            // One entry that cannot be read (another program's, refused by its ACL) is skipped: the entries after it, and the
            // records looked at after this list, still name QQ Music.
            try
            {
                using var entry = uninstall.OpenSubKey(name);
                if (entry?.GetValue("DisplayName") is not string display) continue;
                if (!display.Contains("QQ音乐", StringComparison.OrdinalIgnoreCase) && !display.Contains("QQMusic", StringComparison.OrdinalIgnoreCase)) continue;
                if (Checked(entry.GetValue("DisplayIcon") as string) is { } icon) return icon;
                if (entry.GetValue("InstallLocation") is string { Length: > 0 } folder)
                    foreach (var executable in Executables)
                        if (Checked(Located(folder, executable)) is { } located) return located;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return null;
    }

    // Tencent's own records, for the builds that do not write the uninstall entry.
    private static string? FromTencentKey(RegistryKey root)
    {
        foreach (var path in new[] { @"Software\Tencent\QQMusic", @"Software\Tencent\QQMusicQ" })
        {
            using var key = root.OpenSubKey(path);
            if (key is null) continue;
            foreach (var name in new[] { "InstallPath", "InstallLocation", "AppPath", "Path" })
            {
                if (key.GetValue(name) is not string { Length: > 0 } folder) continue;
                foreach (var executable in Executables)
                    if (Checked(Located(folder, executable)) is { } located) return located;
            }
        }
        return null;
    }

    private static string? Running()
    {
        if (!ProcessSnapshot.Any(KnownName)) return null;
        foreach (var executable in Executables)
        {
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable));
            try
            {
                foreach (var process in processes)
                {
                    string? path;
                    try { path = process.MainModule?.FileName; }
                    catch (Win32Exception) { continue; }
                    catch (InvalidOperationException) { continue; }
                    if (Checked(path) is { } running) return running;
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        return null;
    }

    private static string? FromCommonFolders()
    {
        string?[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
        ];
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root)) continue;
            foreach (var folder in new[] { @"Tencent\QQMusic", @"Tencent\QQMusicQ", "QQMusic", "QQMusicQ" })
                foreach (var executable in Executables)
                    if (Checked(Path.Combine(root, folder, executable)) is { } found) return found;
        }
        return null;
    }

    private static string Located(string folder, string executable)
        => Path.Combine(folder.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), executable);

    // A value that names one of QQ Music's programs and whose file is there; the entry's icon offset (",0") and a command's
    // arguments are cut away first.
    private static string? Checked(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (value.StartsWith('"'))
        {
            int end = value.IndexOf('"', 1);
            value = end > 0 ? value[1..end] : value.Trim('"');
        }
        else
        {
            int comma = value.LastIndexOf(',');
            if (comma > 0 && int.TryParse(value[(comma + 1)..].Trim(), out _)) value = value[..comma];
            value = value.Trim().Trim('"');
            // A bare value may be the program's path (one whose folder is named with ".exe" in it) or a command with arguments:
            // the whole value is taken when it names the program, and only a command is cut at its program.
            if (At(value) is { } whole) return whole;
            int exe = value.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exe >= 0) value = value[..(exe + 4)];
            value = value.Trim().Trim('"');
        }
        return At(value);
    }

    // The program that path names, when it is one of QQ Music's and its file is there.
    private static string? At(string value)
    {
        if (value.Length == 0) return null;
        try { value = Path.GetFullPath(value); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        foreach (var executable in Executables)
            if (string.Equals(Path.GetFileName(value), executable, StringComparison.OrdinalIgnoreCase) && File.Exists(value)) return value;
        return null;
    }

    private static bool KnownName(ReadOnlySpan<char> name)
    {
        foreach (var executable in Executables)
            if (name.Equals(executable, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
