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
[Route("api/teams")]
public sealed class TeamsController : ControllerBase
{
    private readonly ApiDbContext _db;
    private readonly TeamImageStore _images;
    private readonly IApiLeagueScope _league;

    public TeamsController(ApiDbContext db, TeamImageStore images, IApiLeagueScope league)
    {
        _db = db;
        _images = images;
        _league = league;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TeamDto>>> GetAll(CancellationToken ct)
    {
        var teams = await _db.Teams.AsNoTracking()
            .Include(t => t.TeamPlayers)
            .Where(t => !t.IsDeleted)
            .OrderBy(t => t.Name)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var dto = teams.Select(ToDto).ToList();
        return Ok(dto);
    }

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<TeamListDto>>> GetPage(
        int skip = 0, int take = 15, string? q = null, string? captain = null, string? status = null,
        CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var baseQuery = _db.Teams.AsNoTracking().Where(t => !t.IsDeleted);
        var activeCount = await baseQuery.CountAsync(t => t.IsActive, ct).ConfigureAwait(false);
        var inactiveCount = await baseQuery.CountAsync(t => !t.IsActive, ct).ConfigureAwait(false);

        var query = baseQuery;
        var like = Paging.LikePattern(q);
        if (like is not null)
            query = query.Where(t => EF.Functions.Like(t.Name.ToLower(), like));
        var cap = Paging.LikePattern(captain);
        if (cap is not null)
        {
            query = query.Where(t => t.CaptainPlayerId != null &&
                _db.Players.Any(p => p.Id == t.CaptainPlayerId && EF.Functions.Like(p.FullName.ToLower(), cap)));
        }
        if (string.Equals(status, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(t => t.IsActive);
        else if (status is "inactive" or "deactive")
            query = query.Where(t => !t.IsActive);

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var rows = await query
            .OrderByDescending(t => t.IsActive)
            .ThenBy(t => t.Name)
            .Skip(skip)
            .Take(take)
            .Select(t => new
            {
                t.Id,
                t.Name,
                t.CaptainPlayerId,
                t.IsActive,
                PlayerCount = t.TeamPlayers.Count,
                PlayingCount = t.TeamPlayers.Count(tp => tp.IsPlaying)
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var captainIds = rows.Where(t => t.CaptainPlayerId is Guid).Select(t => t.CaptainPlayerId!.Value).Distinct().ToList();
        var names = captainIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Players.AsNoTracking()
                .Where(p => captainIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
                .ConfigureAwait(false);

        var items = rows.Select(t => new TeamListDto(
            t.Id,
            t.Name,
            t.CaptainPlayerId,
            t.CaptainPlayerId is Guid cid ? names.GetValueOrDefault(cid) : null,
            t.PlayerCount,
            t.PlayingCount,
            t.IsActive)).ToList();
        return Ok(new PagedResult<TeamListDto>(items, total, skip, take, activeCount, inactiveCount));
    }

    /// <summary>Team IDs that have a stored logo. Image bytes are not included.</summary>
    [HttpGet("photos")]
    public async Task<ActionResult<IReadOnlyList<Guid>>> PhotoIds(CancellationToken ct)
    {
        var rows = await StoredPhotosAsync(ct).ConfigureAwait(false);
        return Ok(rows.Where(r => r.Version != PhotoVersionDto.FileMissing).Select(r => r.Id).ToList());
    }

    /// <summary>Stored logos with a version, so the League Admin app can sync only what changed.</summary>
    [HttpGet("photos/versions")]
    public async Task<ActionResult<IReadOnlyList<PhotoVersionDto>>> PhotoVersions(CancellationToken ct)
        => Ok(await StoredPhotosAsync(ct).ConfigureAwait(false));

    // A row may still name a file that is gone. Such a logo cannot be shown, but the app is told,
    // so it can send its own copy again.
    private async Task<List<PhotoVersionDto>> StoredPhotosAsync(CancellationToken ct)
    {
        var rows = await _db.Teams.AsNoTracking()
            .Where(t => !t.IsDeleted && t.ImagePath != null && t.ImagePath != "")
            .Select(t => new { t.Id, t.ImagePath })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return rows.Select(r => new PhotoVersionDto(
            r.Id, _images.VersionOf(_league.CurrentLeagueId, r.ImagePath) ?? PhotoVersionDto.FileMissing)).ToList();
    }

    [HttpGet("{id:guid}/image")]
    public async Task<IActionResult> GetImage(Guid id, CancellationToken ct)
    {
        var path = await _db.Teams.AsNoTracking()
            .Where(t => t.Id == id && !t.IsDeleted)
            .Select(t => t.ImagePath)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(path))
            return NotFound();

        if (!_images.TryGetFullPath(_league.CurrentLeagueId, path, out var fullPath, out var contentType))
            return NotFound();

        return PhysicalFile(fullPath, contentType);
    }

    [HttpPost("{id:guid}/image")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TeamImageStore.MaxBytes + 24_576)]
    [RequestFormLimits(MultipartBodyLengthLimit = TeamImageStore.MaxBytes + 24_576)]
    public async Task<IActionResult> UploadImage(Guid id, [FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest("Choose an image file.");
        if (file.Length > TeamImageStore.MaxBytes)
            return BadRequest("Image must be 512 KB or smaller.");

        var team = await _db.Teams.FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted, ct)
            .ConfigureAwait(false);
        if (team is null)
            return NotFound();

        try
        {
            var saved = await _images.SaveAsync(_league.CurrentLeagueId, team.Id, file, ct)
                .ConfigureAwait(false);
            if (!string.Equals(team.ImagePath, saved, StringComparison.OrdinalIgnoreCase))
                _images.Delete(_league.CurrentLeagueId, team.ImagePath);
            team.ImagePath = saved;
            team.UpdatedAtUtc = DateTime.Now;
            team.Version++;
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpDelete("{id:guid}/image")]
    public async Task<IActionResult> DeleteImage(Guid id, CancellationToken ct)
    {
        var team = await _db.Teams.FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted, ct)
            .ConfigureAwait(false);
        if (team is null)
            return NotFound();

        _images.Delete(_league.CurrentLeagueId, team.ImagePath);
        team.ImagePath = null;
        team.UpdatedAtUtc = DateTime.Now;
        team.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TeamDto>> Get(Guid id, CancellationToken ct)
    {
        var team = await _db.Teams.AsNoTracking()
            .Include(t => t.TeamPlayers)
            .FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted, ct)
            .ConfigureAwait(false);
        if (team is null)
            return NotFound();

        return Ok(ToDto(team));
    }

    [HttpPost]
    public async Task<ActionResult<TeamDto>> Create([FromBody] TeamUpsertRequest request, CancellationToken ct)
    {
        if (!TryValidateTeamName(request.Name, out var name, out var nameError))
            return BadRequest(nameError);

        if (!TryValidateRoster(request, out var playerIds, out var playingSet, out var rosterError))
            return BadRequest(rosterError);

        if (await TeamNameTakenAsync(name, excludeId: null, ct).ConfigureAwait(false))
            return BadRequest($"Team name \"{name}\" already exists.");

        try
        {
            await EnsurePlayersExistAsync(playerIds, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }

        var now = DateTime.Now;
        var team = new Team
        {
            Id = request.Id is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
            Name = name,
            CaptainPlayerId = request.CaptainPlayerId,
            IsActive = request.IsActive,
            Version = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _db.Teams.Add(team);
        foreach (var pid in playerIds)
            _db.TeamPlayers.Add(new TeamPlayer
            {
                TeamId = team.Id,
                PlayerId = pid,
                IsPlaying = playingSet.Contains(pid)
            });

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        var saved = await _db.Teams.AsNoTracking()
            .Include(t => t.TeamPlayers)
            .FirstAsync(t => t.Id == team.Id, ct)
            .ConfigureAwait(false);
        return Ok(ToDto(saved));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<TeamDto>> Update(Guid id, [FromBody] TeamUpsertRequest request, CancellationToken ct)
    {
        if (!TryValidateTeamName(request.Name, out var name, out var nameError))
            return BadRequest(nameError);

        if (!TryValidateRoster(request, out var playerIds, out var playingSet, out var rosterError))
            return BadRequest(rosterError);

        if (await TeamNameTakenAsync(name, excludeId: id, ct).ConfigureAwait(false))
            return BadRequest($"Team name \"{name}\" already exists.");

        try
        {
            await EnsurePlayersExistAsync(playerIds, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }

        var team = await _db.Teams.Include(t => t.TeamPlayers)
            .FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted, ct)
            .ConfigureAwait(false);
        if (team is null)
            return NotFound();

        team.Name = name;
        team.CaptainPlayerId = request.CaptainPlayerId;
        team.IsActive = request.IsActive;
        team.UpdatedAtUtc = DateTime.Now;
        team.Version++;

        ApplySquad(team, id, playerIds, playingSet);

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        var saved = await _db.Teams.AsNoTracking()
            .Include(t => t.TeamPlayers)
            .FirstAsync(t => t.Id == id, ct)
            .ConfigureAwait(false);
        return Ok(ToDto(saved));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var team = await _db.Teams.FirstOrDefaultAsync(t => t.Id == id, ct).ConfigureAwait(false);
        if (team is null || team.IsDeleted)
            return NoContent();

        var block = await DeleteConstraints.TeamAsync(_db, id, ct).ConfigureAwait(false);
        if (block is not null)
            return BadRequest(block);

        team.IsDeleted = true;
        team.IsActive = false;
        team.UpdatedAtUtc = DateTime.Now;
        team.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    private static bool TryValidateRoster(
        TeamUpsertRequest request,
        out List<Guid> playerIds,
        out HashSet<Guid> playingSet,
        out string error)
    {
        playerIds = TeamRoster.Distinct(request.PlayerIds);
        playingSet = new HashSet<Guid>();
        error = string.Empty;

        if (playerIds.Count == 0)
        {
            error = "Add at least one player to the squad.";
            return false;
        }

        if (request.CaptainPlayerId is not Guid cid || cid == Guid.Empty)
        {
            error = "Captain is required.";
            return false;
        }

        if (!playerIds.Contains(cid))
        {
            error = "Captain must be one of the team players.";
            return false;
        }

        if (!TeamRoster.TryResolvePlaying(playerIds, request.PlayingPlayerIds, out playingSet, out var playingError))
        {
            error = playingError ?? "Playing list is invalid.";
            return false;
        }

        return true;
    }

    private void ApplySquad(Team team, Guid teamId, IReadOnlyList<Guid> playerIds, HashSet<Guid> playingSet)
    {
        var desired = playerIds.ToHashSet();
        foreach (var remove in team.TeamPlayers.Where(tp => !desired.Contains(tp.PlayerId)).ToList())
            _db.TeamPlayers.Remove(remove);

        foreach (var tp in team.TeamPlayers)
            tp.IsPlaying = playingSet.Contains(tp.PlayerId);

        var have = team.TeamPlayers.Select(tp => tp.PlayerId).ToHashSet();
        foreach (var add in desired.Where(pid => !have.Contains(pid)))
        {
            _db.TeamPlayers.Add(new TeamPlayer
            {
                TeamId = teamId,
                PlayerId = add,
                IsPlaying = playingSet.Contains(add)
            });
        }
    }

    private async Task EnsurePlayersExistAsync(IReadOnlyList<Guid> playerIds, CancellationToken ct)
    {
        if (playerIds.Count == 0)
            return;
        var count = await _db.Players.CountAsync(p => playerIds.Contains(p.Id) && !p.IsDeleted, ct).ConfigureAwait(false);
        if (count != playerIds.Count)
            throw new InvalidOperationException("One or more players were not found on server.");
    }

    private async Task<bool> TeamNameTakenAsync(string name, Guid? excludeId, CancellationToken ct)
    {
        var key = name.ToLowerInvariant();
        return await _db.Teams.AsNoTracking()
            .AnyAsync(
                t => !t.IsDeleted
                     && (excludeId == null || t.Id != excludeId)
                     && t.Name.ToLower() == key,
                ct)
            .ConfigureAwait(false);
    }

    private static bool TryValidateTeamName(string? raw, out string name, out string error)
    {
        name = (raw ?? string.Empty).Trim();
        error = string.Empty;
        if (name.Length == 0)
        {
            error = "Team name is required.";
            return false;
        }

        if (name.Length > 120)
        {
            error = "Team name must be 120 characters or fewer.";
            return false;
        }

        return true;
    }

    private static TeamDto ToDto(Team t) => new(
        t.Id, t.Name, t.CaptainPlayerId,
        t.TeamPlayers.Select(tp => tp.PlayerId).ToList(),
        t.Version, t.UpdatedAtUtc, t.IsDeleted, t.IsActive,
        t.TeamPlayers.Where(tp => tp.IsPlaying).Select(tp => tp.PlayerId).ToList());
}
