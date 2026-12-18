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
[Route("api/hall-of-fame")]
public sealed class HallOfFameController : ControllerBase
{
    private readonly ApiDbContext _db;

    public HallOfFameController(ApiDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<HallOfFameDto>> Get(
        [FromQuery] Guid[]? formatIds,
        [FromQuery] Guid[]? tournamentIds,
        [FromQuery] Guid[]? seriesIds,
        [FromQuery] Guid[]? matchIds,
        CancellationToken ct)
        => Ok(await BuildAsync(formatIds, tournamentIds, seriesIds, matchIds, ct).ConfigureAwait(false));

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<TrophyRowDto>>> GetPage(
        int skip = 0,
        int take = 15,
        string? q = null,
        string? category = null,
        [FromQuery] Guid[]? formatIds = null,
        [FromQuery] Guid[]? tournamentIds = null,
        [FromQuery] Guid[]? seriesIds = null,
        [FromQuery] Guid[]? matchIds = null,
        CancellationToken ct = default)
    {
        var bundle = await BuildAsync(formatIds, tournamentIds, seriesIds, matchIds, ct).ConfigureAwait(false);
        var rows = category?.Trim().ToLowerInvariant() switch
        {
            "captain" => bundle.CaptainTrophies,
            "tourchamp" => bundle.TournamentChampionTrophies,
            "serieschamp" => bundle.SeriesChampionTrophies,
            "potour" => bundle.PlayerOfTheTournament,
            "poseries" => bundle.PlayerOfTheSeries,
            "bestbat" => bundle.BestBatsman,
            "bestbowl" => bundle.BestBowler,
            "bestfield" => bundle.BestFielder,
            _ => bundle.PlayerOfTheMatch
        };
        return Ok(Paging.Slice(rows, skip, take, r => r.PlayerName, q));
    }

    private async Task<HallOfFameDto> BuildAsync(
        Guid[]? formatIds,
        Guid[]? tournamentIds,
        Guid[]? seriesIds,
        Guid[]? matchIds,
        CancellationToken ct)
    {
        var formatIdList = StatsCalculator.NormalizeFormatIds(formatIds);
        var tourIdFilter = StatsCalculator.NormalizeIds(tournamentIds);
        var seriesIdFilter = StatsCalculator.NormalizeIds(seriesIds);
        var matchIdFilter = StatsCalculator.NormalizeIds(matchIds);
        var eventScoped = StatsCalculator.HasEventScope(tournamentIds, seriesIds, matchIds);

        var matchQuery = _db.Matches.AsNoTracking()
            .Where(m => !m.IsDeleted && m.Status == MatchStatus.Completed);
        if (formatIdList is not null)
            matchQuery = matchQuery.Where(m => formatIdList.Contains(m.FormatId ?? Guid.Empty));
        matchQuery = StatsCalculator.ApplyEventMatchFilter(matchQuery, tournamentIds, seriesIds, matchIds);
        var matches = await matchQuery.ToListAsync(ct).ConfigureAwait(false);

        var tournamentQuery = _db.Tournaments.AsNoTracking()
            .Where(t => !t.IsDeleted && t.Status == TournamentStatus.Completed);
        if (formatIdList is not null)
            tournamentQuery = tournamentQuery.Where(t => formatIdList.Contains(t.FormatId ?? Guid.Empty));
        if (tourIdFilter is not null)
            tournamentQuery = tournamentQuery.Where(t => tourIdFilter.Contains(t.Id));
        else if (eventScoped)
        {
            var fromMatches = matches
                .Where(m => m.TournamentId is Guid)
                .Select(m => m.TournamentId!.Value)
                .Distinct()
                .ToList();
            tournamentQuery = fromMatches.Count == 0
                ? tournamentQuery.Where(_ => false)
                : tournamentQuery.Where(t => fromMatches.Contains(t.Id));
        }
        var tournaments = await tournamentQuery.ToListAsync(ct).ConfigureAwait(false);

        var potmCounts = new Dictionary<Guid, int>();
        var captainCounts = new Dictionary<Guid, int>();
        var tourChampCounts = new Dictionary<Guid, int>();
        var seriesChampCounts = new Dictionary<Guid, int>();
        var potTourCounts = new Dictionary<Guid, int>();
        var potSeriesCounts = new Dictionary<Guid, int>();
        var bestBatCounts = new Dictionary<Guid, int>();
        var bestBowlCounts = new Dictionary<Guid, int>();
        var bestFieldCounts = new Dictionary<Guid, int>();
        var playerIds = new HashSet<Guid>();

        static void Bump(Dictionary<Guid, int> map, HashSet<Guid> ids, Guid? playerId)
        {
            if (playerId is not Guid id) return;
            ids.Add(id);
            map[id] = map.GetValueOrDefault(id) + 1;
        }

        if (matches.Count > 0)
        {
            var completedMatchIds = matches.Select(m => m.Id).ToList();
            var innings = await _db.Innings.AsNoTracking()
                .Where(i => completedMatchIds.Contains(i.MatchId))
                .Include(i => i.Deliveries)
                .ToListAsync(ct)
                .ConfigureAwait(false);
            var innsByMatch = innings.GroupBy(i => i.MatchId).ToDictionary(g => g.Key, g => g.ToList());

            foreach (var m in matches)
            {
                if (m.PlayerOfTheMatchPlayerId is Guid potm)
                    playerIds.Add(potm);
                if (m.TeamACaptainId is Guid ca)
                    playerIds.Add(ca);
                if (m.TeamBCaptainId is Guid cb)
                    playerIds.Add(cb);
            }

            foreach (var m in matches)
            {
                if (m.PlayerOfTheMatchPlayerId is Guid potmId)
                    potmCounts[potmId] = potmCounts.GetValueOrDefault(potmId) + 1;

                innsByMatch.TryGetValue(m.Id, out var matchInns);
                matchInns ??= new List<Innings>();
                var (aRuns, _) = TeamTotalsLocal(matchInns, m.TeamAId);
                var (bRuns, _) = TeamTotalsLocal(matchInns, m.TeamBId);
                if (aRuns == bRuns)
                    continue;
                var winnerTeamId = aRuns > bRuns ? m.TeamAId : m.TeamBId;
                var captainId = winnerTeamId == m.TeamAId ? m.TeamACaptainId : m.TeamBCaptainId;
                if (captainId is Guid capId)
                    captainCounts[capId] = captainCounts.GetValueOrDefault(capId) + 1;
            }
        }

        if (tournaments.Count > 0)
        {
            var winnerTeamIds = tournaments
                .Where(t => t.WinnerTeamId is Guid)
                .Select(t => t.WinnerTeamId!.Value)
                .Distinct()
                .ToList();
            var teams = winnerTeamIds.Count == 0
                ? new Dictionary<Guid, Team>()
                : await _db.Teams.AsNoTracking()
                    .Where(t => winnerTeamIds.Contains(t.Id) && !t.IsDeleted)
                    .ToDictionaryAsync(t => t.Id, t => t, ct)
                    .ConfigureAwait(false);

            foreach (var tour in tournaments)
            {
                if (tour.WinnerTeamId is Guid wid
                    && teams.TryGetValue(wid, out var team)
                    && team.CaptainPlayerId is Guid capId)
                {
                    playerIds.Add(capId);
                    tourChampCounts[capId] = tourChampCounts.GetValueOrDefault(capId) + 1;
                }

                Bump(potTourCounts, playerIds, tour.PlayerOfTheTournamentPlayerId);
                Bump(bestBatCounts, playerIds, tour.BestBatsmanPlayerId);
                Bump(bestBowlCounts, playerIds, tour.BestBowlerPlayerId);
                Bump(bestFieldCounts, playerIds, tour.BestFielderPlayerId);
            }
        }

        var seriesQuery = _db.Series.AsNoTracking()
            .Where(s => !s.IsDeleted && s.Status == SeriesStatus.Completed);
        if (formatIdList is not null)
            seriesQuery = seriesQuery.Where(s => formatIdList.Contains(s.FormatId ?? Guid.Empty));
        if (seriesIdFilter is not null)
            seriesQuery = seriesQuery.Where(s => seriesIdFilter.Contains(s.Id));
        else if (eventScoped)
        {
            var fromMatches = matches
                .Where(m => m.SeriesId is Guid)
                .Select(m => m.SeriesId!.Value)
                .Distinct()
                .ToList();
            seriesQuery = fromMatches.Count == 0
                ? seriesQuery.Where(_ => false)
                : seriesQuery.Where(s => fromMatches.Contains(s.Id));
        }
        var seriesList = await seriesQuery.ToListAsync(ct).ConfigureAwait(false);

        if (seriesList.Count > 0)
        {
            var winnerTeamIds = seriesList
                .Where(s => s.WinnerTeamId is Guid && !s.IsTied)
                .Select(s => s.WinnerTeamId!.Value)
                .Distinct()
                .ToList();
            var teams = winnerTeamIds.Count == 0
                ? new Dictionary<Guid, Team>()
                : await _db.Teams.AsNoTracking()
                    .Where(t => winnerTeamIds.Contains(t.Id) && !t.IsDeleted)
                    .ToDictionaryAsync(t => t.Id, t => t, ct)
                    .ConfigureAwait(false);

            foreach (var series in seriesList)
            {
                if (!series.IsTied
                    && series.WinnerTeamId is Guid wid
                    && teams.TryGetValue(wid, out var team)
                    && team.CaptainPlayerId is Guid capId)
                {
                    playerIds.Add(capId);
                    seriesChampCounts[capId] = seriesChampCounts.GetValueOrDefault(capId) + 1;
                }

                Bump(potSeriesCounts, playerIds, series.PlayerOfTheSeriesPlayerId);
                Bump(bestBatCounts, playerIds, series.BestBatsmanPlayerId);
                Bump(bestBowlCounts, playerIds, series.BestBowlerPlayerId);
                Bump(bestFieldCounts, playerIds, series.BestFielderPlayerId);
            }
        }

        var names = playerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Players.AsNoTracking()
                .Where(p => playerIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
                .ConfigureAwait(false);

        static List<TrophyRowDto> ToRows(Dictionary<Guid, int> counts, Dictionary<Guid, string> names, string label)
            => counts
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => names.GetValueOrDefault(kv.Key, "?"), StringComparer.OrdinalIgnoreCase)
                .Select((kv, i) => new TrophyRowDto
                {
                    Rank = i + 1,
                    PlayerId = kv.Key,
                    PlayerName = names.GetValueOrDefault(kv.Key, "?"),
                    Trophies = kv.Value,
                    Detail = $"{kv.Value}× {label}"
                })
                .ToList();

        return new HallOfFameDto
        {
            PlayerOfTheMatch = ToRows(potmCounts, names, "Player of the Match"),
            CaptainTrophies = ToRows(captainCounts, names, "Captain win trophy"),
            TournamentChampionTrophies = ToRows(tourChampCounts, names, "Tournament champion (captain)"),
            SeriesChampionTrophies = ToRows(seriesChampCounts, names, "Series champion (captain)"),
            PlayerOfTheTournament = ToRows(potTourCounts, names, "Player of the Tournament"),
            PlayerOfTheSeries = ToRows(potSeriesCounts, names, "Player of the Series"),
            BestBatsman = ToRows(bestBatCounts, names, "Best Batsman"),
            BestBowler = ToRows(bestBowlCounts, names, "Best Bowler"),
            BestFielder = ToRows(bestFieldCounts, names, "Best Fielder")
        };
    }

    private static (int Runs, int Wickets) TeamTotalsLocal(IReadOnlyList<Innings> inns, Guid teamId)
    {
        var runs = 0;
        var wickets = 0;
        foreach (var inn in inns.Where(i => i.BattingTeamId == teamId))
        {
            foreach (var d in inn.Deliveries)
            {
                runs += d.RunsOffBat + d.ExtraRuns;
                if (d.IsWicket) wickets++;
            }
        }

        return (runs, wickets);
    }
}
