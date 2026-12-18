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
[Route("api/matches")]
public sealed class MatchesController : ControllerBase
{
    private readonly ApiDbContext _db;

    public MatchesController(ApiDbContext db) => _db = db;

    /// <summary>Completed matches only — ongoing scoring stays on devices.</summary>
    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<MatchSummaryDto>>> GetCompletedPage(
        int skip = 0, int take = 15, string? q = null, string? captain = null, string? date = null,
        CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var query = CompletedStandaloneQuery();
        var like = Paging.LikePattern(q);
        if (like is not null)
        {
            query = query.Where(m =>
                EF.Functions.Like(m.Title.ToLower(), like) ||
                EF.Functions.Like((m.Venue ?? "").ToLower(), like) ||
                _db.Teams.Any(t => (t.Id == m.TeamAId || t.Id == m.TeamBId) && EF.Functions.Like(t.Name.ToLower(), like)));
        }
        var cap = Paging.LikePattern(captain);
        if (cap is not null)
        {
            query = query.Where(m =>
                _db.Teams.Any(t =>
                    (t.Id == m.TeamAId || t.Id == m.TeamBId) &&
                    t.CaptainPlayerId != null &&
                    _db.Players.Any(p => p.Id == t.CaptainPlayerId && EF.Functions.Like(p.FullName.ToLower(), cap))));
        }
        if (!string.IsNullOrWhiteSpace(date) && DateTime.TryParse(date, out var day))
        {
            var start = day.Date;
            var end = start.AddDays(1);
            query = query.Where(m => m.MatchDateUtc >= start && m.MatchDateUtc < end);
        }

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var matches = await query
            .OrderByDescending(m => m.MatchDateUtc)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var items = await MapCompletedAsync(matches, ct).ConfigureAwait(false);
        return Ok(new PagedResult<MatchSummaryDto>(items, total, skip, take));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MatchSummaryDto>>> GetCompleted(CancellationToken ct)
    {
        var matches = await CompletedStandaloneQuery()
            .OrderByDescending(m => m.MatchDateUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return Ok(await MapCompletedAsync(matches, ct).ConfigureAwait(false));
    }

    private IQueryable<Match> CompletedStandaloneQuery()
        => _db.Matches.AsNoTracking()
            .Where(m => !m.IsDeleted && m.Status == MatchStatus.Completed && m.TournamentId == null && m.SeriesId == null);

    private async Task<List<MatchSummaryDto>> MapCompletedAsync(List<Match> matches, CancellationToken ct)
    {
        if (matches.Count == 0)
            return [];

        var matchIds = matches.Select(m => m.Id).ToList();
        var teamIds = matches.SelectMany(m => new[] { m.TeamAId, m.TeamBId }).Distinct().ToList();

        var teams = await _db.Teams.AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
            .ConfigureAwait(false);

        var innings = await _db.Innings.AsNoTracking()
            .Where(i => matchIds.Contains(i.MatchId))
            .Include(i => i.Deliveries)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var innsByMatch = innings.GroupBy(i => i.MatchId).ToDictionary(g => g.Key, g => g.ToList());

        var squadCounts = await _db.TeamPlayers.AsNoTracking()
            .Where(tp => teamIds.Contains(tp.TeamId))
            .GroupBy(tp => tp.TeamId)
            .ToDictionaryAsync(g => g.Key, g => g.Count(), ct)
            .ConfigureAwait(false);

        var potmIds = matches
            .Where(m => m.PlayerOfTheMatchPlayerId is Guid)
            .Select(m => m.PlayerOfTheMatchPlayerId!.Value)
            .Distinct()
            .ToList();
        var potmNames = potmIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Players.AsNoTracking()
                .Where(p => potmIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
                .ConfigureAwait(false);

        return matches.Select(m =>
        {
            innsByMatch.TryGetValue(m.Id, out var matchInns);
            matchInns ??= new List<Innings>();
            var teamA = teams.GetValueOrDefault(m.TeamAId, "?");
            var teamB = teams.GetValueOrDefault(m.TeamBId, "?");
            var (aRuns, aWkts) = TeamTotals(matchInns, m.TeamAId);
            var (bRuns, bWkts) = TeamTotals(matchInns, m.TeamBId);
            var firstBat = matchInns.OrderBy(i => i.InningsNumber).FirstOrDefault()?.BattingTeamId;
            var (result, winnerId) = BuildResult(
                m, teamA, teamB, aRuns, aWkts, bRuns, bWkts, firstBat,
                MatchSquadSnapshot.SizeFor(m.SquadRosterJson, m.TeamAId, true, squadCounts.GetValueOrDefault(m.TeamAId)),
                MatchSquadSnapshot.SizeFor(m.SquadRosterJson, m.TeamBId, false, squadCounts.GetValueOrDefault(m.TeamBId)));
            string? potmName = null;
            if (m.PlayerOfTheMatchPlayerId is Guid potmId)
                potmName = potmNames.GetValueOrDefault(potmId);

            return new MatchSummaryDto(
                m.Id,
                m.Title,
                m.TeamAId,
                m.TeamBId,
                teamA,
                teamB,
                (byte)m.Status,
                (byte)m.Format,
                m.MatchDateUtc,
                m.OversLimit,
                m.Venue,
                aRuns,
                aWkts,
                bRuns,
                bWkts,
                result,
                winnerId,
                m.PlayerOfTheMatchPlayerId,
                potmName,
                (byte)m.OversMode,
                m.TournamentId,
                m.SeriesId,
                m.LiveStreamUrl);
        }).ToList();
    }

    [HttpGet("{id:guid}/analytics")]
    public async Task<ActionResult<MatchAnalyticsReport>> GetAnalytics(Guid id, CancellationToken ct)
    {
        var match = await _db.Matches.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == id && !m.IsDeleted, ct)
            .ConfigureAwait(false);
        if (match is null)
            return NotFound();

        var innings = await _db.Innings.AsNoTracking()
            .Where(i => i.MatchId == id)
            .Include(i => i.Deliveries)
            .OrderBy(i => i.InningsNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        if (innings.Count == 0)
            return NotFound();

        var teamIds = new[] { match.TeamAId, match.TeamBId };
        var teams = await _db.Teams.AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
            .ConfigureAwait(false);
        var playerIds = innings.SelectMany(i => i.Deliveries)
            .SelectMany(d => new[] { d.BatterId, d.NonStrikerId })
            .Distinct()
            .ToList();
        var names = await _db.Players.AsNoTracking()
            .Where(p => playerIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
            .ConfigureAwait(false);

        var teamA = teams.GetValueOrDefault(match.TeamAId, "Team A");
        var teamB = teams.GetValueOrDefault(match.TeamBId, "Team B");
        var rows = innings.Select(inn => (
            inn.InningsNumber,
            inn.BattingTeamId == match.TeamAId ? teamA : teamB,
            (IReadOnlyList<Delivery>)inn.Deliveries.OrderBy(d => d.Sequence).ToList()
        )).ToList();
        var result = match.Status == MatchStatus.InProgress ? "LIVE"
            : match.Status == MatchStatus.Completed ? "Completed" : "";
        return Ok(MatchAnalyticsBuilder.Build(match.Title, teamA, teamB, result, Math.Max(match.OversLimit, 1), rows, names));
    }

    /// <summary>
    /// Raw scoring rows for one match. A reinstalled device has an empty SQLite file,
    /// and the scorecard DTO cannot be scored against — this rebuilds the real graph.
    /// </summary>
    [HttpGet("{id:guid}/export")]
    public async Task<ActionResult<MatchExportDto>> GetExport(Guid id, CancellationToken ct)
    {
        var match = await _db.Matches.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == id && !m.IsDeleted, ct)
            .ConfigureAwait(false);
        if (match is null)
            return NotFound();

        var innings = await _db.Innings.AsNoTracking()
            .Where(i => i.MatchId == id)
            .OrderBy(i => i.InningsNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var deliveries = await _db.Deliveries.AsNoTracking()
            .Where(d => d.MatchId == id)
            .OrderBy(d => d.InningsId)
            .ThenBy(d => d.Sequence)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return Ok(new MatchExportDto(
            new MatchRowDto(
                match.Id,
                match.Title,
                match.TeamAId,
                match.TeamBId,
                match.TeamACaptainId,
                match.TeamBCaptainId,
                match.OversLimit,
                (byte)match.OversMode,
                (byte)match.Format,
                match.FormatId,
                match.MatchDateUtc,
                match.Venue,
                (byte)match.Status,
                match.TossWinnerTeamId,
                match.TossWinnerBatsFirst,
                match.LastBatsmanCanBatAsSingleWicket,
                match.BowlerMaxOvers,
                match.PlayerOfTheMatchPlayerId,
                match.TournamentId,
                match.TournamentFixtureId,
                match.SeriesId,
                match.SeriesFixtureId,
                match.Version,
                match.CreatedAtUtc,
                match.UpdatedAtUtc,
                match.IsDeleted,
                match.SquadRosterJson,
                match.IsLiveTelecast,
                match.LiveStreamUrl,
                match.StartedByUserId,
                match.StartedOnDeviceId),
            innings.Select(i => new InningsRowDto(
                i.Id,
                i.MatchId,
                i.InningsNumber,
                i.BattingTeamId,
                i.BowlingTeamId,
                i.IsCompleted,
                i.IsFollowOn,
                i.StartedAtUtc)).ToList(),
            deliveries.Select(d => new DeliveryRowDto(
                d.Id,
                d.MatchId,
                d.InningsId,
                d.Sequence,
                d.OverNumber,
                d.BallInOver,
                d.BatterId,
                d.NonStrikerId,
                d.BowlerId,
                d.RunsOffBat,
                d.ExtraRuns,
                (byte)d.ExtraType,
                d.IsWicket,
                (byte)d.WicketType,
                d.DismissedPlayerId,
                d.FielderId,
                d.IsDroppedCatch,
                d.IsLegalDelivery,
                d.CreatedAtUtc,
                d.Version)).ToList()));
    }

    /// <summary>Full batting/bowling scorecard for every innings of a completed match.</summary>
    [HttpGet("{id:guid}/scorecard")]
    public async Task<ActionResult<MatchScorecardDto>> GetScorecard(Guid id, CancellationToken ct)
    {
        var match = await _db.Matches.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == id && !m.IsDeleted, ct)
            .ConfigureAwait(false);
        if (match is null)
            return NotFound();

        var innings = await _db.Innings.AsNoTracking()
            .Where(i => i.MatchId == id)
            .Include(i => i.Deliveries)
            .OrderBy(i => i.InningsNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var teamIds = new[] { match.TeamAId, match.TeamBId };
        var teams = await _db.Teams.AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
            .ConfigureAwait(false);

        var squadRows = await _db.TeamPlayers.AsNoTracking()
            .Where(tp => tp.TeamId == match.TeamAId || tp.TeamId == match.TeamBId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        MatchSquadSnapshot? squadSnap = MatchSquadSnapshot.TryParse(match.SquadRosterJson);

        var playerIds = innings
            .SelectMany(i => i.Deliveries)
            .SelectMany(d => new[] { d.BatterId, d.BowlerId, d.DismissedPlayerId ?? Guid.Empty, d.FielderId ?? Guid.Empty })
            .Concat(squadRows.Select(tp => tp.PlayerId))
            .Concat(squadSnap?.PlayersOfTeamA() ?? [])
            .Concat(squadSnap?.PlayersOfTeamB() ?? [])
            .Concat(squadSnap?.SubstituteIds().AsEnumerable() ?? [])
            .Where(pid => pid != Guid.Empty)
            .Distinct()
            .ToList();
        if (match.PlayerOfTheMatchPlayerId is Guid potmInclude)
            playerIds.Add(potmInclude);
        if (match.TeamACaptainId is Guid capA)
            playerIds.Add(capA);
        if (match.TeamBCaptainId is Guid capB)
            playerIds.Add(capB);

        var names = await _db.Players.AsNoTracking()
            .Where(p => playerIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
            .ConfigureAwait(false);

        string NameOf(Guid pid) => names.GetValueOrDefault(pid, "?");

        var substituteIds = SubstituteIdsForMatch(squadSnap, squadRows, match.TeamAId, match.TeamBId);

        Guid? CaptainOf(Guid teamId)
        {
            if (teamId == match.TeamAId)
                return match.TeamACaptainId;
            if (teamId == match.TeamBId)
                return match.TeamBCaptainId;
            return null;
        }

        IReadOnlyList<(Guid Id, string Name, bool IsCaptain)> SquadOf(Guid teamId)
        {
            var captainId = CaptainOf(teamId);
            IEnumerable<Guid> ids;
            if (squadSnap is not null)
            {
                ids = teamId == match.TeamAId ? squadSnap.PlayersOfTeamA()
                    : teamId == match.TeamBId ? squadSnap.PlayersOfTeamB()
                    : [];
                if (!ids.Any())
                    ids = squadRows.Where(tp => tp.TeamId == teamId && tp.IsPlaying).Select(tp => tp.PlayerId);
                if (!ids.Any())
                    ids = squadRows.Where(tp => tp.TeamId == teamId).Select(tp => tp.PlayerId);
            }
            else
            {
                ids = squadRows.Where(tp => tp.TeamId == teamId && tp.IsPlaying).Select(tp => tp.PlayerId);
                if (!ids.Any())
                    ids = squadRows.Where(tp => tp.TeamId == teamId).Select(tp => tp.PlayerId);
            }

            return ids
                .Select(id => (id, NameOf(id), captainId == id))
                .OrderBy(p => p.Item2, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var sections = new List<InningsScorecardDto>();
        foreach (var inn in innings)
        {
            var balls = inn.Deliveries.OrderBy(d => d.Sequence).ToList();
            var section = BuildInningsDto(
                inn, balls, teams, NameOf,
                CaptainOf(inn.BattingTeamId),
                CaptainOf(inn.BowlingTeamId),
                SquadOf(inn.BattingTeamId),
                SquadOf(inn.BowlingTeamId),
                substituteIds);
            sections.Add(section);
        }

        var teamA = teams.GetValueOrDefault(match.TeamAId, "?");
        var teamB = teams.GetValueOrDefault(match.TeamBId, "?");
        var (aRuns, aWkts) = TeamTotals(innings, match.TeamAId);
        var (bRuns, bWkts) = TeamTotals(innings, match.TeamBId);
        var firstBat = innings.OrderBy(i => i.InningsNumber).FirstOrDefault()?.BattingTeamId;
        string result;
        Guid? winnerId;
        if (match.Status == MatchStatus.Completed)
        {
            (result, winnerId) = BuildResult(
                match, teamA, teamB, aRuns, aWkts, bRuns, bWkts, firstBat,
                MatchSquadSnapshot.SizeFor(match.SquadRosterJson, match.TeamAId, true, squadRows.Count(tp => tp.TeamId == match.TeamAId && tp.IsPlaying)),
                MatchSquadSnapshot.SizeFor(match.SquadRosterJson, match.TeamBId, false, squadRows.Count(tp => tp.TeamId == match.TeamBId && tp.IsPlaying)));
        }
        else
        {
            result = match.Status == MatchStatus.InProgress ? "LIVE" : "Upcoming";
            winnerId = null;
        }

        var formatText = match.Format == MatchFormat.DoubleInnings ? "Double innings" : "Single inning";
        var meta = $"{formatText} · {OversRules.ShortLabel(match.OversMode, match.OversLimit)} · {match.MatchDateUtc:dd MMM yyyy}";
        if (!string.IsNullOrWhiteSpace(match.Venue))
            meta += $" · {match.Venue}";

        var tossText = string.Empty;
        if (match.TossWinnerTeamId is Guid tossId)
        {
            var tossName = teams.GetValueOrDefault(tossId, "?");
            tossText = match.TossWinnerBatsFirst
                ? $"Toss: {tossName} elected to bat"
                : $"Toss: {tossName} elected to bowl";
        }

        string? potmName = null;
        if (match.PlayerOfTheMatchPlayerId is Guid potmId)
            potmName = names.GetValueOrDefault(potmId);

        var liveInn = innings.LastOrDefault(i => !i.IsCompleted) ?? innings.LastOrDefault();
        var liveSection = liveInn is null
            ? null
            : sections.FirstOrDefault(s => s.InningsNumber == liveInn.InningsNumber);
        var liveBalls = liveInn?.Deliveries.OrderBy(d => d.Sequence).ToList() ?? new List<Delivery>();
        var lastBall = liveBalls.LastOrDefault();
        var legal = liveBalls.Count(d => d.IsLegalDelivery);

        string BatterLine()
        {
            if (lastBall is null || liveSection is null)
                return "—";
            var row = liveSection.Batting.FirstOrDefault(b => b.PlayerId == lastBall.BatterId);
            return row is null ? "—" : $"{row.Name}  {row.Runs}({row.Balls})";
        }

        string BowlerLine()
        {
            if (lastBall is null || liveSection is null)
                return "—";
            var row = liveSection.Bowling.FirstOrDefault(b => b.PlayerId == lastBall.BowlerId);
            if (row is null)
                return "—";
            var o = row.BallsBowled / 6;
            var b = row.BallsBowled % 6;
            return $"{row.Name}  {o}.{b}-{row.Maidens}-{row.RunsConceded}-{row.Wickets}";
        }

        string NonStrikerLine()
        {
            if (lastBall is null || liveSection is null)
                return "—";
            var row = liveSection.Batting.FirstOrDefault(b =>
                b.PlayerId == lastBall.NonStrikerId && b.PlayerId != lastBall.BatterId);
            return row is null ? "—" : $"{row.Name}  {row.Runs}({row.Balls})";
        }

        var overNo = lastBall?.OverNumber;
        var thisOver = overNo is int on
            ? liveBalls.Where(d => d.OverNumber == on).Select(ToOverBallDto).ToList()
            : new List<OverBallMarkDto>();

        var (isChase, chaseNeed, rrr) = ComputeChase(match, innings);

        return Ok(new MatchScorecardDto
        {
            MatchId = match.Id,
            Title = match.Title,
            TeamAId = match.TeamAId,
            TeamBId = match.TeamBId,
            TeamAName = teamA,
            TeamBName = teamB,
            TeamARuns = aRuns,
            TeamAWickets = aWkts,
            TeamBRuns = bRuns,
            TeamBWickets = bWkts,
            ResultText = result,
            MetaLine = meta,
            TossText = tossText,
            WinnerTeamId = winnerId,
            PlayerOfTheMatchPlayerId = match.PlayerOfTheMatchPlayerId,
            PlayerOfTheMatchName = potmName,
            LiveStreamUrl = match.LiveStreamUrl,
            CurrentBatter = BatterLine(),
            CurrentBowler = BowlerLine(),
            CurrentOver = $"{legal / 6}.{legal % 6}",
            TotalOvers = match.OversMode == Models.OversMode.Unlimited
                ? "Unlimited"
                : match.OversLimit.ToString(),
            CurrentNonStriker = NonStrikerLine(),
            BugTeamScore = liveSection is null ? "—" : $"{liveSection.BattingTeamName} {liveSection.TotalRuns}/{liveSection.Wickets}",
            CurrentRunRate = legal == 0 || liveSection is null
                ? "-"
                : Math.Round(liveSection.TotalRuns * 6.0 / legal, 2).ToString("0.00"),
            ThisOver = thisOver,
            Status = (byte)match.Status,
            IsChase = isChase,
            ChaseNeedText = chaseNeed,
            RequiredRunRate = rrr,
            TeamACaptainName = match.TeamACaptainId is Guid ac ? NameOf(ac) : null,
            TeamBCaptainName = match.TeamBCaptainId is Guid bc ? NameOf(bc) : null,
            Innings = sections
        });
    }

    [HttpGet("{id:guid}/players/{playerId:guid}/report")]
    public async Task<ActionResult<PlayerMatchReportDto>> GetPlayerReport(Guid id, Guid playerId, CancellationToken ct)
    {
        var match = await _db.Matches.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == id && !m.IsDeleted, ct)
            .ConfigureAwait(false);
        if (match is null)
            return NotFound();

        var innings = await _db.Innings.AsNoTracking()
            .Where(i => i.MatchId == id)
            .Include(i => i.Deliveries)
            .OrderBy(i => i.InningsNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var teamIds = new[] { match.TeamAId, match.TeamBId };
        var teams = await _db.Teams.AsNoTracking()
            .Where(t => teamIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
            .ConfigureAwait(false);

        var squadRows = await _db.TeamPlayers.AsNoTracking()
            .Where(tp => tp.TeamId == match.TeamAId || tp.TeamId == match.TeamBId)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var squadSnap = MatchSquadSnapshot.TryParse(match.SquadRosterJson);

        var playerIds = innings
            .SelectMany(i => i.Deliveries)
            .SelectMany(d => new[] { d.BatterId, d.BowlerId, d.DismissedPlayerId ?? Guid.Empty, d.FielderId ?? Guid.Empty })
            .Concat(squadRows.Select(tp => tp.PlayerId))
            .Append(playerId)
            .Where(pid => pid != Guid.Empty)
            .Distinct()
            .ToList();

        var names = await _db.Players.AsNoTracking()
            .Where(p => playerIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
            .ConfigureAwait(false);

        var teamA = teams.GetValueOrDefault(match.TeamAId, "Team A");
        var teamB = teams.GetValueOrDefault(match.TeamBId, "Team B");
        var playerName = names.GetValueOrDefault(playerId, "Player");
        var onA = squadSnap?.PlayersOfTeamA().Contains(playerId) == true
                  || squadRows.Any(tp => tp.TeamId == match.TeamAId && tp.PlayerId == playerId);
        var teamName = onA ? teamA
            : squadSnap?.PlayersOfTeamB().Contains(playerId) == true
              || squadRows.Any(tp => tp.TeamId == match.TeamBId && tp.PlayerId == playerId)
                ? teamB
                : string.Empty;

        var rows = innings.Select(inn => (
            inn.InningsNumber,
            inn.BattingTeamId == match.TeamAId ? teamA : teamB,
            (IReadOnlyList<Delivery>)inn.Deliveries.OrderBy(d => d.Sequence).ToList()
        )).ToList();

        return Ok(PlayerMatchReportBuilder.Build(playerId, playerName, teamName, match.Title, rows, names));
    }

    private static (bool IsChase, string ChaseNeed, string RequiredRunRate) ComputeChase(
        Match match, IReadOnlyList<Innings> innings)
    {
        if (match.Status != MatchStatus.InProgress)
            return (false, string.Empty, "-");

        var liveInn = innings.LastOrDefault(i => !i.IsCompleted);
        if (liveInn is null)
            return (false, string.Empty, "-");

        var currentRuns = liveInn.Deliveries.Sum(d => d.RunsOffBat + d.ExtraRuns);
        var legal = liveInn.Deliveries.Count(d => d.IsLegalDelivery);
        var matchLegal = innings.Sum(i => i.Deliveries.Count(d => d.IsLegalDelivery));
        var remaining = OversRules.BallsRemaining(match.OversMode, match.OversLimit, legal, matchLegal);

        int InnRuns(Innings inn) => inn.Deliveries.Sum(d => d.RunsOffBat + d.ExtraRuns);
        int CompletedTeamRuns(Guid teamId) => innings
            .Where(i => i.BattingTeamId == teamId && i.Id != liveInn.Id)
            .Sum(InnRuns);

        static string NeedText(int target, int need, int? ballsRemaining, Models.OversMode mode)
        {
            if (need == 0)
                return $"Target {target} achieved";
            if (mode == Models.OversMode.Unlimited || ballsRemaining is null)
                return $"Need {need} runs  ·  Target {target}";
            var oversLeft = $"{ballsRemaining.Value / 6}.{ballsRemaining.Value % 6}";
            return $"Need {need} from {ballsRemaining} balls ({oversLeft} ov)  ·  Target {target}";
        }

        static string Rate(int need, int? ballsRemaining)
        {
            if (need == 0)
                return "0.00";
            if (ballsRemaining is not int left || left <= 0)
                return "-";
            return Math.Round(need * 6.0 / left, 2).ToString("0.00");
        }

        if (match.Format == MatchFormat.SingleInning && liveInn.InningsNumber == 2)
        {
            var first = innings.FirstOrDefault(i => i.InningsNumber == 1);
            var target = (first is null ? 0 : InnRuns(first)) + 1;
            var need = Math.Max(0, target - currentRuns);
            return (true, NeedText(target, need, remaining, match.OversMode), Rate(need, remaining));
        }

        if (match.Format == MatchFormat.DoubleInnings && liveInn.InningsNumber >= 4)
        {
            var inningsTarget = CompletedTeamRuns(liveInn.BowlingTeamId) - CompletedTeamRuns(liveInn.BattingTeamId) + 1;
            if (inningsTarget < 1)
                inningsTarget = 1;
            var need = Math.Max(0, inningsTarget - currentRuns);
            return (true, NeedText(inningsTarget, need, remaining, match.OversMode), Rate(need, remaining));
        }

        return (false, string.Empty, "-");
    }

    private static OverBallMarkDto ToOverBallDto(Delivery d)
    {
        if (d.IsWicket)
            return new OverBallMarkDto { Text = "W", Kind = "wicket" };
        if (d.ExtraType == ExtraType.Wide)
            return new OverBallMarkDto { Text = "wd", Kind = "extra" };
        if (d.ExtraType == ExtraType.NoBall)
            return new OverBallMarkDto { Text = "nb", Kind = "extra" };
        var runs = d.RunsOffBat + (d.ExtraType is ExtraType.Bye or ExtraType.LegBye ? d.ExtraRuns : 0);
        if (runs >= 6)
            return new OverBallMarkDto { Text = "6", Kind = "six" };
        if (runs == 4)
            return new OverBallMarkDto { Text = "4", Kind = "four" };
        if (runs == 0)
            return new OverBallMarkDto { Text = "•", Kind = "dot" };
        return new OverBallMarkDto { Text = runs.ToString(), Kind = "run" };
    }

    private static string FormatExtrasBreakdown(IReadOnlyList<Delivery> balls)
    {
        var total = balls.Sum(d => d.ExtraRuns);
        if (total == 0)
            return "Extras 0";
        var wd = balls.Where(d => d.ExtraType == ExtraType.Wide).Sum(d => d.ExtraRuns);
        var nb = balls.Where(d => d.ExtraType == ExtraType.NoBall).Sum(d => d.ExtraRuns);
        var b = balls.Where(d => d.ExtraType == ExtraType.Bye).Sum(d => d.ExtraRuns);
        var lb = balls.Where(d => d.ExtraType == ExtraType.LegBye).Sum(d => d.ExtraRuns);
        var bits = new List<string>();
        if (wd > 0) bits.Add($"wd {wd}");
        if (nb > 0) bits.Add($"nb {nb}");
        if (b > 0) bits.Add($"b {b}");
        if (lb > 0) bits.Add($"lb {lb}");
        return bits.Count == 0 ? $"Extras {total}" : $"Extras {total} ({string.Join(", ", bits)})";
    }

    private static string FormatFallOfWickets(IReadOnlyList<Delivery> balls, Func<Guid, string> nameOf)
    {
        var runs = 0;
        var wkts = 0;
        var legal = 0;
        var parts = new List<string>();
        foreach (var d in balls)
        {
            runs += d.RunsOffBat + d.ExtraRuns;
            if (d.IsLegalDelivery)
                legal++;
            if (!d.IsWicket)
                continue;
            wkts++;
            var whoId = d.DismissedPlayerId is Guid id && id != Guid.Empty ? id : d.BatterId;
            parts.Add($"{runs}/{wkts} ({nameOf(whoId)}, {legal / 6}.{legal % 6})");
        }

        return parts.Count == 0 ? string.Empty : $"FOW: {string.Join(" · ", parts)}";
    }

    private static InningsScorecardDto BuildInningsDto(
        Innings inn,
        List<Delivery> deliveries,
        Dictionary<Guid, string> teams,
        Func<Guid, string> rawNameOf,
        Guid? battingCaptainId = null,
        Guid? bowlingCaptainId = null,
        IReadOnlyList<(Guid Id, string Name, bool IsCaptain)>? battingSquad = null,
        IReadOnlyList<(Guid Id, string Name, bool IsCaptain)>? bowlingSquad = null,
        IReadOnlySet<Guid>? substituteIds = null)
    {
        string NameOf(Guid id)
        {
            var n = rawNameOf(id);
            if (battingCaptainId == id || bowlingCaptainId == id)
                return $"{n} (C)";
            return n;
        }
        string FielderOf(Guid id)
        {
            var n = rawNameOf(id);
            if (substituteIds is not null && substituteIds.Contains(id))
                n = $"{n} (Substitute)";
            return n;
        }

        var battingOrder = new List<Guid>();
        foreach (var d in deliveries)
        {
            if (!battingOrder.Contains(d.BatterId))
                battingOrder.Add(d.BatterId);
        }

        var batting = new List<BattingRowDto>();
        foreach (var pid in battingOrder)
        {
            var faced = deliveries.Where(d => d.BatterId == pid).ToList();
            var outDelivery = deliveries.LastOrDefault(d => d.IsWicket && d.DismissedPlayerId == pid);
            batting.Add(new BattingRowDto
            {
                PlayerId = pid,
                Name = rawNameOf(pid),
                Runs = faced.Sum(d => d.RunsOffBat),
                Balls = faced.Count(d => d.IsLegalDelivery),
                Fours = faced.Count(d => d.RunsOffBat == 4),
                Sixes = faced.Count(d => d.RunsOffBat == 6),
                IsOut = outDelivery is not null,
                IsCaptain = battingCaptainId == pid,
                Dismissal = outDelivery is null ? string.Empty : FormatDismissal(outDelivery, NameOf, FielderOf)
            });
        }

        var bowlingOrder = new List<Guid>();
        foreach (var d in deliveries)
        {
            if (!bowlingOrder.Contains(d.BowlerId))
                bowlingOrder.Add(d.BowlerId);
        }

        var bowling = new List<BowlingRowDto>();
        foreach (var pid in bowlingOrder)
        {
            var bowled = deliveries.Where(d => d.BowlerId == pid).ToList();
            bowling.Add(new BowlingRowDto
            {
                PlayerId = pid,
                Name = rawNameOf(pid),
                BallsBowled = bowled.Count(d => d.IsLegalDelivery),
                RunsConceded = bowled.Sum(d => d.RunsOffBat + d.ExtraRuns),
                Wickets = bowled.Count(d =>
                    d.IsWicket && d.WicketType is not WicketType.RunOut and not WicketType.Retired and not WicketType.None),
                Maidens = CountMaidens(bowled),
                Wides = bowled.Where(d => d.ExtraType == ExtraType.Wide).Sum(d => d.ExtraRuns),
                NoBalls = bowled.Where(d => d.ExtraType == ExtraType.NoBall).Sum(d => d.ExtraRuns),
                Byes = bowled.Where(d => d.ExtraType == ExtraType.Bye).Sum(d => d.ExtraRuns),
                LegByes = bowled.Where(d => d.ExtraType == ExtraType.LegBye).Sum(d => d.ExtraRuns),
                IsCaptain = bowlingCaptainId == pid
            });
        }

        return new InningsScorecardDto
        {
            InningsNumber = inn.InningsNumber,
            BattingTeamId = inn.BattingTeamId,
            BowlingTeamId = inn.BowlingTeamId,
            BattingTeamName = teams.GetValueOrDefault(inn.BattingTeamId, "?"),
            BowlingTeamName = teams.GetValueOrDefault(inn.BowlingTeamId, "?"),
            IsFollowOn = inn.IsFollowOn,
            Extras = deliveries.Sum(d => d.ExtraRuns),
            TotalRuns = deliveries.Sum(d => d.RunsOffBat + d.ExtraRuns),
            Wickets = deliveries.Count(d => d.IsWicket),
            Batting = batting,
            Bowling = bowling,
            DidNotBatText = FormatDidNotLine("Did not bat", battingSquad, battingOrder),
            DidNotBowlText = FormatDidNotLine("Did not bowl", bowlingSquad, bowlingOrder),
            OversFaced = $"{deliveries.Count(d => d.IsLegalDelivery) / 6}.{deliveries.Count(d => d.IsLegalDelivery) % 6}",
            ExtrasText = FormatExtrasBreakdown(deliveries),
            FallOfWicketsText = FormatFallOfWickets(deliveries, rawNameOf)
        };
    }

    private static string FormatDidNotLine(
        string label,
        IReadOnlyList<(Guid Id, string Name, bool IsCaptain)>? squad,
        IEnumerable<Guid> usedIds)
    {
        if (squad is null || squad.Count == 0)
            return string.Empty;

        var used = usedIds as HashSet<Guid> ?? usedIds.ToHashSet();
        var leftover = squad
            .Where(p => !used.Contains(p.Id) && !string.IsNullOrWhiteSpace(p.Name) && p.Name != "?")
            .Select(p => p.IsCaptain ? $"{p.Name} (C)" : p.Name)
            .ToList();
        return leftover.Count == 0
            ? string.Empty
            : $"{label}: {string.Join(", ", leftover)}";
    }

    private static HashSet<Guid> SubstituteIdsForMatch(
        MatchSquadSnapshot? snap,
        IReadOnlyList<TeamPlayer> squadRows,
        Guid teamAId,
        Guid teamBId)
    {
        var ids = new HashSet<Guid>();
        if (snap is not null)
        {
            foreach (var id in snap.SubstituteIds())
                ids.Add(id);
        }

        void AddBench(Guid teamId, IReadOnlyList<Guid> playing)
        {
            var chosen = playing.ToHashSet();
            foreach (var tp in squadRows.Where(r => r.TeamId == teamId && !chosen.Contains(r.PlayerId)))
                ids.Add(tp.PlayerId);
        }

        var playingA = snap?.PlayersOfTeamA() ?? [];
        var playingB = snap?.PlayersOfTeamB() ?? [];
        if (playingA.Count > 0)
            AddBench(teamAId, playingA);
        else
        {
            foreach (var tp in squadRows.Where(r => r.TeamId == teamAId && !r.IsPlaying))
                ids.Add(tp.PlayerId);
        }

        if (playingB.Count > 0)
            AddBench(teamBId, playingB);
        else
        {
            foreach (var tp in squadRows.Where(r => r.TeamId == teamBId && !r.IsPlaying))
                ids.Add(tp.PlayerId);
        }

        return ids;
    }

    private static int CountMaidens(List<Delivery> bowled)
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

    private static string FormatDismissal(Delivery d, Func<Guid, string> nameOf, Func<Guid, string>? fielderOf = null)
    {
        var field = fielderOf ?? nameOf;
        var how = d.WicketType switch
        {
            WicketType.Bowled => "b",
            WicketType.Caught => d.FielderId is Guid f ? $"c {field(f)} b" : "c b",
            WicketType.Lbw => "lbw b",
            WicketType.RunOut => d.FielderId is Guid f ? $"run out ({field(f)})" : "run out",
            WicketType.Stumped => d.FielderId is Guid f ? $"st {field(f)} b" : "st b",
            WicketType.HitWicket => "hit wicket b",
            WicketType.Retired => "retired",
            _ => "out"
        };

        if (d.WicketType is WicketType.RunOut or WicketType.Retired)
            return how;

        return $"{how} {nameOf(d.BowlerId)}";
    }

    private static (int Runs, int Wickets) TeamTotals(IReadOnlyList<Innings> inns, Guid teamId)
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

    /// <summary>
    /// Batting-first winner → "won by X runs". Chasing winner → "won by X wickets"
    /// (remaining wickets = squad size, minus 1 if last man cannot bat alone).
    /// </summary>
    private static (string Text, Guid? WinnerId) BuildResult(
        Match match,
        string teamA,
        string teamB,
        int aRuns,
        int aWkts,
        int bRuns,
        int bWkts,
        Guid? firstBattingTeamId,
        int teamASquadSize,
        int teamBSquadSize)
    {
        if (aRuns == bRuns)
            return ("Match tied — both teams level", null);

        Guid winnerId;
        string winName;
        int winRuns, winWkts, loseRuns;
        if (aRuns > bRuns)
        {
            winnerId = match.TeamAId;
            winName = teamA;
            winRuns = aRuns;
            winWkts = aWkts;
            loseRuns = bRuns;
        }
        else
        {
            winnerId = match.TeamBId;
            winName = teamB;
            winRuns = bRuns;
            winWkts = bWkts;
            loseRuns = aRuns;
        }

        var chased = firstBattingTeamId is Guid first && first != winnerId;
        if (chased)
        {
            var squadSize = winnerId == match.TeamAId ? teamASquadSize : teamBSquadSize;
            var remaining = MatchResultRules.WicketsRemaining(
                squadSize, winWkts, match.LastBatsmanCanBatAsSingleWicket);
            var unit = remaining == 1 ? "wicket" : "wickets";
            return ($"{winName} won by {remaining} {unit}", winnerId);
        }

        var margin = winRuns - loseRuns;
        var runUnit = margin == 1 ? "run" : "runs";
        return ($"{winName} won by {margin} {runUnit}", winnerId);
    }
}
