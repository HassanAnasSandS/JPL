using JPL.Api.Models;
using JPL.Api.Services;

namespace JPL.Api.Middleware;

/// <summary>
/// League Admin may mutate only their bound (home) league.
/// SuperAdmin may mutate platform paths only (users + league shells) — not league sports data.
/// Everyone else is read-only on mutating league APIs.
/// Also applies league subscriptions: every league response carries the status header, and an
/// expired league (after the grace days) is read-only for everyone until a payment is recorded.
/// </summary>
public sealed class LeagueWriteGuardMiddleware
{
    private readonly RequestDelegate _next;

    public LeagueWriteGuardMiddleware(RequestDelegate next) => _next = next;

    public const string SubscriptionHeader = "X-Cric360-Subscription";

    public async Task InvokeAsync(HttpContext context, IApiDbFactory dbs, LeagueSubscriptionService subscriptions)
    {
        if (!IsApi(context.Request.Path))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var path = context.Request.Path.Value ?? string.Empty;
        var role = context.Items.TryGetValue("JplRole", out var roleObj) && roleObj is string r
            ? r
            : context.User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value ?? string.Empty;

        // Tell the app where the league stands on every signed-in league request (the League
        // Admin learns it from sync calls; other roles from any API call).
        SubscriptionStatus? subscription = null;
        if (context.Items.ContainsKey("JplUserId") && TargetLeagueId(context) is Guid targetLeague)
        {
            subscription = await subscriptions.GetAsync(dbs, targetLeague, context.RequestAborted).ConfigureAwait(false);
            if (subscription is not null)
                context.Response.Headers[SubscriptionHeader] = LeagueSubscriptionService.ToHeader(subscription);
        }

        // Sync (push, changes, snapshot) is the League Admin's offline channel for their home
        // league only. Other roles read live APIs, so they never need raw table snapshots
        // (which carry internal ids such as CreatedByUserId).
        if (IsSyncApi(path))
        {
            if (string.Equals(role, nameof(AppRole.Admin), StringComparison.OrdinalIgnoreCase)
                && IsHomeLeagueRequest(context))
            {
                // Pull keeps working on an expired league; pushing changes waits for renewal
                // (the app keeps them queued locally).
                if (IsMutating(context.Request.Method) && subscription?.IsReadOnly == true)
                {
                    await WriteReadOnlyAsync(context, subscription).ConfigureAwait(false);
                    return;
                }

                await _next(context).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("Sync is available to the league admin for their own league only.")
                .ConfigureAwait(false);
            return;
        }

        if (!IsMutating(context.Request.Method) || IsAnonymous(path) || IsSessionPath(path))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (string.Equals(role, nameof(AppRole.SuperAdmin), StringComparison.OrdinalIgnoreCase))
        {
            if (IsPlatformManagementPath(path))
            {
                await _next(context).ConfigureAwait(false);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsync("SuperAdmin manages users and leagues only.")
                .ConfigureAwait(false);
            return;
        }

        // Auctions: League Admin and League User may write, but only in their own league.
        if (IsAuctionApi(path)
            && (string.Equals(role, nameof(AppRole.Admin), StringComparison.OrdinalIgnoreCase)
                || string.Equals(role, nameof(AppRole.User), StringComparison.OrdinalIgnoreCase))
            && IsHomeLeagueRequest(context))
        {
            if (subscription?.IsReadOnly == true)
            {
                await WriteReadOnlyAsync(context, subscription).ConfigureAwait(false);
                return;
            }

            await _next(context).ConfigureAwait(false);
            return;
        }

        if (string.Equals(role, nameof(AppRole.Admin), StringComparison.OrdinalIgnoreCase)
            && IsHomeLeagueRequest(context))
        {
            if (subscription?.IsReadOnly == true)
            {
                await WriteReadOnlyAsync(context, subscription).ConfigureAwait(false);
                return;
            }

            await _next(context).ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsync("Only the league admin can change this league.")
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Users + league directory records (create / edit / activate / delete).
    /// /api/leagues is exact or "/api/leagues/..." — never league sports data.
    /// </summary>
    private static bool IsPlatformManagementPath(string path)
        => path.StartsWith("/api/users", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase)
           || path.Equals("/api/leagues", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith("/api/leagues/", StringComparison.OrdinalIgnoreCase);

    private static bool IsHomeLeagueRequest(HttpContext context)
    {
        if (!context.Items.TryGetValue("JplHomeLeagueId", out var homeObj) || homeObj is not Guid home
            || home == Guid.Empty)
            return false;

        if (context.Request.Headers.TryGetValue(ApiLeagueScope.HeaderName, out var header)
            && Guid.TryParse(header.ToString(), out var selected)
            && selected != Guid.Empty)
            return selected == home;

        return true;
    }

    /// <summary>League the request works on: the selected league header, else the caller's home league.</summary>
    private static Guid? TargetLeagueId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(ApiLeagueScope.HeaderName, out var header)
            && Guid.TryParse(header.ToString(), out var selected)
            && selected != Guid.Empty)
            return selected;
        return context.Items.TryGetValue("JplHomeLeagueId", out var homeObj) && homeObj is Guid home && home != Guid.Empty
            ? home
            : null;
    }

    private static Task WriteReadOnlyAsync(HttpContext context, SubscriptionStatus subscription)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsJsonAsync(new
        {
            code = "subscription_expired",
            message = subscription.Message
        });
    }

    private static bool IsSyncApi(string path)
        => path.Equals("/api/sync", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith("/api/sync/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every signed-in role may end its own session.</summary>
    private static bool IsSessionPath(string path)
        => path.Equals("/api/auth/logout", StringComparison.OrdinalIgnoreCase);

    private static bool IsAuctionApi(string path)
        => path.StartsWith("/api/auctions", StringComparison.OrdinalIgnoreCase);

    private static bool IsMutating(string method)
        => HttpMethods.IsPost(method)
           || HttpMethods.IsPut(method)
           || HttpMethods.IsPatch(method)
           || HttpMethods.IsDelete(method);

    private static bool IsApi(PathString path)
        => path.StartsWithSegments("/api");

    private static bool IsAnonymous(string path)
        => path.Equals("/api/health", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith("/api/health/", StringComparison.OrdinalIgnoreCase)
           || path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith("/api/public/", StringComparison.OrdinalIgnoreCase);
}
