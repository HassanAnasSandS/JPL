using JPL.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;

namespace JPL.Services;

/// <summary>
/// App-wide "has data changed?" counter. Bumped by real data changes: local saves
/// (League Admin), successful API writes (other roles), a finished sync, and login /
/// logout / league switch. List pages compare it on re-appear instead of reloading every time.
/// </summary>
public static class DataFreshness
{
    private static long _version;

    public static long Version => Interlocked.Read(ref _version);

    public static void Bump() => Interlocked.Increment(ref _version);
}

/// <summary>
/// Per-page guard for OnAppearing. Reloads only when data changed, the page never loaded
/// successfully, or the data is old (others may have changed it on the server). Explicit
/// refresh buttons and filter changes keep calling the load command directly.
/// </summary>
public sealed class RefreshGate
{
    // League Admin works from local SQLite: changes are seen through Bump(), so a long window is fine.
    private static readonly TimeSpan LocalMaxAge = TimeSpan.FromMinutes(15);
    // Everyone else reads the live API, where other people can change data at any time.
    private static readonly TimeSpan ApiMaxAge = TimeSpan.FromMinutes(2);

    private long _loadedVersion = -1;
    private DateTime _loadedAtUtc;
    private int _running;
    private readonly bool _liveModule;

    /// <param name="liveModule">
    /// True for pages whose data always comes from the server (Auction/Drafting, Venues,
    /// Venue Bookings, Expenses): other admins change it there, so use the short window.
    /// </param>
    public RefreshGate(bool liveModule = false) => _liveModule = liveModule;

    public bool IsFresh
    {
        get
        {
            if (_loadedVersion < 0 || _loadedVersion != DataFreshness.Version)
                return false;
            return DateTime.UtcNow - _loadedAtUtc < (_liveModule ? ApiMaxAge : MaxAge());
        }
    }

    /// <summary>Forget the last load so the next appear reloads.</summary>
    public void Invalidate() => _loadedVersion = -1;

    /// <param name="load">The page's normal load (clears and refills the list).</param>
    /// <param name="succeeded">False when the load ended with an error, so the next appear retries.</param>
    public async Task RunIfStaleAsync(Func<Task> load, Func<bool>? succeeded = null)
    {
        if (IsFresh || Interlocked.Exchange(ref _running, 1) == 1)
            return;

        try
        {
            // Capture before loading: a change that lands mid-load must still trigger the next reload.
            var version = DataFreshness.Version;
            await load().ConfigureAwait(true);
            if (succeeded?.Invoke() ?? true)
            {
                _loadedVersion = version;
                _loadedAtUtc = DateTime.UtcNow;
            }
            else
            {
                _loadedVersion = -1;
            }
        }
        catch
        {
            _loadedVersion = -1;
            throw;
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    private static TimeSpan MaxAge()
    {
        try
        {
            var auth = IPlatformApplication.Current?.Services.GetService<IAuthService>();
            return auth?.Current?.Role == AppRole.Admin ? LocalMaxAge : ApiMaxAge;
        }
        catch
        {
            return ApiMaxAge;
        }
    }
}
