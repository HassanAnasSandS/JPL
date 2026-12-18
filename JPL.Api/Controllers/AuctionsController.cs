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
[Route("api/auctions")]
public sealed class AuctionsController : ControllerBase
{
    private readonly ApiDbContext _db;

    public AuctionsController(ApiDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuctionDto>>> List(CancellationToken ct)
    {
        var list = await _db.Auctions.AsNoTracking()
            .Where(a => !a.IsDeleted)
            .Include(a => a.Captains)
            .Include(a => a.Lots)
            .OrderByDescending(a => a.AuctionDateUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(list.Select(ToDto).ToList());
    }

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<AuctionDto>>> GetPage(
        int skip = 0, int take = 15, string? q = null, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var query = _db.Auctions.AsNoTracking().Where(a => !a.IsDeleted);
        var like = Paging.LikePattern(q);
        if (like is not null)
            query = query.Where(a => EF.Functions.Like(a.Title.ToLower(), like));
        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var list = await query
            .Include(a => a.Captains)
            .Include(a => a.Lots)
            .OrderByDescending(a => a.AuctionDateUtc)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(new PagedResult<AuctionDto>(list.Select(ToDto).ToList(), total, skip, take));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AuctionDto>> Get(Guid id, CancellationToken ct)
    {
        var a = await _db.Auctions.AsNoTracking()
            .Include(x => x.Captains)
            .Include(x => x.Lots)
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct)
            .ConfigureAwait(false);
        return a is null ? NotFound() : Ok(ToDto(a));
    }

    [HttpGet("report")]
    public async Task<ActionResult<IReadOnlyList<AuctionReportRowDto>>> Report(CancellationToken ct)
    {
        var auctions = await _db.Auctions.AsNoTracking()
            .Where(a => !a.IsDeleted)
            .Include(a => a.Captains)
            .Include(a => a.Lots)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var names = await _db.Players.AsNoTracking()
            .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
            .ConfigureAwait(false);

        return Ok(BuildAuctionReport(auctions, names));
    }

    [HttpPost]
    public async Task<ActionResult<AuctionDto>> Create([FromBody] AuctionUpsertRequest request, CancellationToken ct)
    {
        var err = Validate(request);
        if (err is not null) return BadRequest(new { message = err });

        // The creator recorded in the setup must be the signed-in caller.
        if (AuctionNotes.CreatorId(request.Notes) is Guid creator
            && HttpContext.Items["JplUserId"] is Guid caller
            && creator != caller)
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "An Auction/Drafting can only be created for the signed-in admin." });

        var id = request.Id is Guid g && g != Guid.Empty ? g : Guid.NewGuid();
        // Idempotent create: a retry after a lost response returns the saved row.
        var already = await _db.Auctions.AsNoTracking()
            .Include(a => a.Captains)
            .Include(a => a.Lots)
            .FirstOrDefaultAsync(a => a.Id == id, ct)
            .ConfigureAwait(false);
        if (already is not null)
        {
            return !already.IsDeleted && AuctionNotes.CreatorId(already.Notes) == AuctionNotes.CreatorId(request.Notes)
                ? Ok(ToDto(already))
                : Conflict(new { message = "This Auction/Drafting already exists." });
        }

        var now = DateTime.Now;
        var entity = new Auction
        {
            Id = id,
            Title = request.Title.Trim(),
            AuctionDateUtc = request.AuctionDateUtc,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            Version = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Captains = DedupCaptains(request.Captains)
                .Select(c => new AuctionCaptain
                {
                    AuctionId = id,
                    PlayerId = c.PlayerId,
                    WalletAmount = Math.Max(0, c.WalletAmount)
                }).ToList(),
            Lots = request.Lots.Select(l => MapLot(id, l)).ToList()
        };

        _db.Auctions.Add(entity);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(entity));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AuctionDto>> Update(Guid id, [FromBody] AuctionUpsertRequest request, CancellationToken ct)
    {
        var err = Validate(request);
        if (err is not null) return BadRequest(new { message = err });

        await using var tx = await _db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var entity = await _db.Auctions
            .FirstOrDefaultAsync(a => a.Id == id && !a.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null)
            return NotFound(new { message = "Auction/Drafting not found. It may have been deleted." });

        var currentCreator = AuctionNotes.CreatorId(entity.Notes);
        if (currentCreator is Guid owner && AuctionNotes.CreatorId(request.Notes) is Guid next && next != owner)
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "The creator of an Auction/Drafting cannot be changed." });

        // Live drafting: several devices save the same row. Claim the next version atomically;
        // a device that loaded an older copy gets 409, reloads and re-applies its pick.
        if (request.ExpectedVersion is long expected)
        {
            var claimed = await _db.Auctions
                .Where(a => a.Id == id && a.Version == expected)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Version, expected + 1), ct)
                .ConfigureAwait(false);
            if (claimed == 0)
                return Conflict(new
                {
                    code = "version_conflict",
                    message = "Someone else updated this Auction/Drafting. Reloading…"
                });
            await _db.Entry(entity).ReloadAsync(ct).ConfigureAwait(false);
        }
        else
        {
            entity.Version++;
        }

        entity.Title = request.Title.Trim();
        entity.AuctionDateUtc = request.AuctionDateUtc;
        entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        entity.UpdatedAtUtc = DateTime.Now;

        await _db.Entry(entity).Collection(a => a.Captains).LoadAsync(ct).ConfigureAwait(false);
        await _db.Entry(entity).Collection(a => a.Lots).LoadAsync(ct).ConfigureAwait(false);

        var captainRequests = DedupCaptains(request.Captains).ToDictionary(c => c.PlayerId);
        foreach (var captain in entity.Captains.ToList())
        {
            if (!captainRequests.Remove(captain.PlayerId, out var desired))
            {
                entity.Captains.Remove(captain);
                _db.AuctionCaptains.Remove(captain);
                continue;
            }

            captain.WalletAmount = Math.Max(0, desired.WalletAmount);
        }
        foreach (var captain in captainRequests.Values)
        {
            entity.Captains.Add(new AuctionCaptain
            {
                AuctionId = id,
                PlayerId = captain.PlayerId,
                WalletAmount = Math.Max(0, captain.WalletAmount)
            });
        }

        var lotRequests = request.Lots.GroupBy(l => l.PlayerId).Select(g => g.Last())
            .ToDictionary(l => l.PlayerId);
        foreach (var lot in entity.Lots.ToList())
        {
            if (!lotRequests.Remove(lot.PlayerId, out var desired))
            {
                entity.Lots.Remove(lot);
                _db.AuctionLots.Remove(lot);
                continue;
            }

            lot.BasePrice = Math.Max(0, desired.BasePrice);
            lot.IsSold = desired.IsSold;
            lot.SoldPrice = desired.IsSold ? Math.Max(0, desired.SoldPrice ?? 0) : null;
            lot.SoldToCaptainPlayerId = desired.IsSold ? desired.SoldToCaptainPlayerId : null;
        }
        foreach (var lot in lotRequests.Values)
            entity.Lots.Add(MapLot(id, lot));

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);

        await _db.Entry(entity).Collection(a => a.Captains).LoadAsync(ct).ConfigureAwait(false);
        await _db.Entry(entity).Collection(a => a.Lots).LoadAsync(ct).ConfigureAwait(false);
        return Ok(ToDto(entity));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var entity = await _db.Auctions.FirstOrDefaultAsync(a => a.Id == id && !a.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null) return NoContent(); // already gone — delete is idempotent
        if (AuctionNotes.IsMarkedComplete(entity.Notes))
            return BadRequest(new { message = "A completed Auction/Drafting cannot be deleted." });
        if (AuctionNotes.CreatorId(entity.Notes) is Guid creatorId
            && HttpContext.Items["JplUserId"] is Guid callerId
            && creatorId != callerId)
            return StatusCode(StatusCodes.Status403Forbidden,
                new { message = "Only the admin who created this Auction/Drafting can delete it." });

        entity.IsDeleted = true;
        entity.UpdatedAtUtc = DateTime.Now;
        entity.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    private static IEnumerable<AuctionCaptainRequest> DedupCaptains(IEnumerable<AuctionCaptainRequest> captains)
        => captains
            .GroupBy(c => c.PlayerId)
            .Select(g => g.Last());

    private static string? Validate(AuctionUpsertRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            return "Auction title is required.";
        var captains = DedupCaptains(request.Captains).ToList();
        if (captains.Count < 2)
            return "Select at least 2 captains.";
        if (request.Lots.Count == 0)
            return "Select at least 1 auction player.";

        // Wallets, budgets, jokers and draft turns are game rules enforced by the app (they
        // differ per Auction/Drafting kind and were never checked by Sync). The API keeps the
        // record consistent: unique players, sold players belong to a captain of this auction.
        var captainIds = captains.Select(c => c.PlayerId).ToHashSet();
        var seen = new HashSet<Guid>();
        foreach (var lot in request.Lots)
        {
            if (lot.PlayerId == Guid.Empty || !seen.Add(lot.PlayerId))
                return "Duplicate player in auction list.";
            if (lot.IsSold && (lot.SoldToCaptainPlayerId is not Guid cap || !captainIds.Contains(cap)))
                return "Sold player must be assigned to a selected captain.";
        }

        return null;
    }

    private static AuctionLot MapLot(Guid auctionId, AuctionLotRequest l)
        => new()
        {
            Id = l.Id == Guid.Empty ? Guid.NewGuid() : l.Id,
            AuctionId = auctionId,
            PlayerId = l.PlayerId,
            BasePrice = Math.Max(0, l.BasePrice),
            IsSold = l.IsSold,
            SoldPrice = l.IsSold ? Math.Max(0, l.SoldPrice ?? 0) : null,
            SoldToCaptainPlayerId = l.IsSold ? l.SoldToCaptainPlayerId : null
        };

    private static AuctionDto ToDto(Auction a) => new()
    {
        Id = a.Id,
        Title = a.Title,
        AuctionDateUtc = a.AuctionDateUtc,
        Notes = a.Notes,
        Version = a.Version,
        CreatedAtUtc = a.CreatedAtUtc,
        UpdatedAtUtc = a.UpdatedAtUtc,
        IsDeleted = a.IsDeleted,
        Captains = a.Captains.Select(c => new AuctionCaptainDto
        {
            PlayerId = c.PlayerId,
            WalletAmount = c.WalletAmount
        }).ToList(),
        Lots = a.Lots.Select(l => new AuctionLotDto
        {
            Id = l.Id,
            PlayerId = l.PlayerId,
            BasePrice = l.BasePrice,
            IsSold = l.IsSold,
            SoldPrice = l.SoldPrice,
            SoldToCaptainPlayerId = l.SoldToCaptainPlayerId
        }).ToList()
    };

    internal static List<AuctionReportRowDto> BuildAuctionReport(
        IReadOnlyList<Auction> auctions,
        IReadOnlyDictionary<Guid, string> names)
    {
        var map = new Dictionary<Guid, AuctionReportRowDto>();

        AuctionReportRowDto Row(Guid id)
        {
            if (!map.TryGetValue(id, out var row))
            {
                row = new AuctionReportRowDto
                {
                    PlayerId = id,
                    PlayerName = names.GetValueOrDefault(id, "?")
                };
                map[id] = row;
            }
            return row;
        }

        foreach (var a in auctions)
        {
            foreach (var c in a.Captains)
            {
                var row = Row(c.PlayerId);
                row.TimesAsCaptain++;
                row.TotalWalletAssigned += c.WalletAmount;
                var spent = a.Lots
                    .Where(l => l.IsSold && l.SoldToCaptainPlayerId == c.PlayerId)
                    .Sum(l => l.SoldPrice ?? 0);
                row.TotalSpentAsCaptain += spent;
            }

            foreach (var g in a.Lots.GroupBy(l => l.PlayerId))
            {
                var row = Row(g.Key);
                row.AuctionsParticipated++;
                row.TotalBasePrice += g.Sum(x => x.BasePrice);
                var sold = g.Where(x => x.IsSold && x.SoldPrice is int).Select(x => x.SoldPrice!.Value).ToList();
                row.TimesSold += sold.Count;
                row.TimesUnsold += g.Count(x => !x.IsSold);
                row.TotalSoldAmount += sold.Sum();
                if (sold.Count > 0)
                    row.HighestSoldPrice = Math.Max(row.HighestSoldPrice, sold.Max());
            }
        }

        foreach (var row in map.Values)
        {
            row.WalletRemaining = row.TotalWalletAssigned - row.TotalSpentAsCaptain;
            row.AverageSoldPrice = row.TimesSold == 0
                ? 0
                : Math.Round(row.TotalSoldAmount * 1.0 / row.TimesSold, 1);
        }

        return map.Values
            .OrderByDescending(r => r.TotalSoldAmount)
            .ThenByDescending(r => r.TotalWalletAssigned)
            .ThenBy(r => r.PlayerName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
