using System.Windows.Controls;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The notices page refreshed while its list is at the top: a row's relative time moving on (the minute's tick) must change that
// row in place, and a page built whole on screen must keep its list's height while the rows arrive, so that the scroll bar neither
// grows long nor shrinks. Prints the list's height before, right after and once the rows have arrived. For checking.
internal sealed partial class Renderer
{
    private async Task NoticeRefreshScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        for (int i = 0; i < 40; i++)
            hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = "windows:app" + i % 5, AppName = "App " + i % 5, AppId = "app" + i % 5, InstanceKey = "windows:app:" + i,
                Title = "Notice " + i, Body = "Words of notice " + i, Category = NoticeCategory.Message, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = DateTimeOffset.Now.AddMinutes(-i)
            }, DateTimeOffset.UtcNow.AddMinutes(-i));

        SelectPage(DeckPage.Notices);
        _settings.NoticesWidth = 640; _settings.NoticesHeight = 300;
        Refresh();
        _deck.SetExpanded(true, true);
        for (int i = 0; i < 40; i++) await Dispatcher.Yield(DispatcherPriority.Background);
        await Settle();

        ScrollViewer List() => (ScrollViewer)Program.Field(_deck, "_pageScroll")!;
        var scroll = List();
        scroll.ScrollToVerticalOffset(0); await Settle();
        double before = scroll.ExtentHeight;
        var content = scroll.Content;
        Console.WriteLine($"top: extent {before:0} offset {scroll.VerticalOffset:0}");

        // The minute's tick with the third row's relative time moved on.
        var rows = (System.Collections.IList)Program.Field(_deck, "_pageRows")!;
        object stale = rows[2]!;
        stale.GetType().GetField("Item3")!.SetValue(stale, "stale");
        rows[2] = stale;
        object oldRow = stale.GetType().GetField("Item4")!.GetValue(stale)!;
        _deck.RenderUsage();
        _stage.UpdateLayout();
        object newRow = rows[2]!.GetType().GetField("Item4")!.GetValue(rows[2])!;
        Console.WriteLine($"tick: same list {ReferenceEquals(List(), scroll) && ReferenceEquals(List().Content, content)}, row rebuilt {!ReferenceEquals(oldRow, newRow)}, extent {List().ExtentHeight:0}");

        // The page built whole on screen (a notice deleted from the focus, the pause button): the list keeps its height until its
        // rows have arrived.
        Program.Call(_deck, "RenderNotices", [typeof(bool)], false);
        _stage.UpdateLayout();
        Console.WriteLine($"rebuild: new list {!ReferenceEquals(List(), scroll)}, rows built {rows.Count}, extent right after {List().ExtentHeight:0}");
        for (int i = 0; i < 40; i++) await Dispatcher.Yield(DispatcherPriority.Background);
        await Settle();
        Console.WriteLine($"rebuild: rows built {rows.Count}, extent once arrived {List().ExtentHeight:0}, min height cleared {double.IsNaN(((System.Windows.FrameworkElement)List().Content).MinHeight) || ((System.Windows.FrameworkElement)List().Content).MinHeight == 0}");
        await Save("notice-refresh-top", 2);

        _deck.SetExpanded(false, true);
        await Settle();
        SelectPage(DeckPage.Usage);
    }
}
