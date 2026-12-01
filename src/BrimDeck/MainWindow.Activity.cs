using System.Windows;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Activity;

namespace BrimDeck;

public partial class MainWindow
{
    private ActivityView? _activityView;
    private bool _activitySubscribed;
    private bool _activityRefreshQueued;
    private int _activitySyncInFlight;
    private long _activityLastRenderedRevision = -1;

    private bool ActivityHolds => _activityView?.IsPopupOpen == true;

    private void ActivityPage_Click(object sender, RoutedEventArgs e) => SelectPage(DeckPage.Activity);

    private void CloseActivityPopups() => _activityView?.ClosePopups();

    private bool ActivityEscape() => _activityView?.ClosePopups() == true;

    private void LeaveActivity() => _activityView?.ClosePopups();

    private void ActivityPanelClosed() => _activityView?.ClosePopups();

    private bool ActivitySideWheel(int delta)
        => _expanded && IsActivityPage && _activityView is { } view && view.HandleHorizontalWheel(delta);

    private void FitActivity()
    {
        if (_activityView is null || !IsActivityPage) return;
        _activityView.Width = double.NaN;
        _activityView.Height = double.NaN;
        _activityView.InvalidateArrange();
    }

    private ActivityAggregator.TokenPriceEstimator? CreateActivityPriceEstimator()
    {
        var prices = _app.Prices;
        if (prices is null) return null;
        return (model, priceModel, input, cacheRead, cacheWrite, cacheWriteHour, output) =>
            prices.Estimate(new TokenEntry("activity-est", DateTimeOffset.Now, model, input, cacheRead, cacheWrite, cacheWriteHour, output) { PriceModel = priceModel });
    }

    private void EnsureActivityView()
    {
        if (_activityView is not null) return;
        _activityView = new ActivityView(
            Look,
            () => Settings,
            EditActivityProfileSettings,
            TriggerActivitySync,
            () => _app.OpenSettingsPage(SettingsWindow.ActivitySettingsPage),
            () => Animates && !_preview);
        _activityView.PopupClosed += () => PointerChanged(_pointerInside);
        ActivityContent.Children.Clear();
        ActivityContent.Children.Add(_activityView);

        if (!_activitySubscribed && _app.Activity is { } coordinator)
        {
            coordinator.Updated += OnActivityCoordinatorUpdated;
            _activitySubscribed = true;
        }
    }

    private void EditActivityProfileSettings(Action<DeckSettings> edit)
    {
        var next = Settings.Copy();
        edit(next);
        next.ActivityView.Normalize();
        _app.UpdateSettingsFor(Profile, next);
        RenderActivity(triggerSync: true);
    }

    private void OnActivityCoordinatorUpdated()
    {
        if (_app.Exiting || _activityRefreshQueued) return;
        _activityRefreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _activityRefreshQueued = false;
            if (_app.Exiting || _activityView is null) return;
            if (_expanded && IsActivityPage) ProjectAndBindActivity();
        });
    }

    private void RenderActivity(bool triggerSync = true)
    {
        RefreshStatus();
        ShowPageContent(DeckPage.Activity);
        ApplyPageHeader(PanelHeader.ForPanel(ContentCanvas.Height));
        ClockLabel.Visibility = Visibility.Visible;
        ModelToolbar.Visibility = Visibility.Collapsed;
        ApplicationPages.Visibility = Visibility.Collapsed;

        EnsureActivityView();
        // M8: Do not rebuild header controls while a dropdown/detail popup is actively open.
        if (!ActivityHolds) ProjectAndBindActivity();

        if (triggerSync && _expanded && !_preview && !_app.Offscreen && _app.Activity is not null)
        {
            TriggerActivitySync(manual: false);
        }
    }

    private void ProjectAndBindActivity()
    {
        if (_activityView is null) return;
        ActivitySnapshot snapshot;
        if (_app.Activity is { } coordinator)
        {
            snapshot = coordinator.Project(Settings.ActivityView, CreateActivityPriceEstimator());
        }
        else
        {
            // Offscreen / test fallback when App.Activity is null: build deterministic empty snapshot from current view settings.
            var view = Settings.ActivityView;
            var axis = ActivityMetrics.AxisOf(view.Metric, hasOrgApiOnly: false);
            var today = ActivityCalendar.TodayFor(axis, DateTimeOffset.Now);
            var (start, end) = ActivityCalendar.ResolveRange(view.RangePreset, today, view.CalendarYear, view.CustomStart, view.CustomEnd);
            view.FixedThresholds.TryGetValue(view.Metric.ToString(), out var fixedTh);
            var q = new ActivityQuery(view.Metric, start, end, axis, view.EffectiveWeekStart(), view.ScaleMode, fixedTh,
                [.. view.SelectedSourceIds], view.SourceScope, view.FilterModel, view.FilterProject, 1);
            snapshot = ActivityAggregator.BuildSnapshot(q, 1, DateTimeOffset.Now, [], CreateActivityPriceEstimator());
        }

        _activityLastRenderedRevision = snapshot.Query.QueryRevision;
        _activityView.UpdateSnapshot(snapshot, Settings.ActivityView, Look);
    }

    private void TriggerActivitySync(bool manual)
    {
        if (_app.Activity is not { } coordinator || _app.Exiting) return;
        var viewCopy = Settings.ActivityView.Copy();
        // M8: Check synchronously if RefreshForViewAsync has any work (TTL-throttled calls return Task.CompletedTask without flashing UI).
        var syncTask = coordinator.RefreshForViewAsync(viewCopy, manual, _app.Lifetime.Token);
        if (syncTask.IsCompleted) return;

        if (Interlocked.Increment(ref _activitySyncInFlight) == 1)
            _activityView?.SetSyncing(true);

        _ = syncTask.ContinueWith(t =>
        {
            int remaining = Interlocked.Decrement(ref _activitySyncInFlight);
            if (!_app.Exiting)
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                {
                    if (remaining <= 0) _activityView?.SetSyncing(false);
                    if (_expanded && IsActivityPage && !ActivityHolds) ProjectAndBindActivity();
                });
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private bool ReleaseActivityView()
    {
        if (_activityView is null && !_activitySubscribed) return false;
        if (_activitySubscribed && _app.Activity is { } coordinator)
        {
            coordinator.Updated -= OnActivityCoordinatorUpdated;
            _activitySubscribed = false;
        }
        _activityView?.ClosePopups();
        ActivityContent.Children.Clear();
        _activityView = null;
        _activityLastRenderedRevision = -1;
        return true;
    }

    // Allows offscreen screenshot / visual harnesses to bind a synthetic ActivitySnapshot directly.
    internal void RenderOffscreenActivity(ActivitySnapshot snapshot, ActivityViewSettings view)
    {
        EnsureActivityView();
        ShowPageContent(DeckPage.Activity);
        ApplyPageHeader(PanelHeader.ForPanel(ContentCanvas.Height));
        _activityView!.UpdateSnapshot(snapshot, view, Look);
    }
}
