namespace JPL.Services;

/// <summary>
/// While the filter sheet is open, list pages do not reload on every tick: the change is remembered
/// and settled once, when the sheet closes. UI thread only (there is at most one open sheet).
/// </summary>
public static class FilterSheet
{
    private static readonly Dictionary<object, Action<bool>> Pending = new();

    public static bool IsOpen { get; private set; }

    public static void Opened() => IsOpen = true;

    /// <summary>
    /// Remember a change until the sheet closes. The action gets true when it must reload,
    /// false when the sheet's own Apply is about to do that.
    /// </summary>
    public static void Defer(object owner, Action<bool> settle) => Pending[owner] = settle;

    public static void Closed(bool reload)
    {
        IsOpen = false;
        var actions = Pending.Values.ToList();
        Pending.Clear();
        foreach (var settle in actions)
            settle(reload);
    }
}
