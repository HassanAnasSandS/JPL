using Microsoft.EntityFrameworkCore;
#if JPL_CLIENT
// Also compiled into the MAUI app (see JPL.csproj): a League Admin's statistics are
// answered from the device's local database by this same code, never by the server.
using JPL.Domain;
using ApiDbContext = JPL.Data.JplDbContext;
#else
using JPL.Api.Data;
#endif
using JPL.Api.Contracts;
using JPL.Api.Models;

namespace JPL.Api.Services;

/// <summary>A statistics request the caller must fix (shown as HTTP 400 by the API).</summary>
public sealed class StatsRequestException(string message) : Exception(message);

/// <summary>
/// Every <c>/api/stats</c> read, independent of ASP.NET. <c>StatsController</c> is a thin HTTP
/// wrapper around these methods; the app calls them directly against its local database.
/// </summary>
public static class StatsEndpoints
{
    public static bool IsNetsSource(string? source)
        => string.Equals(source, "nets", StringComparison.OrdinalIgnoreCase);

    private static void EnsureRange(DateTime? fromUtc, DateTime? toExclusiveUtc, string message)
    {
        if (fromUtc is DateTime from && toExclusiveUtc is DateTime to && from >= to)
            throw new StatsRequestException(message);
    }

    private const string RangeInclusiveMessage = "From date must be before or equal to To date.";
    private const string RangeMessage = "From date must be before To date.";

    public static async Task<IReadOnlyList<MatchSummaryDto>> PlayerMatchesAsync(
        ApiDbContext db, Guid playerId, CancellationToken ct = default)
    {
        var deliveryMatchIds = await db.Deliveries.AsNoTracking()
            .Where(d => d.BatterId == playerId || d.NonStrikerId == playerId || d.BowlerId == playerId
                        || d.DismissedPlayerId == playerId || d.FielderId == playerId)
            .Select(d => d.MatchId).Distinct().ToListAsync(ct).ConfigureAwait(false);
        // Include completed matches so squad-only appearances can be resolved (same as leaderboard).
        var completed = await db.Matches.AsNoTracking()
            .Where(m => !m.IsDeleted && m.Status == MatchStatus.Completed)
            .OrderByDescending(m => m.MatchDateUtc)
            .ToListAsync(ct).ConfigureAwait(false);
        var matches = completed
            .Where(m => deliveryMatchIds.Contains(m.Id)
                        || MatchSquadSnapshot.TryParse(m.SquadRosterJson) is { } snap
                           && (snap.PlayersOfTeamA().Contains(playerId) || snap.PlayersOfTeamB().Contains(playerId)))
            .ToList();
        if (matches.Count == 0) return Array.Empty<MatchSummaryDto>();
        var teamIds = matches.SelectMany(m => new[] { m.TeamAId, m.TeamBId }).Distinct().ToList();
        var names = await db.Teams.AsNoTracking().Where(t => teamIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct).ConfigureAwait(false);
        var matchKeys = matches.Select(m => m.Id).ToList();
        var innings = await db.Innings.AsNoTracking().Where(i => matchKeys.Contains(i.MatchId))
            .Include(i => i.Deliveries).ToListAsync(ct).ConfigureAwait(false);
        return matches.Select(m =>
        {
            var a = names.GetValueOrDefault(m.TeamAId, "Team A");
            var b = names.GetValueOrDefault(m.TeamBId, "Team B");
            var rows = innings.Where(i => i.MatchId == m.Id).ToList();
            int runsA = rows.Where(i => i.BattingTeamId == m.TeamAId).SelectMany(i => i.Deliveries).Sum(d => d.RunsOffBat + d.ExtraRuns);
            int runsB = rows.Where(i => i.BattingTeamId == m.TeamBId).SelectMany(i => i.Deliveries).Sum(d => d.RunsOffBat + d.ExtraRuns);
            int wkA = rows.Where(i => i.BattingTeamId == m.TeamAId).SelectMany(i => i.Deliveries).Count(d => d.IsWicket);
            int wkB = rows.Where(i => i.BattingTeamId == m.TeamBId).SelectMany(i => i.Deliveries).Count(d => d.IsWicket);
            var playerTeamId = ResolvePlayerTeamIdForSummary(playerId, m, rows);
            var result = runsA == runsB ? "Match tied" : runsA > runsB ? $"{a} won" : $"{b} won";
            return new MatchSummaryDto(m.Id, m.Title, m.TeamAId, m.TeamBId, a, b, (byte)m.Status,
                (byte)m.Format, m.MatchDateUtc, m.OversLimit, m.Venue, runsA, wkA, runsB, wkB, result,
                runsA == runsB ? null : runsA > runsB ? m.TeamAId : m.TeamBId,
                m.PlayerOfTheMatchPlayerId,
                OversMode: (byte)m.OversMode,
                TournamentId: m.TournamentId,
                SeriesId: m.SeriesId,
                LiveStreamUrl: m.LiveStreamUrl,
                PlayerTeamId: playerTeamId);
        }).ToList();
    }

    private static Guid? ResolvePlayerTeamIdForSummary(Guid playerId, Match match, List<Innings> rows)
    {
        // Prefer bat/bowl — squad JSON can list the wrong side.
        foreach (var inn in rows)
        {
            if (inn.Deliveries.Any(d => d.BatterId == playerId))
                return inn.BattingTeamId;
        }
        foreach (var inn in rows)
        {
            if (inn.Deliveries.Any(d => d.BowlerId == playerId))
                return inn.BowlingTeamId;
        }

        var snap = MatchSquadSnapshot.TryParse(match.SquadRosterJson);
        if (snap is not null)
        {
            var teamAId = match.TeamAId != Guid.Empty ? match.TeamAId : snap.TeamAId;
            var teamBId = match.TeamBId != Guid.Empty ? match.TeamBId : snap.TeamBId;
            if (teamAId != Guid.Empty && snap.PlayersOfTeamA().Contains(playerId))
                return teamAId;
            if (teamBId != Guid.Empty && snap.PlayersOfTeamB().Contains(playerId))
                return teamBId;
        }

        var fromBalls = rows.SelectMany(i => i.Deliveries.Select(d => (Innings: i, Delivery: d)))
            .Where(x => x.Delivery.NonStrikerId == playerId
                        || x.Delivery.DismissedPlayerId == playerId
                        || x.Delivery.FielderId == playerId)
            .Select(x => x.Delivery.NonStrikerId == playerId || x.Delivery.DismissedPlayerId == playerId
                ? x.Innings.BattingTeamId
                : x.Innings.BowlingTeamId)
            .FirstOrDefault();
        return fromBalls == Guid.Empty ? null : fromBalls;
    }

    public static async Task<PagedResult<NetSessionAwardsRowDto>> NetsAwardsPageAsync(
        ApiDbContext db, int skip = 0, int take = 15, string? q = null, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var sessionsQuery = db.NetSessions.AsNoTracking()
            .Where(s => !s.IsDeleted && s.Status == NetSessionStatus.Completed);
        var search = q?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
#if JPL_CLIENT
            // SQLite LIKE has no [..] escapes; a plain contains check gives the same result.
            sessionsQuery = sessionsQuery.Where(s => s.Name.ToLower().Contains(search.ToLower()));
#else
            var like = Paging.LikePattern(search)!;
            sessionsQuery = sessionsQuery.Where(s => EF.Functions.Like(s.Name.ToLower(), like));
#endif
        }

        var total = await sessionsQuery.CountAsync(ct).ConfigureAwait(false);
        var sessions = await sessionsQuery
            .OrderByDescending(s => s.SessionDateUtc)
            .ThenBy(s => s.Name)
            .Skip(skip)
            .Take(take)
            .Select(s => new { s.Id, s.Name, s.SessionDateUtc })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        if (sessions.Count == 0)
            return new PagedResult<NetSessionAwardsRowDto>([], total, skip, take);

        var sessionIds = sessions.Select(s => s.Id).ToList();
        var balls = await db.NetDeliveries.AsNoTracking()
            .Where(d => sessionIds.Contains(d.SessionId))
            .OrderBy(d => d.Sequence)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var ballsBySession = balls.GroupBy(d => d.SessionId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var awardsBySession = new Dictionary<Guid, EventAwardsCalculator.Awards>();
        foreach (var session in sessions)
        {
            var sessionBalls = ballsBySession.GetValueOrDefault(session.Id) ?? new List<NetDelivery>();
            var deliveries = sessionBalls.Select(d => new Delivery
            {
                Id = d.Id,
                MatchId = session.Id,
                InningsId = session.Id,
                Sequence = d.Sequence,
                OverNumber = d.OverNumber,
                BallInOver = d.BallInOver,
                BatterId = d.BatterId,
                NonStrikerId = d.NonStrikerId,
                BowlerId = d.BowlerId,
                RunsOffBat = d.RunsOffBat,
                ExtraRuns = d.ExtraRuns,
                ExtraType = d.ExtraType,
                IsWicket = d.IsWicket,
                WicketType = d.WicketType,
                DismissedPlayerId = d.DismissedPlayerId,
                FielderId = d.FielderId,
                IsDroppedCatch = d.IsDroppedCatch,
                IsLegalDelivery = d.IsLegalDelivery
            }).ToList();
            awardsBySession[session.Id] = EventAwardsCalculator.ComputeNetsSession(deliveries);
        }

        var awardPlayerIds = awardsBySession.Values
            .SelectMany(a => new[] { a.PlayerOfEventId, a.BestBatsmanId, a.BestBowlerId, a.BestFielderId })
            .Where(id => id is Guid value && value != Guid.Empty)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        var names = awardPlayerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Players.AsNoTracking()
                .Where(p => awardPlayerIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
                .ConfigureAwait(false);

        string? NameOf(Guid? id)
            => id is Guid playerId ? names.GetValueOrDefault(playerId) : null;

        var rows = sessions.Select(session =>
        {
            var awards = awardsBySession[session.Id];
            return new NetSessionAwardsRowDto
            {
                SessionId = session.Id,
                SessionName = session.Name,
                SessionDateUtc = session.SessionDateUtc,
                PlayerOfTheSessionPlayerId = awards.PlayerOfEventId,
                PlayerOfTheSessionName = NameOf(awards.PlayerOfEventId),
                BestBatsmanPlayerId = awards.BestBatsmanId,
                BestBatsmanName = NameOf(awards.BestBatsmanId),
                BestBowlerPlayerId = awards.BestBowlerId,
                BestBowlerName = NameOf(awards.BestBowlerId),
                BestFielderPlayerId = awards.BestFielderId,
                BestFielderName = NameOf(awards.BestFielderId)
            };
        }).ToList();

        return new PagedResult<NetSessionAwardsRowDto>(rows, total, skip, take);
    }

    /// <summary>Dropdown options for Statistics tournament / series / match / captain filters.</summary>
    public static async Task<StatsFilterOptionsDto> FilterOptionsAsync(ApiDbContext db, CancellationToken ct = default)
    {
        var tours = await db.Tournaments.AsNoTracking()
            .Where(t => !t.IsDeleted)
            .OrderByDescending(t => t.UpdatedAtUtc)
            .Select(t => new StatsFilterOptionDto { Id = t.Id, Name = t.Name })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var series = await db.Series.AsNoTracking()
            .Where(s => !s.IsDeleted)
            .OrderByDescending(s => s.UpdatedAtUtc)
            .Select(s => new StatsFilterOptionDto { Id = s.Id, Name = s.Name })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var matchRows = await db.Matches.AsNoTracking()
            .Where(m => !m.IsDeleted && m.Status == MatchStatus.Completed)
            .OrderByDescending(m => m.MatchDateUtc)
            .Select(m => new { m.Id, m.Title, m.TeamAId, m.TeamBId, m.MatchDateUtc })
            .Take(300)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var teamIds = matchRows.SelectMany(m => new[] { m.TeamAId, m.TeamBId }).Distinct().ToList();
        var teamNames = teamIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Teams.AsNoTracking()
                .Where(t => teamIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
                .ConfigureAwait(false);

        var matches = matchRows.Select(m =>
        {
            var a = teamNames.GetValueOrDefault(m.TeamAId, "?");
            var b = teamNames.GetValueOrDefault(m.TeamBId, "?");
            var title = string.IsNullOrWhiteSpace(m.Title) ? $"{a} vs {b}" : m.Title.Trim();
            var when = m.MatchDateUtc.ToString("dd MMM yyyy");
            return new StatsFilterOptionDto { Id = m.Id, Name = $"{title} · {when}" };
        }).ToList();

        var captainMatches = await db.Matches.AsNoTracking()
            .Where(m => !m.IsDeleted && m.Status == MatchStatus.Completed)
            .Select(m => new { m.TeamAId, m.TeamBId, m.TeamACaptainId, m.TeamBCaptainId })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var captainTeamIds = captainMatches.SelectMany(m => new[] { m.TeamAId, m.TeamBId }).Distinct().ToArray();
        var captainByTeam = captainTeamIds.Length == 0
            ? new Dictionary<Guid, Guid?>()
            : await db.Teams.AsNoTracking()
                .Where(t => captainTeamIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.CaptainPlayerId, ct)
                .ConfigureAwait(false);
        var captainIds = captainMatches.SelectMany(m => new[]
            {
                m.TeamACaptainId ?? captainByTeam.GetValueOrDefault(m.TeamAId),
                m.TeamBCaptainId ?? captainByTeam.GetValueOrDefault(m.TeamBId)
            })
            .Where(id => id is Guid value && value != Guid.Empty)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();
        var captains = captainIds.Length == 0
            ? new List<StatsFilterOptionDto>()
            : await db.Players.AsNoTracking()
                .Where(p => !p.IsDeleted && captainIds.Contains(p.Id))
                .OrderBy(p => p.FullName)
                .Select(p => new StatsFilterOptionDto { Id = p.Id, Name = p.FullName })
                .ToListAsync(ct)
                .ConfigureAwait(false);

        return new StatsFilterOptionsDto
        {
            Tournaments = tours,
            Series = series,
            Matches = matches,
            Captains = captains
        };
    }

    public static async Task<IReadOnlyList<PlayerCareerDto>> LeaderboardAsync(
        ApiDbContext db,
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId, string? source,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds,
        bool attendanceFromDebut = false, bool asCaptain = false, Guid? captainPlayerId = null,
        bool captainOpponentSide = false, bool asPlayer = false, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeInclusiveMessage);
        if (IsNetsSource(source))
            return await StatsCalculator.BuildNetsLeaderboardAsync(db, fromUtc, toExclusiveUtc, ct).ConfigureAwait(false);

        return await StatsCalculator.BuildLeaderboardAsync(
                db, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds,
                attendanceFromDebut, asCaptain, captainPlayerId, captainOpponentSide, asPlayer, ct)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// One player's batting record per batting position, under the leaderboard's own filters.
    /// Always lists positions 1 to 11 (empty where the player never batted), and more if needed.
    /// </summary>
    public static async Task<IReadOnlyList<BattingPositionDto>> BattingPositionsAsync(
        ApiDbContext db, Guid playerId,
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds,
        bool asCaptain = false, Guid? captainPlayerId = null,
        bool captainOpponentSide = false, bool asPlayer = false, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeInclusiveMessage);
        var rows = new List<BattingPositionDto>();
        await StatsCalculator.BuildLeaderboardAsync(
                db, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds,
                false, asCaptain, captainPlayerId, captainOpponentSide, asPlayer, ct, playerId, rows)
            .ConfigureAwait(false);
        for (var position = 1; position <= 11; position++)
            if (rows.All(r => r.Position != position))
                rows.Add(new BattingPositionDto { Position = position });
        return rows.OrderBy(r => r.Position).ToList();
    }

    public static async Task<PagedResult<PlayerCareerDto>> LeaderboardPageAsync(
        ApiDbContext db, int skip, int take, string? q, string? sort, string? dir,
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId, string? source,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds,
        bool attendanceFromDebut = false, bool asCaptain = false, Guid? captainPlayerId = null,
        bool captainOpponentSide = false, bool asPlayer = false, CancellationToken ct = default)
    {
        var board = await LeaderboardAsync(db, fromUtc, toExclusiveUtc, venueId, source, formatIds,
            tournamentIds, seriesIds, matchIds, attendanceFromDebut, asCaptain, captainPlayerId,
            captainOpponentSide, asPlayer, ct).ConfigureAwait(false);

        IEnumerable<PlayerCareerDto> filtered = board;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var f = q.Trim();
            filtered = filtered.Where(p => p.PlayerName.Contains(f, StringComparison.OrdinalIgnoreCase));
        }

        var ordered = StatsListSort.OrderPlayers(filtered, sort, StatsListSort.Ascending(dir));
        return Paging.Slice(ordered, skip, take);
    }

    public static Task<RankingsDto> RankingsAsync(
        ApiDbContext db, DateTime? fromUtc, DateTime? toExclusiveUtc,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeInclusiveMessage);
        return StatsCalculator.BuildRankingsAsync(db, fromUtc, toExclusiveUtc, formatIds, tournamentIds,
            seriesIds, matchIds, ct);
    }

    /// <summary>Best place every player and team ever held, for clients that build the tables themselves.</summary>
    public static Task<CareerBestRanksDto> CareerBestRanksAsync(ApiDbContext db, CancellationToken ct = default)
        => StatsCalculator.BuildCareerBestRanksAsync(db, ct);

    public static async Task<PagedResult<RankingRowDto>> RankingsPageAsync(
        ApiDbContext db, int skip, int take, string? q, string? category,
        DateTime? fromUtc, DateTime? toExclusiveUtc,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct = default)
    {
        var bundle = await RankingsAsync(db, fromUtc, toExclusiveUtc, formatIds, tournamentIds,
            seriesIds, matchIds, ct).ConfigureAwait(false);
        var rows = category?.Trim().ToLowerInvariant() switch
        {
            "bowling" => bundle.Bowling,
            "allrounder" => bundle.AllRounder,
            "fielder" => bundle.Fielder,
            "captain" => bundle.Captain,
            "team" => bundle.Team,
            _ => bundle.Batting
        };
        return Paging.Slice(rows, skip, take, r => r.PlayerName, q);
    }

    public static Task<IReadOnlyList<RankingRowDto>> TeamRankingsAsync(
        ApiDbContext db, DateTime? fromUtc, DateTime? toExclusiveUtc,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeInclusiveMessage);
        return StatsCalculator.BuildTeamRankingsAsync(db, fromUtc, toExclusiveUtc, formatIds, tournamentIds,
            seriesIds, matchIds, ct);
    }

    public static Task<IReadOnlyList<TeamCareerDto>> TeamsAsync(
        ApiDbContext db, DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeInclusiveMessage);
        return StatsCalculator.BuildTeamLeaderboardAsync(db, fromUtc, toExclusiveUtc, venueId, formatIds,
            tournamentIds, seriesIds, matchIds, ct);
    }

    public static async Task<PagedResult<TeamCareerDto>> TeamsPageAsync(
        ApiDbContext db, int skip, int take, string? q, string? sort, string? dir,
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct = default)
    {
        var board = await TeamsAsync(db, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds,
            seriesIds, matchIds, ct).ConfigureAwait(false);

        IEnumerable<TeamCareerDto> filtered = board;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var f = q.Trim();
            filtered = filtered.Where(t => t.TeamName.Contains(f, StringComparison.OrdinalIgnoreCase));
        }

        var ordered = StatsListSort.OrderTeams(filtered, sort, StatsListSort.Ascending(dir));
        return Paging.Slice(ordered, skip, take);
    }

    public static Task<IReadOnlyList<TeamVsDto>> TeamVsAsync(
        ApiDbContext db, Guid teamId, DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeInclusiveMessage);
        return StatsCalculator.BuildTeamVsAsync(db, teamId, fromUtc, toExclusiveUtc, venueId, formatIds,
            tournamentIds, seriesIds, matchIds, ct);
    }

    /// <summary>One player's career row; null when the player does not exist.</summary>
    public static async Task<PlayerCareerDto?> PlayerAsync(
        ApiDbContext db, Guid playerId, string? source, CancellationToken ct = default)
    {
        var board = IsNetsSource(source)
            ? await StatsCalculator.BuildNetsLeaderboardAsync(db, ct: ct).ConfigureAwait(false)
            : await StatsCalculator.BuildLeaderboardAsync(db, ct: ct).ConfigureAwait(false);
        var row = board.FirstOrDefault(p => p.PlayerId == playerId);
        if (row is not null)
            return row;

        var player = await db.Players.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == playerId && !p.IsDeleted, ct)
            .ConfigureAwait(false);
        return player is null ? null : new PlayerCareerDto { PlayerId = player.Id, PlayerName = player.FullName };
    }

    public static Task<IReadOnlyList<ConfrontationDto>> BattingVsBowlersAsync(
        ApiDbContext db, Guid playerId, string? source, HeadToHeadFilter? filter, CancellationToken ct = default)
    {
        EnsureRange(filter?.FromUtc, filter?.ToExclusiveUtc, RangeInclusiveMessage);
        return IsNetsSource(source)
            ? StatsCalculator.BuildNetsConfrontationsAsync(db, playerId, asBatterPerspective: true, ct, filter)
            : StatsCalculator.BuildConfrontationsAsync(db, playerId, asBatterPerspective: true, ct, filter);
    }

    public static Task<IReadOnlyList<ConfrontationDto>> BowlingVsBattersAsync(
        ApiDbContext db, Guid playerId, string? source, HeadToHeadFilter? filter, CancellationToken ct = default)
    {
        EnsureRange(filter?.FromUtc, filter?.ToExclusiveUtc, RangeInclusiveMessage);
        return IsNetsSource(source)
            ? StatsCalculator.BuildNetsConfrontationsAsync(db, playerId, asBatterPerspective: false, ct, filter)
            : StatsCalculator.BuildConfrontationsAsync(db, playerId, asBatterPerspective: false, ct, filter);
    }

    public static Task<IReadOnlyList<FieldingVsDto>> FieldingVsAsync(
        ApiDbContext db, Guid playerId, string? source, HeadToHeadFilter? filter, CancellationToken ct = default)
    {
        EnsureRange(filter?.FromUtc, filter?.ToExclusiveUtc, RangeInclusiveMessage);
        return IsNetsSource(source)
            ? StatsCalculator.BuildNetsFieldingVsAsync(db, playerId, ct, filter)
            : StatsCalculator.BuildFieldingVsAsync(db, playerId, ct, filter);
    }

    public static Task<IReadOnlyList<CaptainVsDto>> CaptainVsAsync(
        ApiDbContext db, Guid playerId, HeadToHeadFilter? filter, CancellationToken ct = default)
    {
        EnsureRange(filter?.FromUtc, filter?.ToExclusiveUtc, RangeInclusiveMessage);
        return StatsCalculator.BuildCaptainVsAsync(db, playerId, ct, filter);
    }

    public static Task<IReadOnlyList<PartnershipDto>> PartnershipsAsync(
        ApiDbContext db, Guid playerId, HeadToHeadFilter? filter, CancellationToken ct = default)
    {
        EnsureRange(filter?.FromUtc, filter?.ToExclusiveUtc, RangeInclusiveMessage);
        return StatsCalculator.BuildPartnershipsAsync(db, playerId, ct, filter);
    }

    public static async Task<IReadOnlyList<PartnershipDto>> AllPartnershipsAsync(
        ApiDbContext db, DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, string? q, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeMessage);
        var all = await StatsCalculator.BuildAllPartnershipsAsync(
                db, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds, q, ct)
            .ConfigureAwait(false);
        return all.Take(100).ToList();
    }

    public static async Task<PagedResult<PartnershipDto>> AllPartnershipsPageAsync(
        ApiDbContext db, int skip, int take, string? sort, bool ascending,
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, string? q, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeMessage);
        var all = await StatsCalculator.BuildAllPartnershipsAsync(
                db, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds, q, ct)
            .ConfigureAwait(false);
        var ordered = StatsCalculator.OrderPartnerships(all, sort, ascending).ToList();
        for (var i = 0; i < ordered.Count; i++)
            ordered[i].Rank = i + 1;
        return Paging.Slice(ordered, skip, take);
    }

    public static Task<IReadOnlyList<PartnershipMatchDto>> PartnershipMatchesAsync(
        ApiDbContext db, Guid playerId, Guid partnerId, DateTime? fromUtc, DateTime? toExclusiveUtc,
        Guid? venueId, IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct = default)
    {
        EnsureRange(fromUtc, toExclusiveUtc, RangeMessage);
        if (playerId == partnerId)
            throw new StatsRequestException("Partnership players must be different.");
        return StatsCalculator.BuildPartnershipMatchesAsync(
            db, playerId, partnerId, fromUtc, toExclusiveUtc, venueId, formatIds,
            tournamentIds, seriesIds, matchIds, ct);
    }
}
