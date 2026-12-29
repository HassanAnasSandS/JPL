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
[Route("api/players")]
public sealed class PlayersController : ControllerBase
{
    private readonly ApiDbContext _db;
    private readonly PlayerImageStore _images;
    private readonly IApiLeagueScope _league;

    public PlayersController(ApiDbContext db, PlayerImageStore images, IApiLeagueScope league)
    {
        _db = db;
        _images = images;
        _league = league;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PlayerDto>>> GetAll(CancellationToken ct)
    {
        var list = await _db.Players.AsNoTracking()
            .Where(p => !p.IsDeleted)
            .OrderBy(p => p.FullName)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(list.Select(ToDto).ToList());
    }

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<PlayerDto>>> GetPage(
        int skip = 0, int take = 15, string? q = null, string? status = null,
        string? role = null, string? hand = null, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var baseQuery = _db.Players.AsNoTracking().Where(p => !p.IsDeleted);
        var activeCount = await baseQuery.CountAsync(p => p.IsActive, ct).ConfigureAwait(false);
        var inactiveCount = await baseQuery.CountAsync(p => !p.IsActive, ct).ConfigureAwait(false);

        var query = baseQuery;
        var like = Paging.LikePattern(q);
        if (like is not null)
            query = query.Where(p => EF.Functions.Like(p.FullName.ToLower(), like));
        if (string.Equals(status, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(p => p.IsActive);
        else if (status is "inactive" or "deactive")
            query = query.Where(p => !p.IsActive);
        query = WhereRole(query, role);
        query = WhereHand(query, hand);

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var list = await query
            .OrderByDescending(p => p.IsActive)
            .ThenBy(p => p.FullName)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(new PagedResult<PlayerDto>(list.Select(ToDto).ToList(), total, skip, take, activeCount, inactiveCount));
    }

    // Role and batting style are free text ("WK", "Wicket-keeper batter", "Right-hand"), so match by words.
    // Same rules as PlayerListFilter in the app, which filters the League Admin's local copy.
    private static IQueryable<Player> WhereRole(IQueryable<Player> query, string? role)
        => role?.ToLowerInvariant() switch
        {
            "batter" => query.Where(p => EF.Functions.Like(p.PlayingRole!.ToLower(), "%bat%")
                                         && !EF.Functions.Like(p.PlayingRole!.ToLower(), "%all%")
                                         && !EF.Functions.Like(p.PlayingRole!.ToLower(), "%keep%")
                                         && !EF.Functions.Like(p.PlayingRole!.ToLower(), "%wk%")),
            "bowler" => query.Where(p => EF.Functions.Like(p.PlayingRole!.ToLower(), "%bowl%")
                                         && !EF.Functions.Like(p.PlayingRole!.ToLower(), "%all%")),
            "allrounder" => query.Where(p => EF.Functions.Like(p.PlayingRole!.ToLower(), "%all%round%")),
            "keeper" => query.Where(p => EF.Functions.Like(p.PlayingRole!.ToLower(), "%keep%")
                                         || EF.Functions.Like(p.PlayingRole!.ToLower(), "%wk%")),
            _ => query
        };

    private static IQueryable<Player> WhereHand(IQueryable<Player> query, string? hand)
        => hand?.ToLowerInvariant() switch
        {
            "right" => query.Where(p => EF.Functions.Like(p.BattingStyle!.ToLower(), "%right%")
                                        || EF.Functions.Like(p.BattingStyle!.ToLower(), "rh%")),
            "left" => query.Where(p => EF.Functions.Like(p.BattingStyle!.ToLower(), "%left%")
                                       || EF.Functions.Like(p.BattingStyle!.ToLower(), "lh%")),
            _ => query
        };

    /// <summary>Player IDs that have a stored photo. Image bytes are not included.</summary>
    [HttpGet("photos")]
    public async Task<ActionResult<IReadOnlyList<Guid>>> PhotoIds(CancellationToken ct)
    {
        var rows = await StoredPhotosAsync(ct).ConfigureAwait(false);
        return Ok(rows.Where(r => r.Version != PhotoVersionDto.FileMissing).Select(r => r.Id).ToList());
    }

    /// <summary>Stored photos with a version, so the League Admin app can sync only what changed.</summary>
    [HttpGet("photos/versions")]
    public async Task<ActionResult<IReadOnlyList<PhotoVersionDto>>> PhotoVersions(CancellationToken ct)
        => Ok(await StoredPhotosAsync(ct).ConfigureAwait(false));

    // A row may still name a file that is gone. Such a photo cannot be shown, but the app is told,
    // so it can send its own copy again.
    private async Task<List<PhotoVersionDto>> StoredPhotosAsync(CancellationToken ct)
    {
        var rows = await _db.Players.AsNoTracking()
            .Where(p => !p.IsDeleted && p.ImagePath != null && p.ImagePath != "")
            .Select(p => new { p.Id, p.ImagePath })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return rows.Select(r => new PhotoVersionDto(
            r.Id, _images.VersionOf(_league.CurrentLeagueId, r.ImagePath) ?? PhotoVersionDto.FileMissing)).ToList();
    }

    [HttpGet("{id:guid}/image")]
    public async Task<IActionResult> GetImage(Guid id, CancellationToken ct)
    {
        var path = await _db.Players.AsNoTracking()
            .Where(p => p.Id == id && !p.IsDeleted)
            .Select(p => p.ImagePath)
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
    [RequestSizeLimit(PlayerImageStore.MaxBytes + 24_576)]
    [RequestFormLimits(MultipartBodyLengthLimit = PlayerImageStore.MaxBytes + 24_576)]
    public async Task<IActionResult> UploadImage(Guid id, [FromForm] IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest("Choose an image file.");
        if (file.Length > PlayerImageStore.MaxBytes)
            return BadRequest("Image must be 512 KB or smaller.");

        var player = await _db.Players.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct)
            .ConfigureAwait(false);
        if (player is null)
            return NotFound();

        try
        {
            var saved = await _images.SaveAsync(_league.CurrentLeagueId, player.Id, file, ct)
                .ConfigureAwait(false);
            if (!string.Equals(player.ImagePath, saved, StringComparison.OrdinalIgnoreCase))
                _images.Delete(_league.CurrentLeagueId, player.ImagePath);
            player.ImagePath = saved;
            player.UpdatedAtUtc = DateTime.Now;
            player.Version++;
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
        var player = await _db.Players.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct)
            .ConfigureAwait(false);
        if (player is null)
            return NotFound();

        _images.Delete(_league.CurrentLeagueId, player.ImagePath);
        player.ImagePath = null;
        player.UpdatedAtUtc = DateTime.Now;
        player.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PlayerDto>> Get(Guid id, CancellationToken ct)
    {
        var p = await _db.Players.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct)
            .ConfigureAwait(false);
        if (p is null)
            return NotFound();

        return Ok(ToDto(p));
    }

    [HttpPost]
    public async Task<ActionResult<PlayerDto>> Create([FromBody] PlayerUpsertRequest request, CancellationToken ct)
    {
        if (!TryValidatePlayerName(request.FullName, out var name, out var error))
            return BadRequest(error);

        if (await PlayerNameTakenAsync(_db, name, excludeId: null, ct).ConfigureAwait(false))
            return BadRequest($"Player name \"{name}\" already exists.");

        var now = DateTime.Now;
        var player = new Player
        {
            Id = request.Id is { } id && id != Guid.Empty ? id : Guid.NewGuid(),
            FullName = name,
            IsActive = request.IsActive,
            NickName = TrimTo(request.NickName, 40),
            PlayingRole = TrimTo(request.PlayingRole, 40),
            BattingStyle = TrimTo(request.BattingStyle, 40),
            BowlingStyle = TrimTo(request.BowlingStyle, 60),
            Bio = TrimTo(request.Bio, 500),
            Version = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _db.Players.Add(player);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(player));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<PlayerDto>> Update(Guid id, [FromBody] PlayerUpsertRequest request, CancellationToken ct)
    {
        if (!TryValidatePlayerName(request.FullName, out var name, out var error))
            return BadRequest(error);

        var player = await _db.Players.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted, ct).ConfigureAwait(false);
        if (player is null)
            return NotFound();

        if (await PlayerNameTakenAsync(_db, name, excludeId: id, ct).ConfigureAwait(false))
            return BadRequest($"Player name \"{name}\" already exists.");

        player.FullName = name;
        player.IsActive = request.IsActive;
        player.NickName = TrimTo(request.NickName, 40);
        player.PlayingRole = TrimTo(request.PlayingRole, 40);
        player.BattingStyle = TrimTo(request.BattingStyle, 40);
        player.BowlingStyle = TrimTo(request.BowlingStyle, 60);
        player.Bio = TrimTo(request.Bio, 500);
        player.UpdatedAtUtc = DateTime.Now;
        player.Version++;

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(player));
    }

    internal static async Task<bool> PlayerNameTakenAsync(ApiDbContext db, string name, Guid? excludeId, CancellationToken ct)
    {
        var key = name.ToLowerInvariant();
        return await db.Players.AsNoTracking()
            .AnyAsync(
                p => !p.IsDeleted
                     && (excludeId == null || p.Id != excludeId)
                     && p.FullName.ToLower() == key,
                ct)
            .ConfigureAwait(false);
    }

    internal static bool TryValidatePlayerName(string? raw, out string name, out string error)
    {
        name = (raw ?? string.Empty).Trim();
        error = string.Empty;
        if (name.Length == 0)
        {
            error = "Player name is required.";
            return false;
        }

        if (name.Length > 120)
        {
            error = "Player name must be 120 characters or fewer.";
            return false;
        }

        return true;
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var player = await _db.Players.FirstOrDefaultAsync(p => p.Id == id, ct).ConfigureAwait(false);
        if (player is null || player.IsDeleted)
            return NoContent();

        var block = await DeleteConstraints.PlayerAsync(_db, id, ct).ConfigureAwait(false);
        if (block is not null)
            return BadRequest(block);

        player.IsDeleted = true;
        player.UpdatedAtUtc = DateTime.Now;
        player.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    private static PlayerDto ToDto(Player p) => new(
        p.Id, p.FullName,
        p.Version, p.UpdatedAtUtc, p.IsDeleted, p.IsActive,
        p.NickName, p.PlayingRole, p.BattingStyle, p.BowlingStyle, p.Bio);

    internal static string? TrimTo(string? raw, int max)
    {
        var s = raw?.Trim();
        if (string.IsNullOrWhiteSpace(s))
            return null;
        return s.Length <= max ? s : s[..max];
    }
}
