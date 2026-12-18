namespace JPL.Services;

/// <summary>
/// Automatic background Sync for the League Admin's home league (manual Sync on Sync Logs
/// stays exactly as before).
///
/// When it runs:
/// <list type="bullet">
/// <item>~20 s after the last local change was queued (debounced, capped at 2 min of edits);</item>
/// <item>every 5 min while the app is in the foreground (pulls other devices' changes);</item>
/// <item>shortly after the app comes back to the foreground.</item>
/// </list>
///
/// Keeping scoring smooth:
/// <list type="bullet">
/// <item>never starts while a scoring page or an edit page is open; opening a scoring page
///       cancels a running automatic Sync (unsent rows are recovered by the next run);</item>
/// <item>runs on the thread pool, never on the UI thread, and never queues behind another
///       Sync (manual or automatic) — it just tries again later;</item>
/// <item>offline / failed runs back off (1, 2, 5, 10 min) instead of retrying every tick.</item>
/// </list>
/// </summary>
public interface IAutoSyncScheduler
{
    /// <summary>Starts the background loop (idempotent).</summary>
    void Start();

    /// <summary>App window went to the background (false) or came back (true).</summary>
    void SetAppForeground(bool foreground);

    /// <summary>
    /// The visible page changed. <paramref name="editing"/>: an edit page is open (no new run);
    /// <paramref name="scoring"/>: a scoring page is open (no new run, a running one is stopped).
    /// </summary>
    void SetPagePause(bool editing, bool scoring);
}

public sealed class AutoSyncScheduler : IAutoSyncScheduler, IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan MaxDebounce = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FirstRunDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ResumeDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AfterPauseDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan BusyRetry = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan[] BackOff =
    {
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10)
    };

    private readonly ISyncService _sync;
    private readonly object _lock = new();
    private readonly CancellationTokenSource _shutdown = new();

    private int _started;
    private bool _foreground = true;
    private bool _editing;
    private bool _scoring;
    private DateTime _nextIntervalUtc = DateTime.MaxValue;
    private DateTime? _changeDueUtc;
    private DateTime? _firstPendingChangeUtc;
    private DateTime _notBeforeUtc = DateTime.MinValue;
    private int _failures;
    private CancellationTokenSource? _runCts;

    public AutoSyncScheduler(ISyncService sync)
    {
        _sync = sync;
    }

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
            return;

        lock (_lock)
            _nextIntervalUtc = DateTime.UtcNow + FirstRunDelay;
        SyncSignals.LocalChangeQueued += OnLocalChangeQueued;
        _ = Task.Run(() => LoopAsync(_shutdown.Token));
    }

    public void SetAppForeground(bool foreground)
    {
        lock (_lock)
        {
            if (_foreground == foreground)
                return;
            _foreground = foreground;
            if (foreground)
            {
                // Pick up what other devices did while the app was away.
                var soon = DateTime.UtcNow + ResumeDelay;
                if (_nextIntervalUtc > soon)
                    _nextIntervalUtc = soon;
            }
        }
    }

    public void SetPagePause(bool editing, bool scoring)
    {
        CancellationTokenSource? cancel = null;
        lock (_lock)
        {
            var wasPaused = _editing || _scoring;
            _editing = editing;
            _scoring = scoring;
            if (scoring)
                cancel = _runCts;
            if (wasPaused && !editing && !scoring)
            {
                // Leaving scoring / editing: let the list page load first.
                var after = DateTime.UtcNow + AfterPauseDelay;
                if (_notBeforeUtc < after)
                    _notBeforeUtc = after;
            }
        }

        try { cancel?.Cancel(); }
        catch (ObjectDisposedException) { /* run already finished */ }
    }

    private void OnLocalChangeQueued(object? sender, EventArgs e)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            _firstPendingChangeUtc ??= now;
            var due = now + Debounce;
            // Continuous edits must not postpone the push forever.
            var cap = _firstPendingChangeUtc.Value + MaxDebounce;
            _changeDueUtc = due < cap ? due : cap;
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Tick, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            CancellationTokenSource runCts;
            lock (_lock)
            {
                if (!ShouldRunLocked(DateTime.UtcNow))
                    continue;
                runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _runCts = runCts;
                // Changes queued from now on belong to the next run.
                _changeDueUtc = null;
                _firstPendingChangeUtc = null;
            }

            var outcome = AutoSyncOutcome.Failed;
            try
            {
                outcome = await _sync.TryAutoSyncAsync(runCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Scoring page opened, logout or shutdown. Retry soon; unsent rows stay queued.
                outcome = AutoSyncOutcome.Busy;
            }
            catch (Exception)
            {
                outcome = AutoSyncOutcome.Failed;
            }
            finally
            {
                lock (_lock)
                {
                    if (ReferenceEquals(_runCts, runCts))
                        _runCts = null;
                }
                runCts.Dispose();
            }

            AfterRun(outcome);
        }
    }

    private bool ShouldRunLocked(DateTime now)
    {
        if (!_foreground || _editing || _scoring || now < _notBeforeUtc)
            return false;
        if (_sync.IsSyncing)
            return false;
        var changeDue = _changeDueUtc is { } due && now >= due;
        var intervalDue = now >= _nextIntervalUtc;
        return changeDue || intervalDue;
    }

    private void AfterRun(AutoSyncOutcome outcome)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            switch (outcome)
            {
                case AutoSyncOutcome.Changed:
                case AutoSyncOutcome.NoChanges:
                case AutoSyncOutcome.NotAllowed:
                    _failures = 0;
                    _nextIntervalUtc = now + Interval;
                    break;

                case AutoSyncOutcome.Busy:
                    // Another Sync (or a cancelled run): just try again a little later.
                    _nextIntervalUtc = now + BusyRetry;
                    break;

                case AutoSyncOutcome.Offline:
                case AutoSyncOutcome.Failed:
                default:
                    var wait = BackOff[Math.Min(_failures, BackOff.Length - 1)];
                    _failures++;
                    _nextIntervalUtc = now + wait;
                    // A local edit must not bypass the back-off while the server is unreachable.
                    if (_notBeforeUtc < now + wait)
                        _notBeforeUtc = now + wait;
                    break;
            }
        }
    }

    public void Dispose()
    {
        SyncSignals.LocalChangeQueued -= OnLocalChangeQueued;
        try { _shutdown.Cancel(); }
        catch (ObjectDisposedException) { }
        _shutdown.Dispose();
    }
}
