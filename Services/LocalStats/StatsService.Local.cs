using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JPL.Data;
using JPL.Domain;
using Srv = JPL.Api.Services;

namespace JPL.Services;

/// <summary>
/// League Admin statistics: computed on this device from the local SQLite league database with
/// the API's own statistics code (<see cref="Srv.StatsEndpoints"/>, linked into the app), so the
/// numbers match the server and include matches that are not synced yet. No server call is made.
/// Every other role keeps using the live API.
/// </summary>
public sealed partial class StatsService
{
    // Server DTO -> app model, the same JSON shape the API sends over HTTP.
    private static readonly JsonSerializerOptions ServerJson = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions ClientJson = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const int LocalMemoCapacity = 24;
    // Bookings / expenses come from the server, so a memoised board also ages out.
    private static readonly TimeSpan LocalMemoMaxAge = TimeSpan.FromMinutes(2);
    private readonly object _localMemoGate = new();
    private readonly Dictionary<string, (long Version, DateTime AtUtc, Task<object?> Value)> _localMemo = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _localMemoOrder = new();
    private readonly object _localRankGate = new();

    private static T FromServer<T>(object? serverValue)
    {
        var json = JsonSerializer.Serialize(serverValue, ServerJson);
        return JsonSerializer.Deserialize<T>(json, ClientJson)!;
    }

    private static IReadOnlyList<Guid>? Ids(IReadOnlyList<Guid>? ids)
    {
        if (ids is null)
            return null;
        var list = ids.Where(id => id != Guid.Empty).Distinct().ToList();
        return list.Count == 0 ? null : list;
    }

    private static Guid? Venue(Guid? venueId) => venueId is Guid id && id != Guid.Empty ? id : null;

    private static string? Source(string? source)
        => string.IsNullOrWhiteSpace(source) || string.Equals(source, "matches", StringComparison.OrdinalIgnoreCase)
            ? null
            : source;

    /// <summary>
    /// Runs a stats query against the local league database off the UI thread. Results are
    /// memoised until local data changes (<see cref="DataFreshness"/>), so paging and scrolling
    /// do not recompute the whole leaderboard each time.
    /// </summary>
    private async Task<TServer> LocalQueryAsync<TServer>(
        string operation, object request, Func<JplDbContext, CancellationToken, Task<TServer>> query,
        CancellationToken ct, bool withPayments = false)
    {
        var leagueId = _league.CurrentLeagueId ?? Guid.Empty;
        if (leagueId == Guid.Empty)
            throw new InvalidOperationException("Select a league first.");

        var key = leagueId.ToString("N") + "|" + operation + "|" + JsonSerializer.Serialize(request, ServerJson);
        var version = DataFreshness.Version;
        Task<object?> task;
        lock (_localMemoGate)
        {
            if (_localMemo.TryGetValue(key, out var hit) && hit.Version == version && !hit.Value.IsFaulted
                && !hit.Value.IsCanceled && DateTime.UtcNow - hit.AtUtc < LocalMemoMaxAge)
            {
                task = hit.Value;
            }
            else
            {
                // Not tied to the caller's token: a page closing must not poison a shared result.
                task = Task.Run(async () =>
                {
                    // Attendance / payments / expenses columns need the server's bookings and expenses.
                    using var payments = withPayments
                        ? Srv.StatsCalculator.UsePaymentRecords(await ServerPaymentRecordsAsync().ConfigureAwait(false))
                        : null;
                    await using var db = await _dbFactory.CreateDbContextAsync().ConfigureAwait(false);
                    // The API's stats tables have no soft-delete filter (its code filters itself);
                    // league isolation stays on.
                    db.IncludeSoftDeleted = true;
                    try
                    {
                        return (object?)await query(db, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Srv.StatsRequestException ex)
                    {
                        throw new InvalidOperationException(ex.Message, ex);
                    }
                });
                _localMemo[key] = (version, DateTime.UtcNow, task);
                _localMemoOrder.Remove(key);
                _localMemoOrder.AddFirst(key);
                while (_localMemoOrder.Count > LocalMemoCapacity)
                {
                    _localMemo.Remove(_localMemoOrder.Last!.Value);
                    _localMemoOrder.RemoveLast();
                }
            }
        }

        return (TServer)(await task.WaitAsync(ct).ConfigureAwait(false))!;
    }

    // ── Server bookings / expenses for the payment columns ─────────────────────────────

    private static readonly object PaymentGate = new();
    private static (Guid League, DateTime AtUtc, Srv.StatsCalculator.PaymentRecords Records)? _lastPayments;

    /// <summary>
    /// Venue bookings and expenses are server-only. Fetch them (cached briefly); offline, reuse the
    /// last copy this session saw, else leave those columns empty rather than fail the page.
    /// </summary>
    private async Task<Srv.StatsCalculator.PaymentRecords> ServerPaymentRecordsAsync()
    {
        var league = _league.CurrentLeagueId ?? Guid.Empty;
        lock (PaymentGate)
        {
            if (_lastPayments is { } cached && cached.League == league
                && DateTime.UtcNow - cached.AtUtc < LocalMemoMaxAge)
                return cached.Records;
        }

        try
        {
            var bookingsTask = _api.GetVenueBookingsAsync();
            var expensesTask = _api.GetExpensesAsync();
            await Task.WhenAll(bookingsTask, expensesTask).ConfigureAwait(false);
            var records = new Srv.StatsCalculator.PaymentRecords(
                bookingsTask.Result.Select(ToDomain).ToList(),
                expensesTask.Result.Select(ToDomain).ToList());
            lock (PaymentGate)
                _lastPayments = (league, DateTime.UtcNow, records);
            return records;
        }
        catch (Exception ex) when (ex is OfflineException or TimeoutException or HttpRequestException
                                   || NetworkUi.IsNetworkFailure(ex))
        {
            lock (PaymentGate)
            {
                if (_lastPayments is { } stale && stale.League == league)
                    return stale.Records;
            }
            return new Srv.StatsCalculator.PaymentRecords([], []);
        }
    }

    private static VenueBooking ToDomain(ApiVenueBookingDto dto) => new()
    {
        Id = dto.Id,
        VenueId = dto.VenueId,
        BookingDateUtc = dto.BookingDateUtc,
        BookedByPlayerId = dto.BookedByPlayerId,
        BookingCost = dto.BookingCost,
        IsDeleted = dto.IsDeleted,
        Participants = dto.Participants.Select(p => new VenueBookingParticipant
        {
            VenueBookingId = dto.Id,
            PlayerId = p.PlayerId,
            Status = p.Status,
            Amount = p.Amount
        }).ToList()
    };

    private static Expense ToDomain(ApiExpenseDto dto) => new()
    {
        Id = dto.Id,
        PurchasedByPlayerId = dto.PurchasedByPlayerId,
        Amount = dto.Amount,
        CreatedAtUtc = dto.CreatedAtUtc,
        IsDeleted = dto.IsDeleted,
        Contributions = dto.Contributions.Select(c => new ExpenseContribution
        {
            ExpenseId = dto.Id,
            PlayerId = c.PlayerId,
            Amount = c.Amount,
            Status = c.Status
        }).ToList()
    };

    // ── Player leaderboard ─────────────────────────────────────────────────────────────

    private Task<IReadOnlyList<Srv.PlayerCareerDto>> LocalBoardAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId, string? source,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds,
        bool attendanceFromDebut, bool asCaptain, Guid? captainPlayerId, bool captainOpponentSide,
        bool asPlayer, CancellationToken ct)
    {
        venueId = Venue(venueId);
        source = Source(source);
        formatIds = Ids(formatIds);
        tournamentIds = Ids(tournamentIds);
        seriesIds = Ids(seriesIds);
        matchIds = Ids(matchIds);
        captainPlayerId = captainPlayerId == Guid.Empty ? null : captainPlayerId;
        return LocalQueryAsync("leaderboard", new
        {
            fromUtc, toExclusiveUtc, venueId, source, formatIds, tournamentIds, seriesIds, matchIds,
            attendanceFromDebut, asCaptain, captainPlayerId, captainOpponentSide, asPlayer
        }, (db, token) => Srv.StatsEndpoints.LeaderboardAsync(db, fromUtc, toExclusiveUtc, venueId, source,
            formatIds, tournamentIds, seriesIds, matchIds, attendanceFromDebut, asCaptain, captainPlayerId,
            captainOpponentSide, asPlayer, token), ct, withPayments: true);
    }

    private async Task<IReadOnlyList<PlayerCareerSummary>> LocalLeaderboardAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId, string? source,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds,
        bool attendanceFromDebut, bool asCaptain, Guid? captainPlayerId, bool captainOpponentSide,
        bool asPlayer, CancellationToken ct)
        => FromServer<List<PlayerCareerSummary>>(await LocalBoardAsync(fromUtc, toExclusiveUtc, venueId, source,
            formatIds, tournamentIds, seriesIds, matchIds, attendanceFromDebut, asCaptain, captainPlayerId,
            captainOpponentSide, asPlayer, ct).ConfigureAwait(false));

    private async Task<ApiPagedResult<PlayerCareerSummary>> LocalLeaderboardPageAsync(
        int skip, string? q, string? sort, bool ascending,
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId, string? source,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds,
        bool attendanceFromDebut, bool asCaptain, Guid? captainPlayerId, bool captainOpponentSide,
        bool asPlayer, CancellationToken ct)
    {
        var board = await LocalBoardAsync(fromUtc, toExclusiveUtc, venueId, source, formatIds, tournamentIds,
            seriesIds, matchIds, attendanceFromDebut, asCaptain, captainPlayerId, captainOpponentSide, asPlayer,
            ct).ConfigureAwait(false);
        // Same search / sort / slice as StatsEndpoints.LeaderboardPageAsync.
        IEnumerable<Srv.PlayerCareerDto> filtered = board;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var f = q.Trim();
            filtered = filtered.Where(p => p.PlayerName.Contains(f, StringComparison.OrdinalIgnoreCase));
        }
        var dir = sort is null ? null : ascending ? "asc" : "desc";
        // OrderPlayers writes Rank onto the shared (memoised) rows: sort + copy under one lock.
        lock (_localRankGate)
        {
            var ordered = Srv.StatsListSort.OrderPlayers(filtered, sort, Srv.StatsListSort.Ascending(dir));
            return FromServer<ApiPagedResult<PlayerCareerSummary>>(Srv.Paging.Slice(ordered, skip, ListPaging.PageSize));
        }
    }

    private async Task<PlayerCareerSummary?> LocalCareerAsync(Guid playerId, string? source, CancellationToken ct)
    {
        source = Source(source);
        var board = await LocalBoardAsync(null, null, null, source, null, null, null, null,
            false, false, null, false, false, ct).ConfigureAwait(false);
        var row = board.FirstOrDefault(p => p.PlayerId == playerId);
        if (row is not null)
            return FromServer<PlayerCareerSummary>(row);
        // Not on the board: same fallback as StatsEndpoints.PlayerAsync.
        var single = await LocalQueryAsync("player", new { playerId, source },
            (db, token) => Srv.StatsEndpoints.PlayerAsync(db, playerId, source, token), ct, withPayments: true)
            .ConfigureAwait(false);
        return single is null ? null : FromServer<PlayerCareerSummary>(single);
    }

    // ── Teams ──────────────────────────────────────────────────────────────────────────

    private Task<IReadOnlyList<Srv.TeamCareerDto>> LocalTeamBoardAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
    {
        venueId = Venue(venueId);
        formatIds = Ids(formatIds);
        tournamentIds = Ids(tournamentIds);
        seriesIds = Ids(seriesIds);
        matchIds = Ids(matchIds);
        return LocalQueryAsync("teams", new { fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds },
            (db, token) => Srv.StatsEndpoints.TeamsAsync(db, fromUtc, toExclusiveUtc, venueId, formatIds,
                tournamentIds, seriesIds, matchIds, token), ct);
    }

    private async Task<IReadOnlyList<TeamCareerSummary>> LocalTeamLeaderboardAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
        => FromServer<List<TeamCareerSummary>>(await LocalTeamBoardAsync(fromUtc, toExclusiveUtc, venueId,
            formatIds, tournamentIds, seriesIds, matchIds, ct).ConfigureAwait(false));

    private async Task<ApiPagedResult<TeamCareerSummary>> LocalTeamLeaderboardPageAsync(
        int skip, string? q, string? sort, bool ascending,
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
    {
        var board = await LocalTeamBoardAsync(fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds,
            seriesIds, matchIds, ct).ConfigureAwait(false);
        // Same search / sort / slice as StatsEndpoints.TeamsPageAsync.
        IEnumerable<Srv.TeamCareerDto> filtered = board;
        if (!string.IsNullOrWhiteSpace(q))
        {
            var f = q.Trim();
            filtered = filtered.Where(t => t.TeamName.Contains(f, StringComparison.OrdinalIgnoreCase));
        }
        var dir = sort is null ? null : ascending ? "asc" : "desc";
        lock (_localRankGate)
        {
            var ordered = Srv.StatsListSort.OrderTeams(filtered, sort, Srv.StatsListSort.Ascending(dir));
            return FromServer<ApiPagedResult<TeamCareerSummary>>(Srv.Paging.Slice(ordered, skip, ListPaging.PageSize));
        }
    }

    private async Task<IReadOnlyList<TeamVsStat>> LocalTeamVsAsync(
        Guid teamId, DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
    {
        venueId = Venue(venueId);
        formatIds = Ids(formatIds);
        tournamentIds = Ids(tournamentIds);
        seriesIds = Ids(seriesIds);
        matchIds = Ids(matchIds);
        var rows = await LocalQueryAsync("team-vs",
            new { teamId, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds },
            (db, token) => Srv.StatsEndpoints.TeamVsAsync(db, teamId, fromUtc, toExclusiveUtc, venueId, formatIds,
                tournamentIds, seriesIds, matchIds, token), ct).ConfigureAwait(false);
        return FromServer<List<TeamVsStat>>(rows);
    }

    // ── Rankings ───────────────────────────────────────────────────────────────────────

    private async Task<RankingsBundle> LocalRankingsAsync(
        DateTime? fromUtc, DateTime? toExclusiveUtc,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
    {
        // Same as the API path: player rankings derived in the app from the leaderboard,
        // team table from the stats code.
        var board = await LocalLeaderboardAsync(fromUtc, toExclusiveUtc, null, null, formatIds, tournamentIds,
            seriesIds, matchIds, false, false, null, false, false, ct).ConfigureAwait(false);
        var bundle = RankingsBuilder.FromLeaderboard(board);
        formatIds = Ids(formatIds);
        tournamentIds = Ids(tournamentIds);
        seriesIds = Ids(seriesIds);
        matchIds = Ids(matchIds);
        var team = await LocalQueryAsync("team-rankings",
            new { fromUtc, toExclusiveUtc, formatIds, tournamentIds, seriesIds, matchIds },
            (db, token) => Srv.StatsEndpoints.TeamRankingsAsync(db, fromUtc, toExclusiveUtc, formatIds,
                tournamentIds, seriesIds, matchIds, token), ct).ConfigureAwait(false);
        bundle.Team = FromServer<List<RankingRow>>(team);
        var best = await LocalQueryAsync("career-best-ranks", new { },
            (db, token) => Srv.StatsEndpoints.CareerBestRanksAsync(db, token), ct).ConfigureAwait(false);
        FromServer<CareerBestRanks>(best).ApplyTo(bundle);
        return bundle;
    }

    // ── Head to head / confrontations / partnerships ───────────────────────────────────

    private async Task<IReadOnlyList<ConfrontationStat>> LocalBattingVsBowlersAsync(Guid playerId, string? source, HeadToHeadFilter? filter, CancellationToken ct)
    {
        source = Source(source);
        return FromServer<List<ConfrontationStat>>(await LocalQueryAsync("vs-bowlers", new { playerId, source, filter },
            (db, token) => Srv.StatsEndpoints.BattingVsBowlersAsync(db, playerId, source, filter, token), ct).ConfigureAwait(false));
    }

    private async Task<IReadOnlyList<ConfrontationStat>> LocalBowlingVsBattersAsync(Guid playerId, string? source, HeadToHeadFilter? filter, CancellationToken ct)
    {
        source = Source(source);
        return FromServer<List<ConfrontationStat>>(await LocalQueryAsync("vs-batters", new { playerId, source, filter },
            (db, token) => Srv.StatsEndpoints.BowlingVsBattersAsync(db, playerId, source, filter, token), ct).ConfigureAwait(false));
    }

    private async Task<IReadOnlyList<FieldingVsStat>> LocalFieldingVsAsync(Guid playerId, string? source, HeadToHeadFilter? filter, CancellationToken ct)
    {
        source = Source(source);
        return FromServer<List<FieldingVsStat>>(await LocalQueryAsync("vs-fielding", new { playerId, source, filter },
            (db, token) => Srv.StatsEndpoints.FieldingVsAsync(db, playerId, source, filter, token), ct).ConfigureAwait(false));
    }

    private async Task<IReadOnlyList<CaptainVsStat>> LocalCaptainVsAsync(Guid playerId, HeadToHeadFilter? filter, CancellationToken ct)
        => FromServer<List<CaptainVsStat>>(await LocalQueryAsync("vs-captains", new { playerId, filter },
            (db, token) => Srv.StatsEndpoints.CaptainVsAsync(db, playerId, filter, token), ct).ConfigureAwait(false));

    private async Task<IReadOnlyList<PartnershipStat>> LocalPartnershipsAsync(Guid playerId, HeadToHeadFilter? filter, CancellationToken ct)
        => FromServer<List<PartnershipStat>>(await LocalQueryAsync("partnerships-player", new { playerId, filter },
            (db, token) => Srv.StatsEndpoints.PartnershipsAsync(db, playerId, filter, token), ct).ConfigureAwait(false));

    private async Task<IReadOnlyList<BattingPositionStat>> LocalBattingPositionsAsync(
        Guid playerId, HeadToHeadFilter filter, bool asCaptain, Guid? captainPlayerId,
        bool captainOpponentSide, bool asPlayer, CancellationToken ct)
        => FromServer<List<BattingPositionStat>>(await LocalQueryAsync("batting-positions",
            new { playerId, filter, asCaptain, captainPlayerId, captainOpponentSide, asPlayer },
            (db, token) => Srv.StatsEndpoints.BattingPositionsAsync(db, playerId, filter.FromUtc,
                filter.ToExclusiveUtc, filter.VenueId, filter.FormatIds, filter.TournamentIds, filter.SeriesIds,
                filter.MatchIds, asCaptain, captainPlayerId, captainOpponentSide, asPlayer, token), ct)
            .ConfigureAwait(false));

    private async Task<IReadOnlyList<PartnershipMatchStat>> LocalPartnershipMatchesAsync(
        Guid playerId, Guid partnerId, DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
    {
        venueId = Venue(venueId);
        formatIds = Ids(formatIds);
        tournamentIds = Ids(tournamentIds);
        seriesIds = Ids(seriesIds);
        matchIds = Ids(matchIds);
        var rows = await LocalQueryAsync("partnership-matches",
            new { playerId, partnerId, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds },
            (db, token) => Srv.StatsEndpoints.PartnershipMatchesAsync(db, playerId, partnerId, fromUtc,
                toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds, token), ct).ConfigureAwait(false);
        return FromServer<List<PartnershipMatchStat>>(rows);
    }

    private Task<IReadOnlyList<Srv.PartnershipDto>> LocalAllPartnershipsAsync(
        string? query, DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
    {
        query = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        venueId = Venue(venueId);
        formatIds = Ids(formatIds);
        tournamentIds = Ids(tournamentIds);
        seriesIds = Ids(seriesIds);
        matchIds = Ids(matchIds);
        return LocalQueryAsync("partnerships",
            new { query, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds },
            (db, token) => Srv.StatsCalculator.BuildAllPartnershipsAsync(db, fromUtc, toExclusiveUtc, venueId,
                formatIds, tournamentIds, seriesIds, matchIds, query, token), ct);
    }

    private async Task<IReadOnlyList<PartnershipStat>> LocalPartnershipLeaderboardAsync(
        string? query, DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
    {
        if (fromUtc is DateTime from && toExclusiveUtc is DateTime to && from >= to)
            throw new InvalidOperationException("From date must be before To date.");
        var all = await LocalAllPartnershipsAsync(query, fromUtc, toExclusiveUtc, venueId, formatIds,
            tournamentIds, seriesIds, matchIds, ct).ConfigureAwait(false);
        // Same as StatsEndpoints.AllPartnershipsAsync.
        return FromServer<List<PartnershipStat>>(all.Take(100).ToList());
    }

    private async Task<ApiPagedResult<PartnershipStat>> LocalPartnershipLeaderboardPageAsync(
        int skip, string? query, string? sort, bool ascending,
        DateTime? fromUtc, DateTime? toExclusiveUtc, Guid? venueId,
        IReadOnlyList<Guid>? formatIds, IReadOnlyList<Guid>? tournamentIds,
        IReadOnlyList<Guid>? seriesIds, IReadOnlyList<Guid>? matchIds, CancellationToken ct)
    {
        if (fromUtc is DateTime from && toExclusiveUtc is DateTime to && from >= to)
            throw new InvalidOperationException("From date must be before To date.");
        var all = await LocalAllPartnershipsAsync(query, fromUtc, toExclusiveUtc, venueId, formatIds,
            tournamentIds, seriesIds, matchIds, ct).ConfigureAwait(false);
        // Same as StatsEndpoints.AllPartnershipsPageAsync (default sort as the app sends it).
        sort = string.IsNullOrWhiteSpace(sort) ? "PartnershipRuns" : sort;
        List<PartnershipStat> copies;
        lock (_localRankGate)
            copies = FromServer<List<PartnershipStat>>(Srv.StatsCalculator.OrderPartnerships(all, sort, ascending).ToList());
        for (var i = 0; i < copies.Count; i++)
            copies[i].Rank = i + 1;
        var offset = Math.Max(0, skip);
        return new ApiPagedResult<PartnershipStat>(
            copies.Skip(offset).Take(ListPaging.PageSize).ToList(), copies.Count, offset, ListPaging.PageSize);
    }

    // ── Filters / nets awards ──────────────────────────────────────────────────────────

    private async Task<StatsFilterOptionsDto> LocalFilterOptionsAsync(CancellationToken ct)
        => FromServer<StatsFilterOptionsDto>(await LocalQueryAsync("filter-options", new { },
            (db, token) => Srv.StatsEndpoints.FilterOptionsAsync(db, token), ct).ConfigureAwait(false));

    private async Task<ApiPagedResult<NetSessionAwardsRow>> LocalNetSessionAwardsPageAsync(
        int skip, string? query, CancellationToken ct)
    {
        query = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        return FromServer<ApiPagedResult<NetSessionAwardsRow>>(await LocalQueryAsync("nets-awards",
            new { skip, query },
            (db, token) => Srv.StatsEndpoints.NetsAwardsPageAsync(db, skip, ListPaging.PageSize, query, token), ct)
            .ConfigureAwait(false));
    }
}
