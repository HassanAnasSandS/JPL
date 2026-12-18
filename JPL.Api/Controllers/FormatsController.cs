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
[Route("api/formats")]
public sealed class FormatsController : ControllerBase
{
    private readonly ApiDbContext _db;

    public FormatsController(ApiDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FormatDto>>> List(CancellationToken ct)
    {
        var list = await _db.Formats.AsNoTracking()
            .Where(f => !f.IsDeleted)
            .OrderBy(f => f.Name)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(list.Select(ToDto).ToList());
    }

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<FormatDto>>> GetPage(
        int skip = 0, int take = 15, string? q = null, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var query = _db.Formats.AsNoTracking().Where(f => !f.IsDeleted);
        var like = Paging.LikePattern(q);
        if (like is not null)
            query = query.Where(f => EF.Functions.Like(f.Name.ToLower(), like));
        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var list = await query.OrderBy(f => f.Name).Skip(skip).Take(take).ToListAsync(ct).ConfigureAwait(false);
        return Ok(new PagedResult<FormatDto>(list.Select(ToDto).ToList(), total, skip, take));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FormatDto>> Get(Guid id, CancellationToken ct)
    {
        var entity = await _db.Formats.AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == id && !f.IsDeleted, ct)
            .ConfigureAwait(false);
        return entity is null ? NotFound() : Ok(ToDto(entity));
    }

    [HttpPost]
    public async Task<ActionResult<FormatDto>> Create([FromBody] FormatUpsertRequest request, CancellationToken ct)
    {
        var name = RequireName(request.Name);
        var (kind, mode, overs) = ValidateSettings(request);
        var dup = await _db.Formats.AsNoTracking()
            .AnyAsync(f => !f.IsDeleted && f.Name.ToLower() == name.ToLower(), ct)
            .ConfigureAwait(false);
        if (dup) return BadRequest(new { message = $"Format \"{name}\" already exists." });

        var now = DateTime.Now;
        var entity = new Format
        {
            Id = request.Id is Guid g && g != Guid.Empty ? g : Guid.NewGuid(),
            Name = name,
            Kind = kind,
            OversLimit = overs,
            OversMode = mode,
            Version = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _db.Formats.Add(entity);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(entity));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<FormatDto>> Update(Guid id, [FromBody] FormatUpsertRequest request, CancellationToken ct)
    {
        var entity = await _db.Formats.FirstOrDefaultAsync(f => f.Id == id && !f.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null) return NotFound();

        var name = RequireName(request.Name);
        var (kind, mode, overs) = ValidateSettings(request);
        var dup = await _db.Formats.AsNoTracking()
            .AnyAsync(f => !f.IsDeleted && f.Id != id && f.Name.ToLower() == name.ToLower(), ct)
            .ConfigureAwait(false);
        if (dup) return BadRequest(new { message = $"Format \"{name}\" already exists." });

        entity.Name = name;
        entity.Kind = kind;
        entity.OversLimit = overs;
        entity.OversMode = mode;
        entity.UpdatedAtUtc = DateTime.Now;
        entity.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(entity));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var entity = await _db.Formats.FirstOrDefaultAsync(f => f.Id == id && !f.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null) return NotFound();

        var block = await DeleteConstraints.FormatAsync(_db, id, ct).ConfigureAwait(false);
        if (block is not null)
            return BadRequest(block);

        entity.IsDeleted = true;
        entity.UpdatedAtUtc = DateTime.Now;
        entity.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    private static string RequireName(string? name)
    {
        var n = (name ?? string.Empty).Trim();
        if (n.Length == 0) throw new InvalidOperationException("Format name is required.");
        if (n.Length > 160) throw new InvalidOperationException("Format name must be 160 characters or fewer.");
        return n;
    }

    private static (MatchFormat Format, OversMode Mode, int OversLimit) ValidateSettings(FormatUpsertRequest request)
    {
        if (request.Format is not (0 or 1))
            throw new InvalidOperationException("Format must be Single inning or Double innings.");
        var kind = (MatchFormat)request.Format;
        var mode = (OversMode)request.OversMode;
        OversRules.Validate(mode, request.OversLimit, 0);
        return (kind, mode, OversRules.StoredOversLimit(mode, request.OversLimit));
    }

    private static FormatDto ToDto(Format f) => new()
    {
        Id = f.Id,
        Name = f.Name,
        Format = (byte)f.Kind,
        OversLimit = f.OversLimit,
        OversMode = (byte)f.OversMode,
        DetailsLine = FormatCatalog.DetailsLine(f.Kind, f.OversMode, f.OversLimit),
        Hint = FormatCatalog.Hint(f.Kind, f.OversMode, f.OversLimit),
        Version = f.Version,
        CreatedAtUtc = f.CreatedAtUtc,
        UpdatedAtUtc = f.UpdatedAtUtc,
        IsDeleted = f.IsDeleted
    };
}
