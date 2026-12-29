using System.Net;
using System.Net.Http.Headers;
using JPL.Domain;

namespace JPL.Services;

/// <summary>
/// Attaches Bearer token to API calls. On 401 (deleted / deactivated account),
/// forces logout and login redirect.
/// </summary>
public sealed class AuthHttpMessageHandler : DelegatingHandler
{
    /// <summary>Public sign-up: no session is sent, whoever is signed in.</summary>
    private const string RegisterPath = "/api/public/leagues/register";

    private readonly AuthTokenStore _tokens;
    private readonly IServiceProvider _services;

    public AuthHttpMessageHandler(AuthTokenStore tokens, IServiceProvider services)
    {
        _tokens = tokens;
        _services = services;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        var isAnonymous = IsAnonymous(path);

        // League Admin uses SQLite as the working store. Do not let a feature page,
        // background cache refresh, or accidental API fallback reach either server.
        // Only explicit sync endpoints may reach the league API during a sync run —
        // plus the live modules (Auction/Drafting, Venue Bookings, Expenses),
        // which every role handles directly on the server.
        if (!path.Contains("/api/auth/login", StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith(RegisterPath, StringComparison.OrdinalIgnoreCase)
            && !path.Contains("/api/auth/logout", StringComparison.OrdinalIgnoreCase))
        {
            var auth = _services.GetService<IAuthService>();
            if (auth?.Current?.Role == AppRole.Admin)
            {
                var selectedLeagueId = _services.GetService<ILeagueContext>()?.CurrentLeagueId;
                var canSync = LeagueSyncPolicy.AllowsLocalOfflineSync(auth.Current, selectedLeagueId);
                var isSyncing = _services.GetService<ISyncService>()?.IsSyncing == true;
                if (!LiveModules.IsLiveModulePath(path)
                    && !IsSyncRequest(path, request.Method, canSync, isSyncing, AdminSyncRequestScope.IsActive))
                    throw new OfflineException("League Admin data is local-first. Run Sync to contact the server.");
            }
        }

        var sentToken = false;
        var isLogout = path.Contains("/api/auth/logout", StringComparison.OrdinalIgnoreCase);
        if (!isAnonymous)
        {
            var token = _tokens.Token;
            // Logout carries the ending session's token explicitly — it may already be cleared here.
            if (!isLogout && !string.IsNullOrWhiteSpace(token))
            {
                sentToken = true;
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var league = _services.GetService<ILeagueContext>();
            if (league?.CurrentLeagueId is Guid leagueId && leagueId != Guid.Empty)
                request.Headers.TryAddWithoutValidation("X-League-Id", leagueId.ToString("D"));
        }

        var requestLeague = RequestLeagueId(request);
        var isPush = request.Method == HttpMethod.Post
                     && (path.EndsWith("/api/sync", StringComparison.OrdinalIgnoreCase)
                         || path.Contains("/api/live", StringComparison.OrdinalIgnoreCase));
        // Expired league: keep local changes queued instead of sending them to be refused.
        // OfflineException makes the outbox put rows back to Pending without counting an attempt.
        if (isPush && LeagueSubscriptionState.Evaluate(requestLeague) is { IsReadOnly: true } expired)
            throw new OfflineException(expired.Message + " Your changes are kept on this device and will be sent after renewal.");

        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (NetworkUi.IsHttpTimeout(ex))
        {
            // Host reachable but slow — do not call this Offline/unreachable.
            throw new TimeoutException(NetworkUi.SlowServerMessage, ex);
        }
        catch (Exception ex) when (NetworkUi.IsNetworkFailure(ex))
        {
            throw new OfflineException(NetworkUi.OfflineMessage, ex);
        }

        if (!isAnonymous && response.StatusCode == HttpStatusCode.Unauthorized)
        {
            // Only kick out when the server says the account is gone. A generic 401
            // (stale header, wrong host) must not wipe a saved login on every launch.
            if (sentToken && !_tokens.SuppressForcedLogout)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                response.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
                if (AuthMessages.IsAccountGone(body))
                {
                    _tokens.Clear();
                    var forcedLogout = _services.GetRequiredService<IAuthForcedLogout>();
                    _ = forcedLogout.ForceLogoutAsync(body);
                }
            }
        }

        if (requestLeague is Guid subscriptionLeague
            && response.Headers.TryGetValues(LeagueSubscriptionState.HeaderName, out var subscriptionValues)
            && LeagueSubscriptionState.TryParseHeader(subscriptionValues.FirstOrDefault(), out var subscription))
            LeagueSubscriptionState.Update(subscriptionLeague, subscription);

        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            response.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            if (body.Contains("subscription_expired", StringComparison.Ordinal))
            {
                var message = SubscriptionMessage(body);
                response.Dispose();
                if (isPush)
                    throw new OfflineException(message + " Your changes are kept on this device and will be sent after renewal.");
                throw new InvalidOperationException(message);
            }
        }

        // A successful write changes what list pages show (API roles have no local DB).
        if (response.IsSuccessStatusCode
            && request.Method != HttpMethod.Get
            && request.Method != HttpMethod.Head
            && !path.Contains("/api/auth/", StringComparison.OrdinalIgnoreCase)
            && !path.Contains("/api/sync", StringComparison.OrdinalIgnoreCase)
            && !path.Contains("/api/live", StringComparison.OrdinalIgnoreCase))
            DataFreshness.Bump();

        return response;
    }

    private static Guid? RequestLeagueId(HttpRequestMessage request)
        => request.Headers.TryGetValues("X-League-Id", out var values)
           && Guid.TryParse(values.FirstOrDefault(), out var id) && id != Guid.Empty
            ? id
            : null;

    private static string SubscriptionMessage(string body)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } text)
                return text;
        }
        catch
        {
            /* not JSON */
        }

        return "This league's subscription has expired. It is read-only until the annual fee is paid.";
    }

    private static bool IsAnonymous(string path)
    {
        if (path.Contains("/api/auth/login", StringComparison.OrdinalIgnoreCase))
            return true;
        if (path.Contains("/api/health", StringComparison.OrdinalIgnoreCase))
            return true;
        if (path.EndsWith(RegisterPath, StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private static bool IsSyncRequest(string path, HttpMethod method, bool canSync, bool isSyncing, bool isSyncScope)
    {
        // Sync performs one health probe before touching any queued rows. Treat that
        // probe as part of the active sync workflow so Admin policy does not reject it
        // and misreport the resulting local OfflineException as a dead server.
        if (path.Contains("/api/health", StringComparison.OrdinalIgnoreCase))
            return canSync && isSyncing && method == HttpMethod.Get;

        if (path.EndsWith("/api/sync", StringComparison.OrdinalIgnoreCase))
            return canSync && method == HttpMethod.Post;

        if (path.Contains("/api/sync/entity-types", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/api/sync/changes", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/api/sync/snapshot", StringComparison.OrdinalIgnoreCase))
            return canSync && isSyncing && method == HttpMethod.Get;

        // Player photos and team logos: only the Sync step itself, never a page that asks meanwhile.
        if (IsPhotoPath(path))
            return canSync && isSyncing && isSyncScope;

        return false;
    }

    private static bool IsPhotoPath(string path)
        => (path.Contains("/api/players/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/api/teams/", StringComparison.OrdinalIgnoreCase))
           && (path.EndsWith("/image", StringComparison.OrdinalIgnoreCase)
               || path.EndsWith("/photos/versions", StringComparison.OrdinalIgnoreCase));
}

/// <summary>Marks API requests that are part of a Sync workflow, excluding concurrent page requests.</summary>
internal static class AdminSyncRequestScope
{
    private static readonly AsyncLocal<int> Depth = new();
    public static bool IsActive => Depth.Value > 0;

    public static IDisposable Enter()
    {
        var previous = Depth.Value;
        Depth.Value = previous + 1;
        return new Scope(previous);
    }

    private sealed class Scope(int previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                Depth.Value = previous;
        }
    }
}
