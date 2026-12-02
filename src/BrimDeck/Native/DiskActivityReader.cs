using BrimDeck.Core;

namespace BrimDeck.Native;

// One rate query per sampler thread, collected only while storage is in use.
internal sealed class DiskActivityReader(Func<PdhQuery?> open) : IDisposable
{
    private const string IdleTime = @"\PhysicalDisk(*)\% Idle Time";
    private PdhQuery? _query;
    private bool _attached, _primed;
    private double _next;
    private Dictionary<int, double> _activity = [];
    private IReadOnlyList<StorageDrive>? _drives;
    private IReadOnlyList<StorageDrive> _result = [];

    public IReadOnlyList<StorageDrive> Sample(IReadOnlyList<StorageDrive> drives, double now)
    {
        if (drives.Count == 0)
        {
            Reset();
            return drives;
        }

        if (now >= _next)
        {
            _query ??= open();
            _attached |= _query?.Add(IdleTime) == true;
            _next = now + (_attached ? 1 : 10);
            bool collected = _attached && _query!.Collect();
            _activity = collected && _primed ? Storage.ActivityByDisk(_query!.Read(IdleTime)) : [];
            _primed = collected;
            _drives = null;
        }
        if (ReferenceEquals(_drives, drives)) return _result;
        _drives = drives;
        _result = _activity.Count == 0 ? drives : drives.Select(drive =>
            _activity.TryGetValue(drive.Number, out var active) ? drive with { ActiveFraction = active } : drive).ToArray();
        return _result;
    }

    public void Reset()
    {
        _query?.Dispose();
        _query = null;
        _attached = _primed = false;
        _next = 0;
        _activity.Clear();
        _drives = null;
        _result = [];
    }

    public void Dispose() => Reset();
}
