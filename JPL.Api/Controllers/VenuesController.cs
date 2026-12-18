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
[Route("api/venues")]
public sealed class VenuesController : ControllerBase
{
    private readonly ApiDbContext _db;

    public VenuesController(ApiDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<VenueDto>>> List(CancellationToken ct)
    {
        var list = await _db.Venues.AsNoTracking()
            .Where(v => !v.IsDeleted)
            .OrderBy(v => v.Name)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(list.Select(ToDto).ToList());
    }

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<VenueDto>>> GetPage(
        int skip = 0, int take = 15, string? q = null, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var query = _db.Venues.AsNoTracking().Where(v => !v.IsDeleted);
        var like = Paging.LikePattern(q);
        if (like is not null)
            query = query.Where(v => EF.Functions.Like(v.Name.ToLower(), like));
        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var list = await query.OrderBy(v => v.Name).Skip(skip).Take(take).ToListAsync(ct).ConfigureAwait(false);
        return Ok(new PagedResult<VenueDto>(list.Select(ToDto).ToList(), total, skip, take));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<VenueDto>> Get(Guid id, CancellationToken ct)
    {
        var entity = await _db.Venues.AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == id && !v.IsDeleted, ct)
            .ConfigureAwait(false);
        return entity is null ? NotFound() : Ok(ToDto(entity));
    }

    [HttpPost]
    public async Task<ActionResult<VenueDto>> Create([FromBody] VenueUpsertRequest request, CancellationToken ct)
    {
        if (NameError(request.Name) is { } nameError) return BadRequest(new { message = nameError });
        var name = request.Name.Trim();
        // Idempotent create: a retry after a lost response returns the saved venue.
        if (request.Id is Guid requested && requested != Guid.Empty)
        {
            var already = await _db.Venues.AsNoTracking().FirstOrDefaultAsync(v => v.Id == requested, ct)
                .ConfigureAwait(false);
            if (already is not null)
                return already.IsDeleted
                    ? Conflict(new { message = "This venue was deleted." })
                    : Ok(ToDto(already));
        }
        var dup = await _db.Venues.AsNoTracking()
            .AnyAsync(v => !v.IsDeleted && v.Name.ToLower() == name.ToLower(), ct)
            .ConfigureAwait(false);
        if (dup) return BadRequest(new { message = $"Venue \"{name}\" already exists." });

        var now = DateTime.Now;
        var entity = new Venue
        {
            Id = request.Id is Guid g && g != Guid.Empty ? g : Guid.NewGuid(),
            Name = name,
            Version = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _db.Venues.Add(entity);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(entity));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<VenueDto>> Update(Guid id, [FromBody] VenueUpsertRequest request, CancellationToken ct)
    {
        var entity = await _db.Venues.FirstOrDefaultAsync(v => v.Id == id && !v.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null) return NotFound(new { message = "Venue not found. It may have been deleted." });

        if (NameError(request.Name) is { } nameError) return BadRequest(new { message = nameError });
        var name = request.Name.Trim();
        var dup = await _db.Venues.AsNoTracking()
            .AnyAsync(v => !v.IsDeleted && v.Id != id && v.Name.ToLower() == name.ToLower(), ct)
            .ConfigureAwait(false);
        if (dup) return BadRequest(new { message = $"Venue \"{name}\" already exists." });

        entity.Name = name;
        entity.UpdatedAtUtc = DateTime.Now;
        entity.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(entity));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var entity = await _db.Venues.FirstOrDefaultAsync(v => v.Id == id && !v.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null) return NoContent(); // already gone — delete is idempotent

        var block = await DeleteConstraints.VenueAsync(_db, id, ct).ConfigureAwait(false);
        if (block is not null)
            return BadRequest(block);

        entity.IsDeleted = true;
        entity.UpdatedAtUtc = DateTime.Now;
        entity.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    private static string? NameError(string? name)
    {
        var n = (name ?? string.Empty).Trim();
        if (n.Length == 0) return "Venue name is required.";
        if (n.Length > 160) return "Venue name must be 160 characters or fewer.";
        return null;
    }

    private static VenueDto ToDto(Venue v) => new()
    {
        Id = v.Id,
        Name = v.Name,
        Version = v.Version,
        CreatedAtUtc = v.CreatedAtUtc,
        UpdatedAtUtc = v.UpdatedAtUtc,
        IsDeleted = v.IsDeleted
    };
}
