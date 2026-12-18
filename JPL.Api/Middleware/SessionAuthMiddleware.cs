using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using JPL.Api.Services;

namespace JPL.Api.Middleware;

/// <summary>
/// Requires Bearer token on all /api/* calls except login + health.
/// Validates the bearer against UserSessions (hash, expiry, revocation), then re-checks
/// the user in SQL — deleted / inactive → 401. Token format from login: {secret}.{userId:N}
/// </summary>
public sealed class SessionAuthMiddleware
{
    private readonly RequestDelegate _next;

    public SessionAuthMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, IApiDbFactory dbs, SessionTokenService sessions)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (!path.StartsWith("/api", StringComparison.OrdinalIgnoreCase) ||
            IsAnonymous(path))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        // Public website: served as the built-in Guest account, with no token (see GuestWebGateway).
        if (context.Items.ContainsKey(GuestWebGateway.ItemKey))
        {
            await using var master = dbs.CreateMaster();
            var guest = await master.Users.AsNoTracking()
                .Where(u => u.Username == "user" && u.Role == Models.AppRole.Guest && u.IsActive)
                .Select(u => new { u.Id, u.Username })
                .FirstOrDefaultAsync(context.RequestAborted)
                .ConfigureAwait(false);
            if (guest is null)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsync("Guest access is not available.").ConfigureAwait(false);
                return;
            }

            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, guest.Id.ToString("D")),
                    new Claim(ClaimTypes.Name, guest.Username),
                    new Claim(ClaimTypes.Role, nameof(Models.AppRole.Guest))
                },
                authenticationType: "JplGuestWeb"));
            context.Items["JplUserId"] = guest.Id;
            context.Items["JplUsername"] = guest.Username;
            context.Items["JplRole"] = nameof(Models.AppRole.Guest);
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (!TryGetBearerToken(context, out var token) ||
            !TryParseUserId(token, out var userId))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync("Authentication required.").ConfigureAwait(false);
            return;
        }

        await using var db = dbs.CreateMaster();

        // The token's random part must match a live server-side session for this user.
        if (!await sessions.ValidateAsync(db, token, userId, context.RequestAborted).ConfigureAwait(false))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new
                {
                    code = "session_expired",
                    message = SessionTokenService.ExpiredMessage
                })
                .ConfigureAwait(false);
            return;
        }

        var user = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, context.RequestAborted)
            .ConfigureAwait(false);

        if (user is null || !user.IsActive)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsync(
                    user is null
                        ? "Account was deleted."
                        : "Account is deactivated.")
                .ConfigureAwait(false);
            return;
        }

        // League Admin / League User of a deactivated or deleted league are signed out
        // (message contains "deactivated"/"deleted" so the app forces logout).
        if (user.LeagueId is Guid boundLeague && boundLeague != Guid.Empty
            && user.Role is Models.AppRole.Admin or Models.AppRole.User)
        {
            var league = await db.Leagues.IgnoreQueryFilters().AsNoTracking()
                .Where(l => l.Id == boundLeague)
                .Select(l => new { l.IsActive, l.IsDeleted })
                .FirstOrDefaultAsync(context.RequestAborted)
                .ConfigureAwait(false);
            if (league is not null && (league.IsDeleted || !league.IsActive))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsync(
                        league.IsDeleted
                            ? "Your league was deleted. Contact the platform admin."
                            : "Your league is deactivated. Contact the platform admin.")
                    .ConfigureAwait(false);
                return;
            }
        }

        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
                new Claim(ClaimTypes.Name, user.Username),
                new Claim(ClaimTypes.Role, user.Role.ToString())
            },
            authenticationType: "JplSession");
        if (user.LeagueId is Guid leagueId && leagueId != Guid.Empty)
        {
            identity.AddClaim(new Claim("league_id", leagueId.ToString("D")));
            context.Items["JplHomeLeagueId"] = leagueId;
        }
        if (!string.IsNullOrWhiteSpace(user.WhatsAppNumber))
        {
            identity.AddClaim(new Claim("whatsapp", user.WhatsAppNumber));
            context.Items["JplWhatsApp"] = user.WhatsAppNumber;
        }
        context.User = new ClaimsPrincipal(identity);
        context.Items["JplUserId"] = user.Id;
        context.Items["JplUsername"] = user.Username;
        context.Items["JplRole"] = user.Role.ToString();

        await _next(context).ConfigureAwait(false);
    }

    private static bool IsAnonymous(string path)
    {
        if (path.Equals("/api/health", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/health/", StringComparison.OrdinalIgnoreCase))
            return true;

        if (path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase))
            return true;

        if (path.StartsWith("/api/public/", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private static bool TryGetBearerToken(HttpContext context, out string token)
    {
        token = string.Empty;
        var header = context.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header))
            return false;

        const string prefix = "Bearer ";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        token = header[prefix.Length..].Trim();
        return token.Length > 0;
    }

    private static bool TryParseUserId(string token, out Guid userId)
        => SessionTokenService.TryParseUserId(token, out userId);
}
