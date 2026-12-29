using Microsoft.AspNetCore.Mvc;
using JPL.Api.Contracts;
using JPL.Api.Data;
using JPL.Api.Services;

namespace JPL.Api.Controllers;

/// <summary>
/// HTTP wrapper for <see cref="StatsEndpoints"/>. All statistics logic lives there so the app can
/// run the exact same code against a League Admin's local database.
/// </summary>
[ApiController]
[Route("api/stats")]
public sealed class StatsController : ControllerBase
{
    private readonly ApiDbContext _db;

    public StatsController(ApiDbContext db) => _db = db;

    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> query)
    {
        try
        {
            return Ok(await query().ConfigureAwait(false));
        }
        catch (StatsRequestException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpGet("players/{playerId:guid}/matches")]
    public Task<ActionResult<IReadOnlyList<MatchSummaryDto>>> PlayerMatches(Guid playerId, CancellationToken ct)
        => Run(() => StatsEndpoints.PlayerMatchesAsync(_db, playerId, ct));

    [HttpGet("nets/awards/page")]
    public Task<ActionResult<PagedResult<NetSessionAwardsRowDto>>> NetsAwardsPage(
        int skip = 0, int take = 15, string? q = null, CancellationToken ct = default)
        => Run(() => StatsEndpoints.NetsAwardsPageAsync(_db, skip, take, q, ct));

    /// <summary>Dropdown options for Statistics tournament / series / match filters.</summary>
    [HttpGet("filter-options")]
    public async Task<ActionResult<StatsFilterOptionsDto>> FilterOptions(CancellationToken ct)
    {
        try
        {
            return Ok(await StatsEndpoints.FilterOptionsAsync(_db, ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Client navigated away / cancelled — not a server fault (avoids debugger break).
            return new EmptyResult();
        }
    }

    /// <summary>Full player leaderboard from server SQL database (synced match deliveries).</summary>
    [HttpGet("leaderboard")]
    public Task<ActionResult<IReadOnlyList<PlayerCareerDto>>> Leaderboard(
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toExclusiveUtc,
        [FromQuery] Guid? venueId,
        [FromQuery] string? source,
        [FromQuery] Guid[]? formatIds,
        [FromQuery] Guid[]? tournamentIds,
        [FromQuery] Guid[]? seriesIds,
        [FromQuery] Guid[]? matchIds,
        [FromQuery] bool attendanceFromDebut = false,
        [FromQuery] bool asCaptain = false,
        [FromQuery] Guid? captainPlayerId = null,
        [FromQuery] bool captainOpponentSide = false,
        [FromQuery] bool asPlayer = false,
        CancellationToken ct = default)
        => Run(() => StatsEndpoints.LeaderboardAsync(_db, fromUtc, toExclusiveUtc, venueId, source,
            formatIds, tournamentIds, seriesIds, matchIds, attendanceFromDebut, asCaptain, captainPlayerId,
            captainOpponentSide, asPlayer, ct));

    [HttpGet("leaderboard/page")]
    public Task<ActionResult<PagedResult<PlayerCareerDto>>> LeaderboardPage(
        int skip = 0,
        int take = 15,
        string? q = null,
        string? sort = null,
        string? dir = null,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toExclusiveUtc = null,
        [FromQuery] Guid? venueId = null,
        [FromQuery] string? source = null,
        [FromQuery] Guid[]? formatIds = null,
        [FromQuery] Guid[]? tournamentIds = null,
        [FromQuery] Guid[]? seriesIds = null,
        [FromQuery] Guid[]? matchIds = null,
        [FromQuery] bool attendanceFromDebut = false,
        [FromQuery] bool asCaptain = false,
        [FromQuery] Guid? captainPlayerId = null,
        [FromQuery] bool captainOpponentSide = false,
        [FromQuery] bool asPlayer = false,
        CancellationToken ct = default)
        => Run(() => StatsEndpoints.LeaderboardPageAsync(_db, skip, take, q, sort, dir, fromUtc,
            toExclusiveUtc, venueId, source, formatIds, tournamentIds, seriesIds, matchIds,
            attendanceFromDebut, asCaptain, captainPlayerId, captainOpponentSide, asPlayer, ct));

    /// <summary>One player's batting record per batting position (Statistics · Batting).</summary>
    [HttpGet("batting-positions/{playerId:guid}")]
    public Task<ActionResult<IReadOnlyList<BattingPositionDto>>> BattingPositions(
        Guid playerId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toExclusiveUtc,
        [FromQuery] Guid? venueId,
        [FromQuery] Guid[]? formatIds,
        [FromQuery] Guid[]? tournamentIds,
        [FromQuery] Guid[]? seriesIds,
        [FromQuery] Guid[]? matchIds,
        [FromQuery] bool asCaptain = false,
        [FromQuery] Guid? captainPlayerId = null,
        [FromQuery] bool captainOpponentSide = false,
        [FromQuery] bool asPlayer = false,
        CancellationToken ct = default)
        => Run(() => StatsEndpoints.BattingPositionsAsync(_db, playerId, fromUtc, toExclusiveUtc, venueId,
            formatIds, tournamentIds, seriesIds, matchIds, asCaptain, captainPlayerId, captainOpponentSide,
            asPlayer, ct));

    /// <summary>Batting / Bowling / All-rounder / Fielder / Captain / Team rankings from server DB.</summary>
    [HttpGet("rankings")]
    public Task<ActionResult<RankingsDto>> Rankings(
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toExclusiveUtc,
        [FromQuery] Guid[]? formatIds,
        [FromQuery] Guid[]? tournamentIds,
        [FromQuery] Guid[]? seriesIds,
        [FromQuery] Guid[]? matchIds,
        CancellationToken ct)
        => Run(() => StatsEndpoints.RankingsAsync(_db, fromUtc, toExclusiveUtc, formatIds, tournamentIds,
            seriesIds, matchIds, ct));

    /// <summary>Best rank ever held, per category, over all completed matches.</summary>
    [HttpGet("rankings/career-best")]
    public Task<ActionResult<CareerBestRanksDto>> CareerBestRanks(CancellationToken ct)
        => Run(() => StatsEndpoints.CareerBestRanksAsync(_db, ct));

    [HttpGet("rankings/page")]
    public Task<ActionResult<PagedResult<RankingRowDto>>> RankingsPage(
        int skip = 0,
        int take = 15,
        string? q = null,
        string? category = null,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toExclusiveUtc = null,
        [FromQuery] Guid[]? formatIds = null,
        [FromQuery] Guid[]? tournamentIds = null,
        [FromQuery] Guid[]? seriesIds = null,
        [FromQuery] Guid[]? matchIds = null,
        CancellationToken ct = default)
        => Run(() => StatsEndpoints.RankingsPageAsync(_db, skip, take, q, category, fromUtc, toExclusiveUtc,
            formatIds, tournamentIds, seriesIds, matchIds, ct));

    /// <summary>Team table from all completed matches. Win 2 · Tie 1 · then NRR.</summary>
    [HttpGet("team-rankings")]
    public Task<ActionResult<IReadOnlyList<RankingRowDto>>> TeamRankings(
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toExclusiveUtc,
        [FromQuery] Guid[]? formatIds,
        [FromQuery] Guid[]? tournamentIds,
        [FromQuery] Guid[]? seriesIds,
        [FromQuery] Guid[]? matchIds,
        CancellationToken ct)
        => Run(() => StatsEndpoints.TeamRankingsAsync(_db, fromUtc, toExclusiveUtc, formatIds, tournamentIds,
            seriesIds, matchIds, ct));

    /// <summary>Team leaderboard for Statistics · Teams (matches, NRR, tournaments, series).</summary>
    [HttpGet("teams")]
    public Task<ActionResult<IReadOnlyList<TeamCareerDto>>> Teams(
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toExclusiveUtc,
        [FromQuery] Guid? venueId,
        [FromQuery] Guid[]? formatIds,
        [FromQuery] Guid[]? tournamentIds,
        [FromQuery] Guid[]? seriesIds,
        [FromQuery] Guid[]? matchIds,
        CancellationToken ct)
        => Run(() => StatsEndpoints.TeamsAsync(_db, fromUtc, toExclusiveUtc, venueId, formatIds, tournamentIds,
            seriesIds, matchIds, ct));

    [HttpGet("teams/page")]
    public Task<ActionResult<PagedResult<TeamCareerDto>>> TeamsPage(
        int skip = 0,
        int take = 15,
        string? q = null,
        string? sort = null,
        string? dir = null,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toExclusiveUtc = null,
        [FromQuery] Guid? venueId = null,
        [FromQuery] Guid[]? formatIds = null,
        [FromQuery] Guid[]? tournamentIds = null,
        [FromQuery] Guid[]? seriesIds = null,
        [FromQuery] Guid[]? matchIds = null,
        CancellationToken ct = default)
        => Run(() => StatsEndpoints.TeamsPageAsync(_db, skip, take, q, sort, dir, fromUtc, toExclusiveUtc,
            venueId, formatIds, tournamentIds, seriesIds, matchIds, ct));

    /// <summary>1 vs 1 for one team vs every opponent faced (Statistics · Teams detail).</summary>
    [HttpGet("teams/{teamId:guid}/vs")]
    public Task<ActionResult<IReadOnlyList<TeamVsDto>>> TeamVs(
        Guid teamId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toExclusiveUtc,
        [FromQuery] Guid? venueId,
        [FromQuery] Guid[]? formatIds,
        [FromQuery] Guid[]? tournamentIds,
        [FromQuery] Guid[]? seriesIds,
        [FromQuery] Guid[]? matchIds,
        CancellationToken ct)
        => Run(() => StatsEndpoints.TeamVsAsync(_db, teamId, fromUtc, toExclusiveUtc, venueId, formatIds,
            tournamentIds, seriesIds, matchIds, ct));

    [HttpGet("players/{playerId:guid}")]
    public async Task<ActionResult<PlayerCareerDto>> Player(
        Guid playerId,
        [FromQuery] string? source,
        CancellationToken ct)
    {
        var row = await StatsEndpoints.PlayerAsync(_db, playerId, source, ct).ConfigureAwait(false);
        return row is null ? NotFound() : Ok(row);
    }

    [HttpGet("confrontations/{playerId:guid}/vs-bowlers")]
    public Task<ActionResult<IReadOnlyList<ConfrontationDto>>> BattingVsBowlers(
        Guid playerId,
        [FromQuery] string? source,
        [FromQuery] HeadToHeadFilter filter,
        CancellationToken ct)
        => Run(() => StatsEndpoints.BattingVsBowlersAsync(_db, playerId, source, filter, ct));

    [HttpGet("confrontations/{playerId:guid}/vs-batters")]
    public Task<ActionResult<IReadOnlyList<ConfrontationDto>>> BowlingVsBatters(
        Guid playerId,
        [FromQuery] string? source,
        [FromQuery] HeadToHeadFilter filter,
        CancellationToken ct)
        => Run(() => StatsEndpoints.BowlingVsBattersAsync(_db, playerId, source, filter, ct));

    [HttpGet("confrontations/{playerId:guid}/vs-fielding")]
    public Task<ActionResult<IReadOnlyList<FieldingVsDto>>> FieldingVsBatters(
        Guid playerId,
        [FromQuery] string? source,
        [FromQuery] HeadToHeadFilter filter,
        CancellationToken ct)
        => Run(() => StatsEndpoints.FieldingVsAsync(_db, playerId, source, filter, ct));

    [HttpGet("confrontations/{playerId:guid}/vs-captains")]
    public Task<ActionResult<IReadOnlyList<CaptainVsDto>>> CaptainVsCaptains(
        Guid playerId,
        [FromQuery] HeadToHeadFilter filter,
        CancellationToken ct)
        => Run(() => StatsEndpoints.CaptainVsAsync(_db, playerId, filter, ct));

    [HttpGet("confrontations/{playerId:guid}/partnerships")]
    public Task<ActionResult<IReadOnlyList<PartnershipDto>>> Partnerships(
        Guid playerId,
        [FromQuery] HeadToHeadFilter filter,
        CancellationToken ct)
        => Run(() => StatsEndpoints.PartnershipsAsync(_db, playerId, filter, ct));

    [HttpGet("partnerships")]
    public Task<ActionResult<IReadOnlyList<PartnershipDto>>> AllPartnerships(
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toExclusiveUtc = null,
        [FromQuery] Guid? venueId = null,
        [FromQuery] Guid[]? formatIds = null,
        [FromQuery] Guid[]? tournamentIds = null,
        [FromQuery] Guid[]? seriesIds = null,
        [FromQuery] Guid[]? matchIds = null,
        [FromQuery] string? q = null,
        CancellationToken ct = default)
        => Run(() => StatsEndpoints.AllPartnershipsAsync(_db, fromUtc, toExclusiveUtc, venueId, formatIds,
            tournamentIds, seriesIds, matchIds, q, ct));

    [HttpGet("partnerships/page")]
    public Task<ActionResult<PagedResult<PartnershipDto>>> AllPartnershipsPage(
        int skip = 0,
        int take = Paging.DefaultTake,
        string? sort = null,
        bool ascending = false,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toExclusiveUtc = null,
        [FromQuery] Guid? venueId = null,
        [FromQuery] Guid[]? formatIds = null,
        [FromQuery] Guid[]? tournamentIds = null,
        [FromQuery] Guid[]? seriesIds = null,
        [FromQuery] Guid[]? matchIds = null,
        [FromQuery] string? q = null,
        CancellationToken ct = default)
        => Run(() => StatsEndpoints.AllPartnershipsPageAsync(_db, skip, take, sort, ascending, fromUtc,
            toExclusiveUtc, venueId, formatIds, tournamentIds, seriesIds, matchIds, q, ct));

    [HttpGet("partnerships/{playerId:guid}/{partnerId:guid}/matches")]
    public Task<ActionResult<IReadOnlyList<PartnershipMatchDto>>> PartnershipMatches(
        Guid playerId,
        Guid partnerId,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toExclusiveUtc = null,
        [FromQuery] Guid? venueId = null,
        [FromQuery] Guid[]? formatIds = null,
        [FromQuery] Guid[]? tournamentIds = null,
        [FromQuery] Guid[]? seriesIds = null,
        [FromQuery] Guid[]? matchIds = null,
        CancellationToken ct = default)
        => Run(() => StatsEndpoints.PartnershipMatchesAsync(_db, playerId, partnerId, fromUtc, toExclusiveUtc,
            venueId, formatIds, tournamentIds, seriesIds, matchIds, ct));
}
