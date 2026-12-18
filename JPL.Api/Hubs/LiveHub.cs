using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using JPL.Api.Services;

namespace JPL.Api.Hubs;

/// <summary>
/// Viewers join only the match/nets they opened. List pages never join —
/// 50 live games must not fan out to every phone.
/// </summary>
public sealed class LiveHub : Hub
{
    public const string MatchUpdated = "matchUpdated";
    public const string NetsUpdated = "netsUpdated";

    private readonly IApiDbFactory _dbs;
    private readonly SessionTokenService _sessions;

    public LiveHub(IApiDbFactory dbs, SessionTokenService sessions)
    {
        _dbs = dbs;
        _sessions = sessions;
    }

    public override async Task OnConnectedAsync()
    {
        // Authenticated MAUI clients and the public watch iframe both join match groups.
        // Unauthenticated connections can only Join/Leave — they cannot mutate scores.
        await TryAuthenticateAsync().ConfigureAwait(false);
        await base.OnConnectedAsync().ConfigureAwait(false);
    }

    public Task JoinMatch(Guid matchId)
        => Groups.AddToGroupAsync(Context.ConnectionId, MatchGroup(matchId));

    public Task LeaveMatch(Guid matchId)
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, MatchGroup(matchId));

    public Task JoinNets(Guid sessionId)
        => Groups.AddToGroupAsync(Context.ConnectionId, NetsGroup(sessionId));

    public Task LeaveNets(Guid sessionId)
        => Groups.RemoveFromGroupAsync(Context.ConnectionId, NetsGroup(sessionId));

    public static string MatchGroup(Guid matchId) => $"match:{matchId:D}";
    public static string NetsGroup(Guid sessionId) => $"nets:{sessionId:D}";

    private async Task<bool> TryAuthenticateAsync()
    {
        var http = Context.GetHttpContext();
        if (http is null)
            return false;

        var token = http.Request.Query["access_token"].ToString();
        if (string.IsNullOrWhiteSpace(token))
        {
            var header = http.Request.Headers.Authorization.ToString();
            const string prefix = "Bearer ";
            if (header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                token = header[prefix.Length..].Trim();
        }

        if (!SessionTokenService.TryParseUserId(token, out var userId))
            return false;

        await using var db = _dbs.CreateMaster();
        if (!await _sessions.ValidateAsync(db, token, userId, Context.ConnectionAborted).ConfigureAwait(false))
            return false;
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive)
            .ConfigureAwait(false);
        if (user is null)
            return false;

        return true;
    }

}
