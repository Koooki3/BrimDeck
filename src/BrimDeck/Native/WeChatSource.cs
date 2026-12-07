using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck.Native;

// Off: not switched on. NoWeChat: WeChat is not running or not signed in. Refused: its accessibility could not be turned on
// (Gate says why). InTray: its window is closed to the tray, where it has no controls to read. NoList: its window shows
// another page than the chats. Reading: the chat list is read.
internal enum WeChatState { Off, NoWeChat, Refused, InTray, NoList, Reading }

// The source of WeChat's messages with their words (the "读取消息内容" choice of WeChat's row on the "应用" settings page): it
// turns WeChat's accessibility on (WeChatGate), reads the chat list every Pace on a worker thread (WeChatReader) and hands the
// new messages (WeChatWatch) to the notices on the UI thread. While it reads, a flash of WeChat's taskbar button only makes it
// read at once; the plain "有新消息" of the flash is shown when the reading finds nothing to say (the list is scrolled away from
// the chat, say). While it cannot read, the flash shows as it does without this source. Stop puts WeChat back as it was.
internal sealed class WeChatSource : IDisposable
{
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(2), SlowPace = TimeSpan.FromSeconds(6), GateRetry = TimeSpan.FromSeconds(30);
    // A flash and the list's change belong together when they are this close; the list is read again this long after a flash.
    private static readonly TimeSpan FlashSpan = TimeSpan.FromSeconds(3);
    private static readonly int[] FlashReads = [0, 400, 1200];
    private readonly Dispatcher _dispatcher;
    private readonly string _folder;
    private readonly Action<NoticeInput> _received;
    private readonly Action<string> _read;
    private readonly Action _changed;
    private readonly SemaphoreSlim _busy = new(1, 1);
    // Held by whatever talks to WeChat on a worker thread, so that Dispose can wait for it without needing the UI thread.
    private readonly object _work = new();
    private readonly WeChatReader _reader = new();
    private readonly WeChatWatch _watch = new(Loc.T("微信", "WeChat"));
    // Used on the UI thread only, as Flashed and what a reading hands over are.
    private readonly WeChatPlainNotices _plain = new();
    private readonly CancellationTokenSource _stop = new();
    private DateTime _flashAt, _toldAt, _gateTried;
    private int _gatePid;
    private WeChatReader.Window? _cachedMain;
    private bool _disposed;

    public WeChatState State { get; private set; } = WeChatState.NoWeChat;
    public WeChatGateResult Gate { get; private set; } = WeChatGateResult.Open;

    public WeChatSource(Dispatcher dispatcher, string folder, Action<NoticeInput> received, Action<string> read, Action changed)
    {
        _dispatcher = dispatcher; _folder = folder; _received = received; _read = read; _changed = changed;
        _ = LoopAsync();
    }

    private async Task LoopAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await ReadAsync();
                await Task.Delay(State is WeChatState.Reading or WeChatState.NoList ? Pace : SlowPace, _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
    }

    // WeChat's taskbar button flashed. True when the reading takes it from here; false while nothing can be read, and the
    // caller shows the plain notice at once. Either way a message the reading finds later takes the plain notice's place.
    public bool Flashed(NoticeInput plain)
    {
        if (_disposed) return false;
        if (State != WeChatState.Reading) { _plain.Told(plain.InstanceKey); return false; }
        _flashAt = DateTime.UtcNow;
        _ = AfterFlashAsync(plain, _flashAt);
        return true;
    }

    private async Task AfterFlashAsync(NoticeInput plain, DateTime at)
    {
        try
        {
            int waited = 0;
            foreach (int due in FlashReads)
            {
                await Task.Delay(due - waited, _stop.Token); waited = due;
                await ReadAsync();
                if (_toldAt >= at - FlashSpan) return;
            }
            // Nothing in the list told of a message (or the user is in WeChat by now, which the flash filter checks itself).
            if (!_disposed && !InWeChat()) { _plain.Told(plain.InstanceKey); _received(plain); }
        }
        catch (OperationCanceledException) { }
    }

    private bool InWeChat()
    {
        var main = _cachedMain is { } cached ? WeChatReader.Validate(cached) : null;
        main ??= WeChatReader.FindMain();
        return main is { } found && WeChatReader.InFront(found.Pid);
    }

    // One reading, off the UI thread; what it found is handed over on the UI thread before this returns.
    private async Task ReadAsync()
    {
        await _busy.WaitAsync(_stop.Token);
        try
        {
            bool flashed = DateTime.UtcNow - _flashAt <= FlashSpan;
            var (state, gate, change, inWeChat) = await Task.Run(() => Step(flashed), _stop.Token);
            if (_disposed) return;
            bool moved = state != State || gate != Gate;
            State = state; Gate = gate;
            if (inWeChat) _plain.Seen();
            if (change is not null)
            {
                if (change.Incoming.Count > 0) _toldAt = DateTime.UtcNow;
                foreach (var input in change.Incoming) _received(_plain.TakePlace(input));
                foreach (string key in change.Read) _read(key);
            }
            if (moved) _changed();
        }
        finally { _busy.Release(); }
    }

    // inWeChat: the user is in WeChat's window, where the messages told only as "有新消息" are seen.
    private (WeChatState, WeChatGateResult, WeChatChange?, bool InWeChat) Step(bool flashed)
    {
        lock (_work)
        {
            if (_stop.IsCancellationRequested) return (State, Gate, null, false);
            try { return Read(flashed); }
            // WeChat or its window went away in the middle of a reading.
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException or TimeoutException)
            { return (WeChatState.NoWeChat, WeChatGateResult.Open, null, false); }
        }
    }

    private (WeChatState, WeChatGateResult, WeChatChange?, bool InWeChat) Read(bool flashed)
    {
        var found = _cachedMain is { Visible: true } cached ? WeChatReader.Validate(cached) : null;
        found ??= WeChatReader.FindMain();
        _cachedMain = found;
        if (found is not { } main) { _watch.Forget(); return (WeChatState.NoWeChat, WeChatGateResult.Open, null, false); }
        bool inWeChat = WeChatReader.InFront(main.Pid);
        bool treeChecked = false;
        if (!_reader.HasCachedList(main.Handle))
        {
            treeChecked = true;
            if (!WeChatReader.TreeOpen(main.Handle))
            {
                // A WeChat that refused is asked again only after a while, or when it is another WeChat (it was restarted).
                if (_gatePid == main.Pid && Gate != WeChatGateResult.Open && DateTime.UtcNow - _gateTried < GateRetry) return (WeChatState.Refused, Gate, null, inWeChat);
                _gatePid = main.Pid; _gateTried = DateTime.UtcNow;
                var gate = WeChatGate.Open(main.Pid, () => WeChatReader.TreeOpen(main.Handle), _folder);
                if (gate != WeChatGateResult.Open) return (WeChatState.Refused, gate, null, inWeChat);
            }
        }
        if (_reader.Rows(main.Handle) is not { Count: > 0 } rows)
        {
            if (!treeChecked && !WeChatReader.TreeOpen(main.Handle))
            {
                if (_gatePid == main.Pid && Gate != WeChatGateResult.Open && DateTime.UtcNow - _gateTried < GateRetry) return (WeChatState.Refused, Gate, null, inWeChat);
                _gatePid = main.Pid; _gateTried = DateTime.UtcNow;
                var gate = WeChatGate.Open(main.Pid, () => WeChatReader.TreeOpen(main.Handle), _folder);
                if (gate != WeChatGateResult.Open) return (WeChatState.Refused, gate, null, inWeChat);
                if (_reader.Rows(main.Handle) is { Count: > 0 } retryRows)
                    return (WeChatState.Reading, WeChatGateResult.Open, _watch.Observe(retryRows, flashed, inWeChat, DateTime.Now), inWeChat);
            }
            return (main.Visible ? WeChatState.NoList : WeChatState.InTray, WeChatGateResult.Open, null, inWeChat);
        }
        return (WeChatState.Reading, WeChatGateResult.Open, _watch.Observe(rows, flashed, inWeChat, DateTime.Now), inWeChat);
    }

    // Opens a chat in WeChat's window (the caller brings the window forward first).
    public Task<bool> OpenAsync(string chat)
        => OnWindowAsync(window => _reader.Open(window, chat) is null, false, true);

    // Sends the words to a chat. raised: the caller has just asked WeChat to bring its window forward.
    public Task<WeChatSend> SendAsync(string chat, string text, bool raised = false)
        => OnWindowAsync(window => _reader.Send(window, chat, text), WeChatSend.NoWeChat, raised);

    // Does something with WeChat's main window on a worker thread. After the window was asked to come forward it may take a
    // moment to be shown with its chat list again, and is waited for.
    private async Task<T> OnWindowAsync<T>(Func<nint, T> act, T none, bool raised)
    {
        if (_disposed) return none;
        await _busy.WaitAsync(_stop.Token);
        try
        {
            return await Task.Run(() =>
            {
                for (int attempt = 0; ; attempt++)
                {
                    lock (_work)
                    {
                        if (_stop.IsCancellationRequested) return none;
                        if (WeChatReader.FindMain() is { } main && WeChatReader.TreeOpen(main.Handle)
                            && (!raised || WeChatReader.Shown(main.Handle) && _reader.Rows(main.Handle) is { Count: > 0 })) return act(main.Handle);
                    }
                    if (!raised || attempt == 7) return none;
                    Thread.Sleep(250);
                }
            }, _stop.Token);
        }
        catch (OperationCanceledException) { return none; }
        finally { _busy.Release(); }
    }

    // Stops reading and writes WeChat's byte back. A reading under way is given a moment to end first; one that starts
    // afterwards sees the cancellation and does nothing, so the byte is not written again.
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Cancel();
        bool free = Monitor.TryEnter(_work, TimeSpan.FromSeconds(4));
        try { WeChatGate.Restore(_folder); }
        finally { if (free) Monitor.Exit(_work); }
        State = WeChatState.Off;
    }
}
