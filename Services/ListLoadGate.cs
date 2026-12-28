namespace JPL.Services;

/// <summary>
/// Paged list loading where the newest reload always wins. A reload never waits for (or is dropped
/// because of) an older request that is still running; the older result is ignored when it arrives.
/// Used from the UI thread only.
/// </summary>
public sealed class ListLoadGate
{
    private int _generation;
    private bool _busy;

    /// <summary>A new search / filter: everything already running is out of date.</summary>
    public void Restart()
    {
        _generation++;
        _busy = false;
    }

    /// <summary>False when the current list is already loading a page.</summary>
    public bool TryBegin(out int load)
    {
        load = _generation;
        if (_busy)
            return false;
        _busy = true;
        return true;
    }

    public bool IsCurrent(int load) => load == _generation;

    /// <summary>True when this load still owns the list, so the caller may clear the busy flags.</summary>
    public bool End(int load)
    {
        if (load != _generation)
            return false;
        _busy = false;
        return true;
    }
}
