using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace BrimDeck.Native;

// 汽水音乐在安装根目录放一个启动器 (SodaMusicLauncher.exe),真正的程序在它下面的版本目录 (launcher_config.json 的
// cur_path 指到它),版本更新只换版本目录。卸载条目把启动器写成 DisplayIcon,无论版本怎么变它都在根目录上,所以启动器
// 是打开的入口;运行中的进程作第二种来源。安装目录是安装时选的 (可以不默认到 Program Files),常见目录只是兜底。
internal static class SodaMusicInstall
{
    private static readonly string[] Executables = ["SodaMusicLauncher.exe", "SodaMusic.exe"];

    public static string? FindExecutable()
    {
        try
        {
            foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.LocalMachine, RegistryView.Registry64) })
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                if (FromUninstall(root) is { } listed) return listed;
            }
            // Started by the user already: the running process knows where it lives, whatever the records say.
            if (Running() is { } running) return running;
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
            // One entry that cannot be read (another program's, refused by its ACL) is skipped: the running program and the
            // folders looked at after this list still name Soda Music.
            try
            {
                using var entry = uninstall.OpenSubKey(name);
                if (entry?.GetValue("DisplayName") is not string display) continue;
                if (!display.Contains("SodaMusic", StringComparison.OrdinalIgnoreCase) && !display.Contains("汽水", StringComparison.OrdinalIgnoreCase)) continue;
                if (Checked(entry.GetValue("DisplayIcon") as string) is { } icon) return icon;
                if (entry.GetValue("InstallLocation") is string { Length: > 0 } folder)
                    foreach (var executable in Executables)
                        if (Checked(Located(folder, executable)) is { } located) return located;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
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
            foreach (var folder in new[] { "SodaMusic", "Soda Music" })
                foreach (var executable in Executables)
                    if (Checked(Path.Combine(root, folder, executable)) is { } found) return found;
        }
        return null;
    }

    private static string Located(string folder, string executable)
        => Path.Combine(folder.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), executable);

    // A value that names one of Soda Music's programs and whose file is there; the entry's icon offset (",0") and a command's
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

    // The program that path names, when it is one of Soda Music's and its file is there.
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