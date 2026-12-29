namespace JPL.Api.Middleware;

/// <summary>
/// The public website reads league data with no login, exactly as the app's built-in Guest
/// ("Continue as guest") sees it. A GET to /api/public/guest/{path} is served as /api/{path}
/// for the Guest account (SessionAuthMiddleware picks the identity). Read-only: any other
/// method is refused, and account, sync, subscription and league-management paths stay closed.
/// Must run before routing so the rewritten path selects the real endpoint.
/// </summary>
public sealed class GuestWebGateway
{
    public const string Prefix = "/api/public/guest";
    public const string ItemKey = "JplGuestWeb";

    private static readonly string[] Closed =
    [
        "/api/auth", "/api/users", "/api/sync", "/api/leagues/manage", "/api/public", "/api/health"
    ];

    private readonly RequestDelegate _next;

    public GuestWebGateway(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (!path.StartsWith(Prefix + "/", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            await context.Response.WriteAsync("The public site is read-only.").ConfigureAwait(false);
            return;
        }

        var rest = path[(Prefix.Length + 1)..];
        // /api/public/guest/{leagueId}/players/... : the league travels in the path so plain
        // links and <img> tags work (they cannot send the X-League-Id header).
        var slash = rest.IndexOf('/');
        if (slash > 0 && Guid.TryParse(rest[..slash], out var leagueId) && leagueId != Guid.Empty)
        {
            context.Request.Headers[Services.ApiLeagueScope.HeaderName] = leagueId.ToString("D");
            rest = rest[(slash + 1)..];
        }

        var target = "/api/" + rest;
        if (!IsOpen(target))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Request.Path = target;
        context.Items[ItemKey] = true;
        // Live data must stay fresh. Photos may be kept by the browser, but it must ask whether
        // they changed (304 when not), so a replaced photo shows at once.
        if (target.EndsWith("/image", StringComparison.OrdinalIgnoreCase))
            context.Response.Headers.CacheControl = "no-cache";
        else if (!target.EndsWith("/logo", StringComparison.OrdinalIgnoreCase))
            context.Response.Headers.CacheControl = "no-store";
        await _next(context).ConfigureAwait(false);
    }

    private static bool IsOpen(string path)
    {
        if (path.Contains("..", StringComparison.Ordinal))
            return false;
        foreach (var closed in Closed)
        {
            if (path.Equals(closed, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(closed + "/", StringComparison.OrdinalIgnoreCase))
                return false;
        }

        // /api/leagues/{id}/subscription (and payments) are for the league's own people only.
        return !path.Contains("/subscription", StringComparison.OrdinalIgnoreCase);
    }
}
