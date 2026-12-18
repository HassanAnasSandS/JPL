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
[Route("api/users")]
public sealed class UsersController : ControllerBase, IAsyncDisposable
{
    private readonly IApiDbFactory _dbs;
    private readonly MasterDbContext _db;
    private readonly PasswordHasher<AppUser> _hasher = new();
    private readonly SessionTokenService _sessions;

    public UsersController(IApiDbFactory dbs, SessionTokenService sessions)
    {
        _dbs = dbs;
        _db = dbs.CreateMaster();
        _sessions = sessions;
    }

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetAll(CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return StatusCode(StatusCodes.Status403Forbidden, "Only the platform admin can manage users.");

        var leagueNames = await _db.Leagues.AsNoTracking()
            .ToDictionaryAsync(l => l.Id, l => l.Name, ct)
            .ConfigureAwait(false);

        var list = await _db.Users.AsNoTracking()
            .Where(u => u.Role != AppRole.SuperAdmin)
            .OrderByDescending(u => u.Role)
            .ThenBy(u => u.Username)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return Ok(list.Select(u => ToDto(u, leagueNames)).ToList());
    }

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<UserDto>>> GetPage(
        int skip = 0,
        int take = 15,
        string? q = null,
        string? status = null,
        Guid? leagueId = null,
        string? role = null,
        CancellationToken ct = default)
    {
        if (!CallerIsPlatformAdmin())
            return StatusCode(StatusCodes.Status403Forbidden, "Only the platform admin can manage users.");

        (skip, take) = Paging.Clamp(skip, take);
        var baseQuery = _db.Users.AsNoTracking().Where(u => u.Role != AppRole.SuperAdmin);
        var activeCount = await baseQuery.CountAsync(u => u.IsActive, ct).ConfigureAwait(false);
        var inactiveCount = await baseQuery.CountAsync(u => !u.IsActive, ct).ConfigureAwait(false);

        var query = baseQuery;
        var like = Paging.LikePattern(q);
        if (like is not null)
            query = query.Where(u => EF.Functions.Like(u.Username.ToLower(), like));
        if (string.Equals(status, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(u => u.IsActive);
        else if (string.Equals(status, "inactive", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(status, "deactive", StringComparison.OrdinalIgnoreCase))
            query = query.Where(u => !u.IsActive);
        if (leagueId is Guid lid && lid != Guid.Empty)
            query = query.Where(u => u.LeagueId == lid);
        if (!string.IsNullOrWhiteSpace(role) && Enum.TryParse<AppRole>(role, true, out var parsed)
            && parsed != AppRole.SuperAdmin)
            query = query.Where(u => u.Role == parsed);

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var list = await query
            .OrderByDescending(u => u.Role)
            .ThenBy(u => u.Username)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var ids = list.Where(u => u.LeagueId is Guid).Select(u => u.LeagueId!.Value).Distinct().ToList();
        var leagueNames = ids.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Leagues.AsNoTracking()
                .Where(l => ids.Contains(l.Id))
                .ToDictionaryAsync(l => l.Id, l => l.Name, ct)
                .ConfigureAwait(false);

        return Ok(new PagedResult<UserDto>(
            list.Select(u => ToDto(u, leagueNames)).ToList(), total, skip, take, activeCount, inactiveCount));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserDto>> Get(Guid id, CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return StatusCode(StatusCodes.Status403Forbidden, "Only the platform admin can manage users.");

        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (u is null || u.Role == AppRole.SuperAdmin)
            return NotFound();

        var leagueName = await LeagueNameAsync(u.LeagueId, ct).ConfigureAwait(false);
        return Ok(ToDto(u, leagueName));
    }

    [HttpPost]
    public async Task<ActionResult<UserDto>> Create([FromBody] UserUpsertRequest request, CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return StatusCode(StatusCodes.Status403Forbidden, "Only the platform admin can manage users.");
        if (!TryValidateUser(request, requirePassword: true, out var username, out var role, out var error))
            return BadRequest(error);
        if (role == AppRole.Guest)
            return BadRequest("Guest is a built-in system account.");

        if (await UsernameTakenAsync(username, null, ct).ConfigureAwait(false))
            return BadRequest($"Username \"{username}\" already exists.");

        Guid? leagueId = null;
        if (role != AppRole.Guest)
        {
            leagueId = await RequireLeagueAsync(request.LeagueId, ct).ConfigureAwait(false);
            if (leagueId is null)
                return BadRequest("Select a league for this user.");
        }

        if (!PakistanWhatsApp.TryNormalizeOptional(request.WhatsAppNumber, out var whatsApp))
            return BadRequest(PakistanWhatsApp.InvalidError);

        var user = new AppUser
        {
            Id = request.Id is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
            Username = username,
            Role = role,
            LeagueId = leagueId,
            WhatsAppNumber = whatsApp,
            IsActive = request.IsActive,
            CreatedAtUtc = DateTime.Now
        };
        user.PasswordHash = _hasher.HashPassword(user, request.Password!.Trim());

        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(user, await LeagueNameAsync(user.LeagueId, ct).ConfigureAwait(false)));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<UserDto>> Update(Guid id, [FromBody] UserUpsertRequest request, CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return StatusCode(StatusCodes.Status403Forbidden, "Only the platform admin can manage users.");
        if (!TryValidateUser(request, requirePassword: false, out var username, out var role, out var error))
            return BadRequest(error);

        var user = await _db.Users.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (user is null || user.Role == AppRole.SuperAdmin)
            return NotFound();

        if (await UsernameTakenAsync(username, id, ct).ConfigureAwait(false))
            return BadRequest($"Username \"{username}\" already exists.");

        var isGuestAccount = user.Role == AppRole.Guest
                             || string.Equals(user.Username, "user", StringComparison.OrdinalIgnoreCase);
        if (isGuestAccount)
        {
            username = "user";
            role = AppRole.Guest;
        }
        else if (role == AppRole.Guest)
            return BadRequest("Guest is a built-in system account.");

        Guid? leagueId = null;
        if (role == AppRole.Guest)
            leagueId = null;
        else
        {
            leagueId = await RequireLeagueAsync(request.LeagueId, ct).ConfigureAwait(false);
            if (leagueId is null)
                return BadRequest("Select a league for this user.");
        }

        if (!PakistanWhatsApp.TryNormalizeOptional(request.WhatsAppNumber, out var whatsApp))
            return BadRequest(PakistanWhatsApp.InvalidError);

        // Access-changing edits sign the account out on every device.
        var signOutEverywhere = !string.IsNullOrWhiteSpace(request.Password)
                                || !request.IsActive
                                || user.Role != role
                                || user.LeagueId != leagueId
                                || !string.Equals(user.Username, username, StringComparison.Ordinal);

        user.Username = username;
        user.Role = role;
        user.LeagueId = leagueId;
        user.WhatsAppNumber = whatsApp ?? user.WhatsAppNumber;
        user.IsActive = request.IsActive;
        if (!string.IsNullOrWhiteSpace(request.Password))
            user.PasswordHash = _hasher.HashPassword(user, request.Password.Trim());

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        if (signOutEverywhere)
            await _sessions.RevokeAllAsync(_db, user.Id, ct).ConfigureAwait(false);
        return Ok(ToDto(user, await LeagueNameAsync(user.LeagueId, ct).ConfigureAwait(false)));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return StatusCode(StatusCodes.Status403Forbidden, "Only the platform admin can manage users.");

        var user = await _db.Users.FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (user is null || user.Role == AppRole.SuperAdmin)
            return NotFound();
        if (user.Role == AppRole.Guest || string.Equals(user.Username, "user", StringComparison.OrdinalIgnoreCase))
            return BadRequest("Cannot delete the Guest account.");

        if (user.LeagueId is Guid leagueId)
        {
            await using var leagueDb = _dbs.CreateForLeague(leagueId);
            var hasBookings = await leagueDb.VenueBookings
                .AnyAsync(b => !b.IsDeleted && b.CreatedByUserId == id, ct)
                .ConfigureAwait(false);
            if (hasBookings)
                return BadRequest("Cannot delete this user because they have venue bookings.");
        }

        _db.Users.Remove(user);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        await _sessions.RevokeAllAsync(_db, id, ct).ConfigureAwait(false);
        return NoContent();
    }

    private async Task<bool> UsernameTakenAsync(string username, Guid? excludeId, CancellationToken ct)
    {
        var q = _db.Users.AsNoTracking().Where(u => u.Username == username);
        if (excludeId is Guid id)
            q = q.Where(u => u.Id != id);
        return await q.AnyAsync(ct).ConfigureAwait(false);
    }

    private static bool TryValidateUser(
        UserUpsertRequest request,
        bool requirePassword,
        out string username,
        out AppRole role,
        out string error)
    {
        username = request.Username?.Trim() ?? string.Empty;
        role = AppRole.User;
        error = string.Empty;

        if (username.Length == 0)
        {
            error = "Username is required.";
            return false;
        }

        if (username.Length > 80)
        {
            error = "Username must be 80 characters or fewer.";
            return false;
        }

        if (requirePassword && string.IsNullOrWhiteSpace(request.Password))
        {
            error = "Password is required.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(request.Password) && request.Password.Trim().Length < 4)
        {
            error = "Password must be at least 4 characters.";
            return false;
        }

        var roleText = request.Role?.Trim() ?? string.Empty;
        if (!Enum.TryParse<AppRole>(roleText, ignoreCase: true, out role) ||
            (role != AppRole.Admin && role != AppRole.User && role != AppRole.Guest))
        {
            error = "Role must be League Admin, League User, or Guest.";
            return false;
        }

        if (role == AppRole.Guest && !string.Equals(username, "user", StringComparison.OrdinalIgnoreCase))
        {
            error = "Guest is only the built-in continue-without-login account.";
            return false;
        }

        return true;
    }

    private async Task<Guid?> RequireLeagueAsync(Guid? leagueId, CancellationToken ct)
    {
        if (leagueId is not Guid id || id == Guid.Empty)
            return null;
        var exists = await _db.Leagues.AsNoTracking()
            .AnyAsync(l => l.Id == id && l.IsActive, ct)
            .ConfigureAwait(false);
        return exists ? id : null;
    }

    private async Task<string?> LeagueNameAsync(Guid? leagueId, CancellationToken ct)
    {
        if (leagueId is not Guid id || id == Guid.Empty)
            return null;
        return await _db.Leagues.AsNoTracking()
            .Where(l => l.Id == id)
            .Select(l => l.Name)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
    }

    private bool CallerIsPlatformAdmin()
    {
        var name = HttpContext.Items.TryGetValue("JplUsername", out var nameObj) && nameObj is string n
            ? n
            : User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value;
        return CallerIsSuperAdmin() && PlatformAdmin.Is(name);
    }

    private bool CallerIsSuperAdmin()
        => string.Equals(CallerRole(), nameof(AppRole.SuperAdmin), StringComparison.OrdinalIgnoreCase);

    private string CallerRole()
    {
        if (HttpContext.Items.TryGetValue("JplRole", out var roleObj) && roleObj is string r && !string.IsNullOrWhiteSpace(r))
            return r;
        return User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value ?? string.Empty;
    }

    private static UserDto ToDto(AppUser u, IReadOnlyDictionary<Guid, string> leagueNames)
    {
        string? leagueName = null;
        if (u.LeagueId is Guid id)
            leagueNames.TryGetValue(id, out leagueName);
        return ToDto(u, leagueName);
    }

    private static UserDto ToDto(AppUser u, string? leagueName = null)
        => new(u.Id, u.Username, u.Role.ToString(), u.IsActive, u.CreatedAtUtc, u.LeagueId, leagueName, u.WhatsAppNumber);
}
