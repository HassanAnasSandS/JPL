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
[Route("api/netsessions")]
public sealed class NetSessionsController : ControllerBase
{
    private readonly ApiDbContext _db;

    public NetSessionsController(ApiDbContext db) => _db = db;

    /// <summary>Completed nets sessions only — setup/live scoring stays on devices and arrives via sync.</summary>
    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<NetSessionSummaryDto>>> GetCompletedPage(
        int skip = 0, int take = 15, string? q = null, string? date = null, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var query = _db.NetSessions.AsNoTracking()
            .Where(s => !s.IsDeleted && s.Status == NetSessionStatus.Completed);
        var like = Paging.LikePattern(q);
        if (like is not null)
            query = query.Where(s => EF.Functions.Like(s.Name.ToLower(), like));
        if (!string.IsNullOrWhiteSpace(date) && DateTime.TryParse(date, out var day))
        {
            var start = day.Date;
            var end = start.AddDays(1);
            query = query.Where(s => s.SessionDateUtc >= start && s.SessionDateUtc < end);
        }

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var sessions = await query
            .OrderByDescending(s => s.SessionDateUtc)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(new PagedResult<NetSessionSummaryDto>(await MapNetsAsync(sessions, ct).ConfigureAwait(false), total, skip, take));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<NetSessionSummaryDto>>> GetCompleted(CancellationToken ct)
    {
        var sessions = await _db.NetSessions.AsNoTracking()
            .Where(s => !s.IsDeleted && s.Status == NetSessionStatus.Completed)
            .OrderByDescending(s => s.SessionDateUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(await MapNetsAsync(sessions, ct).ConfigureAwait(false));
    }

    private async Task<List<NetSessionSummaryDto>> MapNetsAsync(List<NetSession> sessions, CancellationToken ct)
    {
        if (sessions.Count == 0)
            return [];

        var ids = sessions.Select(s => s.Id).ToList();
        var balls = await _db.NetDeliveries.AsNoTracking()
            .Where(d => ids.Contains(d.SessionId))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var bySession = balls.GroupBy(d => d.SessionId).ToDictionary(g => g.Key, g => g.ToList());

        return sessions.Select(s =>
        {
            bySession.TryGetValue(s.Id, out var d);
            d ??= new List<NetDelivery>();
            var legal = d.Count(x => x.IsLegalDelivery);
            return new NetSessionSummaryDto(
                s.Id,
                s.Name,
                s.SessionDateUtc,
                (byte)s.Status,
                CountRosterPlayers(s.PlayerRosterJson),
                d.Sum(x => x.RunsOffBat + x.ExtraRuns),
                d.Count(x => x.IsWicket),
                legal / 6,
                legal % 6);
        }).ToList();
    }

    [HttpGet("{id:guid}/scorecard")]
    public async Task<ActionResult<NetSessionScorecardDto>> GetScorecard(Guid id, CancellationToken ct)
    {
        var session = await _db.NetSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == id && !s.IsDeleted, ct)
            .ConfigureAwait(false);
        if (session is null)
            return NotFound();

        var deliveries = await _db.NetDeliveries.AsNoTracking()
            .Where(d => d.SessionId == id)
            .OrderBy(d => d.Sequence)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var names = await LoadNetPlayerNamesAsync(session, deliveries, ct).ConfigureAwait(false);
        string NameOf(Guid pid) => names.GetValueOrDefault(pid, "?");

        var battingOrder = new List<Guid>();
        var bowlingOrder = new List<Guid>();
        foreach (var d in deliveries)
        {
            if (d.BatterId != Guid.Empty && !battingOrder.Contains(d.BatterId))
                battingOrder.Add(d.BatterId);
            if (d.BowlerId != Guid.Empty && !bowlingOrder.Contains(d.BowlerId))
                bowlingOrder.Add(d.BowlerId);
        }

        var batting = new List<NetScorecardBattingDto>();
        foreach (var pid in battingOrder)
        {
            var spells = SplitNetBatterSpells(deliveries, pid);
            foreach (var faced in spells)
            {
                var isOut = faced.Count > 0
                            && faced[^1].IsWicket
                            && faced[^1].DismissedPlayerId == pid;
                var outBall = isOut ? faced[^1] : null;
                batting.Add(new NetScorecardBattingDto
                {
                    PlayerId = pid,
                    Name = NameOf(pid),
                    Runs = faced.Sum(d => d.RunsOffBat),
                    Balls = faced.Count(d => d.IsLegalDelivery),
                    Fours = faced.Count(d => d.RunsOffBat == 4),
                    Sixes = faced.Count(d => d.RunsOffBat == 6),
                    IsOut = isOut,
                    Outs = isOut ? 1 : 0,
                    Dismissal = outBall is null ? string.Empty : FormatNetDismissal(outBall, NameOf)
                });
            }
        }

        var bowling = bowlingOrder.Select(pid =>
        {
            var bowled = deliveries.Where(d => d.BowlerId == pid).ToList();
            var legal = bowled.Count(d => d.IsLegalDelivery);
            return new NetScorecardBowlingDto
            {
                PlayerId = pid,
                Name = NameOf(pid),
                BallsBowled = legal,
                RunsConceded = bowled.Sum(d => d.RunsOffBat + d.ExtraRuns),
                Wickets = bowled.Count(d => d.IsWicket && d.WicketType is not WicketType.RunOut and not WicketType.Retired),
                Maidens = CountNetMaidens(bowled),
                Wides = bowled.Where(d => d.ExtraType == ExtraType.Wide).Sum(d => d.ExtraRuns),
                NoBalls = bowled.Where(d => d.ExtraType == ExtraType.NoBall).Sum(d => d.ExtraRuns),
                Byes = bowled.Where(d => d.ExtraType == ExtraType.Bye).Sum(d => d.ExtraRuns),
                LegByes = bowled.Where(d => d.ExtraType == ExtraType.LegBye).Sum(d => d.ExtraRuns)
            };
        }).ToList();

        var legalAll = deliveries.Count(d => d.IsLegalDelivery);
        return Ok(new NetSessionScorecardDto
        {
            SessionId = session.Id,
            Name = session.Name,
            MetaLine = session.SessionDateUtc.ToString("dd MMM yyyy"),
            TotalRuns = deliveries.Sum(d => d.RunsOffBat + d.ExtraRuns),
            Wickets = deliveries.Count(d => d.IsWicket),
            Extras = deliveries.Sum(d => d.ExtraRuns),
            OversText = $"{legalAll / 6}.{legalAll % 6}",
            Batting = batting,
            Bowling = bowling,
            Players = names.Select(kv => new NetScorecardPlayerDto
            {
                Id = kv.Key,
                FullName = kv.Value
            }).ToList(),
            Deliveries = deliveries.Select(d => new NetScorecardDeliveryDto
            {
                Id = d.Id,
                Sequence = d.Sequence,
                OverNumber = d.OverNumber,
                BallInOver = d.BallInOver,
                BatterId = d.BatterId,
                NonStrikerId = d.NonStrikerId,
                BowlerId = d.BowlerId,
                RunsOffBat = d.RunsOffBat,
                ExtraRuns = d.ExtraRuns,
                ExtraType = (byte)d.ExtraType,
                IsWicket = d.IsWicket,
                WicketType = (byte)d.WicketType,
                DismissedPlayerId = d.DismissedPlayerId,
                FielderId = d.FielderId,
                IsDroppedCatch = d.IsDroppedCatch,
                IsLegalDelivery = d.IsLegalDelivery
            }).ToList()
        });
    }

    private async Task<Dictionary<Guid, string>> LoadNetPlayerNamesAsync(
        NetSession session, List<NetDelivery> deliveries, CancellationToken ct)
    {
        var names = new Dictionary<Guid, string>();
        try
        {
            if (!string.IsNullOrWhiteSpace(session.PlayerRosterJson))
            {
                using var doc = JsonDocument.Parse(session.PlayerRosterJson);
                if (doc.RootElement.TryGetProperty("players", out var players)
                    || doc.RootElement.TryGetProperty("Players", out players))
                {
                    foreach (var p in players.EnumerateArray())
                    {
                        Guid id = Guid.Empty;
                        if (p.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                            Guid.TryParse(idEl.GetString(), out id);
                        else if (p.TryGetProperty("Id", out idEl) && idEl.ValueKind == JsonValueKind.String)
                            Guid.TryParse(idEl.GetString(), out id);
                        var name = p.TryGetProperty("fullName", out var n) ? n.GetString()
                            : p.TryGetProperty("FullName", out n) ? n.GetString() : null;
                        if (id != Guid.Empty && !string.IsNullOrWhiteSpace(name))
                            names[id] = name;
                    }
                }
            }
        }
        catch
        {
            /* roster optional */
        }

        var ids = names.Keys
            .Concat(deliveries.SelectMany(d => new[]
            {
                d.BatterId, d.NonStrikerId, d.BowlerId,
                d.DismissedPlayerId ?? Guid.Empty, d.FielderId ?? Guid.Empty
            }))
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
            return names;

        var fromDb = await _db.Players.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
            .ConfigureAwait(false);
        foreach (var kv in fromDb)
            names[kv.Key] = kv.Value;
        return names;
    }

    private static int CountRosterPlayers(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return 0;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("players", out var players)
                || doc.RootElement.TryGetProperty("Players", out players))
                return players.GetArrayLength();
        }
        catch
        {
            /* ignore */
        }
        return 0;
    }

    private static int CountNetMaidens(List<NetDelivery> bowled)
    {
        var maidens = 0;
        var legalInOver = 0;
        var runsInOver = 0;
        foreach (var d in bowled.OrderBy(x => x.Sequence))
        {
            runsInOver += d.RunsOffBat + d.ExtraRuns;
            if (!d.IsLegalDelivery)
                continue;
            legalInOver++;
            if (legalInOver < 6)
                continue;
            if (runsInOver == 0)
                maidens++;
            legalInOver = 0;
            runsInOver = 0;
        }
        return maidens;
    }

    private static List<List<NetDelivery>> SplitNetBatterSpells(IReadOnlyList<NetDelivery> deliveries, Guid pid)
    {
        var spells = new List<List<NetDelivery>>();
        List<NetDelivery>? current = null;
        foreach (var d in deliveries)
        {
            if (d.BatterId != pid)
                continue;
            current ??= new List<NetDelivery>();
            current.Add(d);
            if (d.IsWicket && d.DismissedPlayerId == pid)
            {
                spells.Add(current);
                current = null;
            }
        }

        if (current is { Count: > 0 })
            spells.Add(current);
        return spells;
    }

    private static string FormatNetDismissal(NetDelivery d, Func<Guid, string> nameOf)
    {
        var how = d.WicketType switch
        {
            WicketType.Bowled => "b",
            WicketType.Caught => d.FielderId is Guid f ? $"c {nameOf(f)} b" : "c b",
            WicketType.Lbw => "lbw b",
            WicketType.RunOut => d.FielderId is Guid f ? $"run out ({nameOf(f)})" : "run out",
            WicketType.Stumped => d.FielderId is Guid f ? $"st {nameOf(f)} b" : "st b",
            WicketType.HitWicket => "hit wicket b",
            WicketType.Retired => "retired",
            _ => "out"
        };
        if (d.WicketType is WicketType.RunOut or WicketType.Retired)
            return how;
        return $"{how} {nameOf(d.BowlerId)}";
    }
}
