using System.IO;
using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;

namespace BrimDeck;

// The data folder at start (About › 数据存储): one the user moved the data to that cannot be reached now (a drive not plugged
// in) is asked about before anything is read, so BrimDeck never starts an empty copy in its place. And the uninstaller's removal
// of data that was moved out of the default folder.
internal static class DataStartup
{
    public const string DeleteSwitch = "--delete-data";

    // True when BrimDeck may start: the data folder is there, or the user went back to the default one.
    public static bool Reachable()
    {
        while (DataHome.Places.Root is { } root && !There(root))
        {
            var dialog = new DataUnavailableDialog(root);
            dialog.ShowModal();
            switch (dialog.Choice)
            {
                case DataUnavailableDialog.Answer.Retry: continue;
                case DataUnavailableDialog.Answer.Default:
                    try { DataHome.Save(DataHome.Places with { Root = null }); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
                    return true;
                default: return false;
            }
        }
        return true;
    }

    private static bool There(string folder)
    {
        try { return Directory.Exists(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // The uninstaller, deleting user data: the data folder and the parts kept elsewhere go (each a folder BrimDeck made for
    // itself, or only the part's own names in it); the default folder is the uninstaller's to delete.
    public static int DeleteMoved(string defaultFolder)
    {
        DataHome.UseDefault(defaultFolder);
        var places = DataHome.Load();
        bool all = true;
        foreach (var (part, folder) in places.Parts)
        {
            if (!There(folder)) continue;
            all &= DataMove.Delete(folder, DataHome.Names(part)).Count == 0;
            DataMove.RemoveIfEmpty(folder);
        }
        if (places.Root is { } root && There(root) && !DataHome.Same(root, defaultFolder))
        {
            all &= DataMove.Delete(root, DataMove.Entries(root, null, DataHome.StaysHome)).Count == 0;
            DataMove.RemoveIfEmpty(root);
        }
        return all ? 0 : 1;
    }
}

// Asked at start when the data folder cannot be reached: try again, go back to the default folder, or leave BrimDeck closed.
internal sealed class DataUnavailableDialog : ControlDialog
{
    public enum Answer { Exit, Default, Retry }
    public Answer Choice { get; private set; } = Answer.Exit;

    public DataUnavailableDialog(string root) : base(SettingsTheme.System, LocalizedTitle())
    {
        ShowInTaskbar = true;
        string drive = Path.GetPathRoot(root) ?? "";
        bool noDrive = drive.Length > 0 && !Directory.Exists(drive);
        Add(noDrive
            ? Loc.T($"BrimDeck 的数据保存在 {root}，但现在找不到 {drive.TrimEnd('\\').TrimEnd(':')} 盘，可能是移动硬盘没有接入或网络位置没有连接。为避免在别处生成一份空白数据，BrimDeck 暂不启动。",
                $"BrimDeck keeps its data in {root}, but drive {drive.TrimEnd('\\')} cannot be found now. A removable drive may be unplugged, or a network location disconnected. BrimDeck does not start, so that no empty data is made elsewhere.")
            : Loc.T($"BrimDeck 的数据保存在 {root}，但现在找不到这个文件夹。为避免在别处生成一份空白数据，BrimDeck 暂不启动。",
                $"BrimDeck keeps its data in {root}, but this folder cannot be found now. BrimDeck does not start, so that no empty data is made elsewhere."), 14, 13, Palette.Primary);
        var notice = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 16, 0, 0), Background = UI.Brush(Palette.Inset) };
        notice.Child = Text(Loc.T($"选择“改回默认位置”后，BrimDeck 使用 {DataHome.Default} 中的数据；那里没有数据时，从初始设置开始。{root} 中的数据不会改动，可以之后在“关于”页重新选择它。",
            $"With \"Use the default place\", BrimDeck uses the data in {DataHome.Default}, starting from the initial settings if there is none. The data in {root} is left as it is; you can choose it again later on the About page."), 12, Palette.Secondary);
        Body.Children.Add(notice);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        Button Make(string text, Answer answer, bool primary)
        {
            var button = new Button { Content = text, Style = (Style)FindResource(primary ? "ControlDialogPrimaryButton" : "ControlDialogButton"), Margin = new Thickness(10, 0, 0, 0) };
            button.Click += (_, _) => { Choice = answer; Close(); };
            buttons.Children.Add(button);
            return button;
        }
        var exit = Make(Loc.T("退出", "Exit"), Answer.Exit, false); exit.IsCancel = true; exit.Margin = new Thickness(0);
        Make(Loc.T("改回默认位置", "Use the default place"), Answer.Default, false);
        var retry = Make(Loc.T("重试", "Try again"), Answer.Retry, true);
        Body.Children.Add(buttons);
        Content = new Border { Background = UI.Brush(Palette.Surface), Padding = new Thickness(28, 24, 28, 24), Child = Body };
        Loaded += (_, _) => retry.Focus();
    }

    // Asked before the settings are read: in the language of Windows, as a first start is.
    private static string LocalizedTitle()
    {
        Loc.Use(Loc.SystemLanguage());
        return Loc.T("无法访问数据位置", "The data folder cannot be reached");
    }
}
