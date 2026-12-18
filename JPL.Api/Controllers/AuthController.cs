using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using JPL.Api.Contracts;
using JPL.Api.Data;
using JPL.Api.Models;
using JPL.Api.Services;

namespace JPL.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase, IAsyncDisposable
{
    private readonly MasterDbContext _db;
    private readonly PasswordHasher<AppUser> _hasher = new();
    private readonly SessionTokenService _sessions;
    private readonly LoginThrottle _throttle;
    private readonly LeagueSubscriptionService _subscriptions;

    public AuthController(IApiDbFactory dbs, SessionTokenService sessions, LoginThrottle throttle,
        LeagueSubscriptionService subscriptions)
    {
        _db = dbs.CreateMaster();
        _sessions = sessions;
        _throttle = throttle;
        _subscriptions = subscriptions;
    }

    private const string InvalidCredentialsMessage = "Username or password is not correct.";

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var username = request.Username?.Trim() ?? string.Empty;
        if (username.Length == 0 || string.IsNullOrEmpty(request.Password))
            return Unauthorized(new { code = "missing_credentials", message = "Enter your username and password." });

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        if (_throttle.IsBlocked(username, ip, out var retryAfter))
        {
            var minutes = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes));
            Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                code = "too_many_attempts",
                message = $"Too many wrong attempts. Try again in {minutes} minute{(minutes == 1 ? "" : "s")}."
            });
        }

        var user = await _db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Username == username, ct)
            .ConfigureAwait(false);

        // Same answer for "no such user" and "wrong password" so usernames cannot be probed.
        if (user is null || !user.IsActive)
        {
            _throttle.RecordFailure(username, ip);
            return Unauthorized(new { code = "invalid_credentials", message = InvalidCredentialsMessage });
        }

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            _throttle.RecordFailure(username, ip);
            return Unauthorized(new { code = "invalid_credentials", message = InvalidCredentialsMessage });
        }

        // Deactivated / deleted league blocks its League Admins and League Users (SuperAdmin League management).
        string? leagueName = null;
        if (user.LeagueId is Guid homeLeague && homeLeague != Guid.Empty
            && user.Role is AppRole.Admin or AppRole.User)
        {
            var league = await _db.Leagues.IgnoreQueryFilters().AsNoTracking()
                .Where(l => l.Id == homeLeague)
                .Select(l => new { l.Name, l.IsActive, l.IsDeleted })
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false);
            leagueName = league?.Name;
            if (league is not null && (league.IsDeleted || !league.IsActive))
                return Unauthorized(new
                {
                    code = "league_inactive",
                    message = league.IsDeleted
                        ? "Your league was deleted. Contact the platform admin."
                        : "Your league is deactivated. Contact the platform admin."
                });
        }

        _throttle.RecordSuccess(username);

        // Format stays {opaque}.{userId:N}; the opaque part is a 256-bit secret whose hash is
        // stored in UserSessions and checked by SessionAuthMiddleware on every call.
        var token = await _sessions.IssueAsync(_db, user.Id, Request.Headers.UserAgent.ToString(), ct)
            .ConfigureAwait(false);
        var needsPicker = user.Role is not AppRole.SuperAdmin and not AppRole.Guest
                          && user.LeagueId is null;
        var subscription = user.LeagueId is Guid subscriptionLeague
            ? await _subscriptions.GetAsync(_db, subscriptionLeague, ct).ConfigureAwait(false)
            : null;
        return Ok(new LoginResponse(
            user.Id, user.Username, user.Role.ToString(), token, user.LeagueId, needsPicker,
            user.WhatsAppNumber, leagueName,
            subscription is null ? null : LeagueSubscriptionsController.ToDto(subscription)));
    }

    /// <summary>Ends this device's session on the server. Safe to call more than once.</summary>
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var header = Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            var token = header[prefix.Length..].Trim();
            if (token.Length > 0)
                await _sessions.RevokeAsync(_db, token, ct).ConfigureAwait(false);
        }
        return NoContent();
    }

    /// <summary>Current session user (requires Bearer token; inactive/deleted → 401 from middleware).</summary>
    [HttpGet("me")]
    public ActionResult<LoginResponse> Me()
    {
        var idText = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        var username = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value;
        var role = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value;
        var leagueText = User.FindFirst("league_id")?.Value;
        if (!Guid.TryParse(idText, out var userId) ||
            string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(role))
            return Unauthorized();

        Guid? leagueId = Guid.TryParse(leagueText, out var lid) && lid != Guid.Empty ? lid : null;
        var whatsApp = User.FindFirst("whatsapp")?.Value
                       ?? HttpContext.Items["JplWhatsApp"] as string;
        var needsPicker = !string.Equals(role, nameof(AppRole.SuperAdmin), StringComparison.OrdinalIgnoreCase)
                          && !string.Equals(role, nameof(AppRole.Guest), StringComparison.OrdinalIgnoreCase)
                          && leagueId is null;
        return Ok(new LoginResponse(userId, username, role, string.Empty, leagueId, NeedsLeaguePicker: needsPicker, WhatsAppNumber: whatsApp));
    }
}
