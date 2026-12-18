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
[Route("api/tournaments")]
public sealed class TournamentsController : ControllerBase
{
    private readonly ApiDbContext _db;

    public TournamentsController(ApiDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TournamentListDto>>> List(CancellationToken ct)
    {
        var list = await _db.Tournaments.AsNoTracking()
            .Where(t => !t.IsDeleted)
            .Include(t => t.Teams)
            .Include(t => t.Fixtures)
            .OrderByDescending(t => t.UpdatedAtUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var winnerIds = list.Where(t => t.WinnerTeamId is Guid).Select(t => t.WinnerTeamId!.Value).Distinct().ToList();
        var names = winnerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Teams.AsNoTracking()
                .Where(t => winnerIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
                .ConfigureAwait(false);

        return Ok(list.Select(t => new TournamentListDto
        {
            Id = t.Id,
            Name = t.Name,
            GroupCount = t.GroupCount,
            QualifyPerGroup = t.QualifyPerGroup,
            Status = (byte)t.Status,
            StatusText = StatusText(t.Status),
            TeamCount = t.Teams.Count,
            FixtureCount = t.Fixtures.Count,
            WinnerTeamId = t.WinnerTeamId,
            WinnerTeamName = t.WinnerTeamId is Guid w ? names.GetValueOrDefault(w) : null,
            UpdatedAtUtc = t.UpdatedAtUtc
        }).ToList());
    }

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<TournamentListDto>>> GetPage(
        int skip = 0, int take = 15, string? q = null, CancellationToken ct = default)
    {
        (skip, take) = Paging.Clamp(skip, take);
        var query = _db.Tournaments.AsNoTracking().Where(t => !t.IsDeleted);
        var like = Paging.LikePattern(q);
        if (like is not null)
            query = query.Where(t => EF.Functions.Like(t.Name.ToLower(), like));

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var list = await query
            .OrderByDescending(t => t.UpdatedAtUtc)
            .Skip(skip)
            .Take(take)
            .Select(t => new
            {
                t.Id,
                t.Name,
                t.GroupCount,
                t.QualifyPerGroup,
                t.Status,
                TeamCount = t.Teams.Count,
                FixtureCount = t.Fixtures.Count,
                t.WinnerTeamId,
                t.UpdatedAtUtc
            })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var winnerIds = list.Where(t => t.WinnerTeamId is Guid).Select(t => t.WinnerTeamId!.Value).Distinct().ToList();
        var names = winnerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Teams.AsNoTracking()
                .Where(t => winnerIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
                .ConfigureAwait(false);

        var items = list.Select(t => new TournamentListDto
        {
            Id = t.Id,
            Name = t.Name,
            GroupCount = t.GroupCount,
            QualifyPerGroup = t.QualifyPerGroup,
            Status = (byte)t.Status,
            StatusText = StatusText(t.Status),
            TeamCount = t.TeamCount,
            FixtureCount = t.FixtureCount,
            WinnerTeamId = t.WinnerTeamId,
            WinnerTeamName = t.WinnerTeamId is Guid w ? names.GetValueOrDefault(w) : null,
            UpdatedAtUtc = t.UpdatedAtUtc
        }).ToList();
        return Ok(new PagedResult<TournamentListDto>(items, total, skip, take));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TournamentDetailDto>> Get(Guid id, CancellationToken ct)
    {
        var t = await LoadTrackedAsync(id, ct).ConfigureAwait(false);
        if (t is null) return NotFound();

        var (standings, changed) = await TournamentEngine.ResolveProgressAsync(_db, t, ct).ConfigureAwait(false);
        if (changed)
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        return Ok(await ToDetailAsync(t, standings, ct).ConfigureAwait(false));
    }

    [HttpPost]
    public async Task<ActionResult<TournamentDetailDto>> Create([FromBody] TournamentUpsertRequest body, CancellationToken ct)
    {
        var name = RequireName(body.Name);
        var teams = NormalizeTeams(body);
        ApplyRoundRobinDefaults(body, teams);
        TournamentEngine.ValidateSetup(body.GroupCount, body.QualifyPerGroup, teams, body.RoundRobinType, body.KnockoutFormat);
        await ValidateMatchDefaultsAsync(body, ct).ConfigureAwait(false);

        var entity = new Tournament
        {
            Id = Guid.NewGuid(),
            Name = name,
            GroupCount = body.GroupCount,
            QualifyPerGroup = body.QualifyPerGroup,
            KnockoutFormat = body.KnockoutFormat,
            RoundRobinType = body.RoundRobinType,
            MatchesPerTeam = body.MatchesPerTeam,
            CustomPairsJson = body.CustomPairsJson,
            VenueId = body.VenueId,
            FormatId = body.FormatId,
            Format = body.Format,
            OversLimit = OversRules.StoredOversLimit((OversMode)body.OversMode, body.OversLimit),
            OversMode = (OversMode)body.OversMode,
            LastBatsmanCanBatAsSingleWicket = body.LastBatsmanCanBatAsSingleWicket,
            BowlerMaxOvers = body.BowlerMaxOvers,
            Status = TournamentStatus.Draft,
            Teams = teams
        };
        _db.Tournaments.Add(entity);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(await ToDetailAsync(entity, new List<TournamentStandingRow>(), ct).ConfigureAwait(false));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<TournamentDetailDto>> Update(Guid id, [FromBody] TournamentUpsertRequest body, CancellationToken ct)
    {
        var t = await LoadTrackedAsync(id, ct).ConfigureAwait(false);
        if (t is null) return NotFound();
        if (t.Status != TournamentStatus.Draft)
            return BadRequest(new { message = "Only draft tournaments can be edited. Saved tournaments are locked." });

        var name = RequireName(body.Name);
        var teams = NormalizeTeams(body);
        ApplyRoundRobinDefaults(body, teams);
        TournamentEngine.ValidateSetup(body.GroupCount, body.QualifyPerGroup, teams, body.RoundRobinType, body.KnockoutFormat);
        await ValidateMatchDefaultsAsync(body, ct).ConfigureAwait(false);

        t.Name = name;
        t.GroupCount = body.GroupCount;
        t.QualifyPerGroup = body.QualifyPerGroup;
        t.KnockoutFormat = body.KnockoutFormat;
        t.RoundRobinType = body.RoundRobinType;
        t.MatchesPerTeam = body.MatchesPerTeam;
        t.CustomPairsJson = body.CustomPairsJson;
        t.VenueId = body.VenueId;
        t.FormatId = body.FormatId;
        t.Format = body.Format;
        t.OversLimit = OversRules.StoredOversLimit((OversMode)body.OversMode, body.OversLimit);
        t.OversMode = (OversMode)body.OversMode;
        t.LastBatsmanCanBatAsSingleWicket = body.LastBatsmanCanBatAsSingleWicket;
        t.BowlerMaxOvers = body.BowlerMaxOvers;
        t.UpdatedAtUtc = DateTime.Now;
        t.Version++;
        _db.TournamentTeams.RemoveRange(t.Teams);
        t.Teams = teams;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(await ToDetailAsync(t, new List<TournamentStandingRow>(), ct).ConfigureAwait(false));
    }

    [HttpPost("{id:guid}/generate")]
    public async Task<ActionResult<TournamentDetailDto>> Generate(Guid id, CancellationToken ct)
    {
        var t = await LoadTrackedAsync(id, ct).ConfigureAwait(false);
        if (t is null) return NotFound();
        if (t.Status != TournamentStatus.Draft)
            return BadRequest(new { message = "Tournament already saved. Edit / delete is only allowed while Draft." });

        TournamentEngine.ValidateSetup(t.GroupCount, t.QualifyPerGroup, t.Teams.ToList(), t.RoundRobinType, t.KnockoutFormat);
        if (t.RoundRobinType == TournamentEngine.RoundRobinCustom)
        {
            var customTeamIds = t.Teams.Select(x => x.TeamId).ToList();
            var pairs = TournamentEngine.ReadCustomPairs(t.CustomPairsJson);
            TournamentEngine.ValidateCustomPairings(customTeamIds, t.MatchesPerTeam, pairs);
        }

        if (t.Fixtures.Count > 0)
            _db.TournamentFixtures.RemoveRange(t.Fixtures);

        var teamIds = t.Teams.Select(x => x.TeamId).Distinct().ToList();
        var teamNames = teamIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Teams.AsNoTracking()
                .Where(x => teamIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Name, ct)
                .ConfigureAwait(false);

        var fixtures = TournamentEngine.BuildFixtures(t, teamNames);
        foreach (var f in fixtures)
            _db.TournamentFixtures.Add(f);

        t.Status = TournamentStatus.Scheduled;
        t.WinnerTeamId = null;
        t.PlayerOfTheTournamentPlayerId = null;
        t.BestBatsmanPlayerId = null;
        t.BestBowlerPlayerId = null;
        t.BestFielderPlayerId = null;
        t.UpdatedAtUtc = DateTime.Now;
        t.Version++;

        // Knockout=No with no fixtures → champion immediately when only one team in pool
        if (t.KnockoutFormat == TournamentEngine.KnockoutNone && fixtures.Count == 0)
        {
            var only = t.Teams.FirstOrDefault(x => x.GroupNumber == 1);
            if (only is not null)
            {
                t.WinnerTeamId = only.TeamId;
                t.Status = TournamentStatus.Completed;
            }
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        var (standings, _) = await TournamentEngine.ResolveProgressAsync(_db, t, ct).ConfigureAwait(false);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(await ToDetailAsync(t, standings, ct).ConfigureAwait(false));
    }

    [HttpPost("{id:guid}/fixtures/{fixtureId:guid}/link-match")]
    public async Task<ActionResult<TournamentDetailDto>> LinkMatch(
        Guid id, Guid fixtureId, [FromBody] TournamentLinkMatchRequest body, CancellationToken ct)
    {
        var t = await LoadTrackedAsync(id, ct).ConfigureAwait(false);
        if (t is null) return NotFound();
        if (t.Status == TournamentStatus.Draft)
            return BadRequest(new { message = "Save the tournament first before starting matches." });
        var fixture = t.Fixtures.FirstOrDefault(f => f.Id == fixtureId);
        if (fixture is null) return NotFound();
        if (fixture.TeamAId is null || fixture.TeamBId is null)
            return BadRequest(new { message = "Fixture teams are not decided yet." });

        fixture.MatchId = body.MatchId;
        if (t.Status == TournamentStatus.Scheduled)
            t.Status = TournamentStatus.InProgress;
        t.UpdatedAtUtc = DateTime.Now;
        t.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        var (standings, changed) = await TournamentEngine.ResolveProgressAsync(_db, t, ct).ConfigureAwait(false);
        if (changed) await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Ok(await ToDetailAsync(t, standings, ct).ConfigureAwait(false));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var t = await _db.Tournaments.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct).ConfigureAwait(false);
        if (t is null) return NotFound();
        if (t.Status != TournamentStatus.Draft)
            return BadRequest(new { message = "Only draft tournaments can be deleted. Saved tournaments are locked." });
        t.IsDeleted = true;
        t.UpdatedAtUtc = DateTime.Now;
        t.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    private async Task<Tournament?> LoadTrackedAsync(Guid id, CancellationToken ct)
        => await _db.Tournaments
            .Include(t => t.Teams)
            .Include(t => t.Fixtures)
            .FirstOrDefaultAsync(t => t.Id == id && !t.IsDeleted, ct)
            .ConfigureAwait(false);

    private async Task ValidateMatchDefaultsAsync(TournamentUpsertRequest body, CancellationToken ct)
    {
        if (body.VenueId == Guid.Empty)
            throw new InvalidOperationException("Venue is required.");
        var venueOk = await _db.Venues.AsNoTracking()
            .AnyAsync(v => v.Id == body.VenueId && !v.IsDeleted, ct)
            .ConfigureAwait(false);
        if (!venueOk)
            throw new InvalidOperationException("Selected venue was not found.");
        var resolved = await FormatCatalog.ResolveAsync(
                _db,
                body.FormatId ?? Guid.Empty,
                (MatchFormat)body.Format,
                (OversMode)body.OversMode,
                body.OversLimit,
                ct)
            .ConfigureAwait(false);
        body.FormatId = resolved.Id;
        body.Format = (byte)resolved.Format;
        body.OversMode = (byte)resolved.Mode;
        body.OversLimit = resolved.OversLimit;
        OversRules.Validate(resolved.Mode, resolved.OversLimit, body.BowlerMaxOvers);
    }

    private static string RequireName(string? name)
    {
        var n = (name ?? string.Empty).Trim();
        if (n.Length == 0) throw new InvalidOperationException("Tournament name is required.");
        if (n.Length > 160) throw new InvalidOperationException("Tournament name is too long.");
        return n;
    }

    private static List<TournamentTeam> NormalizeTeams(TournamentUpsertRequest body)
        => body.Teams
            .GroupBy(t => t.TeamId)
            .Select(g => g.First())
            .Select(t => new TournamentTeam
            {
                TeamId = t.TeamId,
                GroupNumber = t.GroupNumber
            })
            .ToList();

    private static void ApplyRoundRobinDefaults(TournamentUpsertRequest body, List<TournamentTeam> teams)
    {
        if (body.RoundRobinType is not (
            TournamentEngine.RoundRobinSingle
            or TournamentEngine.RoundRobinDouble
            or TournamentEngine.RoundRobinCustom))
            body.RoundRobinType = TournamentEngine.RoundRobinSingle;

        if (body.KnockoutFormat is > TournamentEngine.KnockoutNone)
            body.KnockoutFormat = TournamentEngine.KnockoutSemiFinals;

        if (body.RoundRobinType == TournamentEngine.RoundRobinCustom)
        {
            body.GroupCount = 1;
            foreach (var team in teams)
                team.GroupNumber = 1;

            var pairs = TournamentEngine.ReadCustomPairs(body.CustomPairsJson);
            // Drop pairs that reference unselected teams; keep draft-friendly incomplete graphs.
            var ids = teams.Select(t => t.TeamId).ToHashSet();
            pairs = pairs.Where(p => ids.Contains(p.A) && ids.Contains(p.B) && p.A != p.B).ToList();
            body.CustomPairsJson = pairs.Count == 0 ? null : TournamentEngine.WriteCustomPairs(pairs);
            if (body.MatchesPerTeam < 0)
                body.MatchesPerTeam = 0;
        }
        else
        {
            body.MatchesPerTeam = 0;
            body.CustomPairsJson = null;
        }

        var qualifyOpts = TournamentEngine.QualifyOptions(body.GroupCount, body.KnockoutFormat);
        if (qualifyOpts.Count > 0 && !qualifyOpts.Contains(body.QualifyPerGroup))
            body.QualifyPerGroup = qualifyOpts[0];
    }

    private static string StatusText(TournamentStatus s) => s switch
    {
        TournamentStatus.Draft => "Draft",
        TournamentStatus.Scheduled => "Saved",
        TournamentStatus.InProgress => "In progress",
        TournamentStatus.Completed => "Completed",
        _ => s.ToString()
    };

    private static string StageText(TournamentFixtureStage s) => s switch
    {
        TournamentFixtureStage.Group => "Group",
        TournamentFixtureStage.QuarterFinal => "Quarter-final",
        TournamentFixtureStage.Playoff => "Playoff",
        TournamentFixtureStage.SemiFinal => "Semi-final",
        TournamentFixtureStage.Final => "Final",
        _ => s.ToString()
    };

    private async Task<TournamentDetailDto> ToDetailAsync(
        Tournament t, List<TournamentStandingRow> standings, CancellationToken ct)
    {
        var teamIds = t.Teams.Select(x => x.TeamId)
            .Concat(t.Fixtures.Where(f => f.TeamAId is Guid).Select(f => f.TeamAId!.Value))
            .Concat(t.Fixtures.Where(f => f.TeamBId is Guid).Select(f => f.TeamBId!.Value))
            .Concat(t.WinnerTeamId is Guid w ? new[] { w } : Array.Empty<Guid>())
            .Distinct()
            .ToList();
        var names = teamIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Teams.AsNoTracking()
                .Where(x => teamIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Name, ct)
                .ConfigureAwait(false);

        var awardPlayerIds = new[]
            {
                t.PlayerOfTheTournamentPlayerId,
                t.BestBatsmanPlayerId,
                t.BestBowlerPlayerId,
                t.BestFielderPlayerId
            }
            .Where(id => id is Guid)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        var playerNames = awardPlayerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Players.AsNoTracking()
                .Where(p => awardPlayerIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
                .ConfigureAwait(false);

        var venueName = await _db.Venues.AsNoTracking()
            .Where(v => v.Id == t.VenueId)
            .Select(v => v.Name)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false) ?? "?";

        string? formatName = null;
        if (t.FormatId is Guid formatId)
        {
            formatName = await _db.Formats.AsNoTracking()
                .Where(f => f.Id == formatId)
                .Select(f => f.Name)
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false);
        }

        var matchIds = t.Fixtures.Where(f => f.MatchId is Guid).Select(f => f.MatchId!.Value).ToList();
        var matches = matchIds.Count == 0
            ? new List<Match>()
            : await _db.Matches.AsNoTracking()
                .Where(m => matchIds.Contains(m.Id) && !m.IsDeleted)
                .ToListAsync(ct)
                .ConfigureAwait(false);
        var matchById = matches.ToDictionary(m => m.Id);

        var scoredIds = matches
            .Where(m => m.Status is MatchStatus.Completed or MatchStatus.InProgress)
            .Select(m => m.Id)
            .ToList();
        var innsByMatch = scoredIds.Count == 0
            ? new Dictionary<Guid, List<Innings>>()
            : (await _db.Innings.AsNoTracking()
                    .Where(i => scoredIds.Contains(i.MatchId))
                    .Include(i => i.Deliveries)
                    .ToListAsync(ct)
                    .ConfigureAwait(false))
                .GroupBy(i => i.MatchId)
                .ToDictionary(g => g.Key, g => g.ToList());

        var squadCounts = teamIds.Count == 0
            ? new Dictionary<Guid, int>()
            : await _db.TeamPlayers.AsNoTracking()
                .Where(tp => teamIds.Contains(tp.TeamId))
                .GroupBy(tp => tp.TeamId)
                .ToDictionaryAsync(g => g.Key, g => g.Count(), ct)
                .ConfigureAwait(false);

        foreach (var s in standings)
            s.TeamName = names.GetValueOrDefault(s.TeamId, "?");

        var standingDtos = new List<TournamentStandingDto>();
        foreach (var group in standings.GroupBy(s => s.GroupNumber).OrderBy(g => g.Key))
        {
            var rank = 1;
            foreach (var s in group)
            {
                standingDtos.Add(new TournamentStandingDto
                {
                    GroupNumber = s.GroupNumber,
                    TeamId = s.TeamId,
                    TeamName = s.TeamName,
                    Played = s.Played,
                    Won = s.Won,
                    Lost = s.Lost,
                    Tied = s.Tied,
                    Points = s.Points,
                    NetRunRate = s.NetRunRate,
                    Rank = rank++
                });
            }
        }

        var customPairs = TournamentEngine.ReadCustomPairs(t.CustomPairsJson);
        var customTeamIds = t.Teams.Select(x => x.TeamId).ToList();
        var customReady = t.RoundRobinType != TournamentEngine.RoundRobinCustom
            || TournamentEngine.IsCustomPairingComplete(customTeamIds, t.MatchesPerTeam, customPairs);

        return new TournamentDetailDto
        {
            Id = t.Id,
            Name = t.Name,
            GroupCount = t.GroupCount,
            QualifyPerGroup = t.QualifyPerGroup,
            KnockoutFormat = t.KnockoutFormat,
            RoundRobinType = t.RoundRobinType,
            MatchesPerTeam = t.MatchesPerTeam,
            CustomPairsJson = t.CustomPairsJson,
            CustomFixturesReady = customReady,
            VenueId = t.VenueId,
            VenueName = venueName,
            FormatId = t.FormatId,
            Format = t.Format,
            FormatText = formatName ?? (t.Format == (byte)MatchFormat.DoubleInnings ? "Double innings" : "Single inning"),
            OversLimit = t.OversLimit,
            OversMode = (byte)t.OversMode,
            LastBatsmanCanBatAsSingleWicket = t.LastBatsmanCanBatAsSingleWicket,
            BowlerMaxOvers = t.BowlerMaxOvers,
            Status = (byte)t.Status,
            StatusText = StatusText(t.Status),
            WinnerTeamId = t.WinnerTeamId,
            WinnerTeamName = t.WinnerTeamId is Guid w2 ? names.GetValueOrDefault(w2) : null,
            PlayerOfTheTournamentPlayerId = t.PlayerOfTheTournamentPlayerId,
            PlayerOfTheTournamentName = t.PlayerOfTheTournamentPlayerId is Guid pot
                ? playerNames.GetValueOrDefault(pot)
                : null,
            BestBatsmanPlayerId = t.BestBatsmanPlayerId,
            BestBatsmanName = t.BestBatsmanPlayerId is Guid bat
                ? playerNames.GetValueOrDefault(bat)
                : null,
            BestBowlerPlayerId = t.BestBowlerPlayerId,
            BestBowlerName = t.BestBowlerPlayerId is Guid bowl
                ? playerNames.GetValueOrDefault(bowl)
                : null,
            BestFielderPlayerId = t.BestFielderPlayerId,
            BestFielderName = t.BestFielderPlayerId is Guid field
                ? playerNames.GetValueOrDefault(field)
                : null,
            Version = t.Version,
            CreatedAtUtc = t.CreatedAtUtc,
            UpdatedAtUtc = t.UpdatedAtUtc,
            Teams = t.Teams.OrderBy(x => x.GroupNumber).ThenBy(x => names.GetValueOrDefault(x.TeamId, ""))
                .Select(x => new TournamentTeamDto
                {
                    TeamId = x.TeamId,
                    TeamName = names.GetValueOrDefault(x.TeamId, "?"),
                    GroupNumber = x.GroupNumber
                }).ToList(),
            Fixtures = t.Fixtures.OrderBy(f => f.Sequence).Select(f =>
            {
                Match? match = f.MatchId is Guid mid && matchById.TryGetValue(mid, out var m) ? m : null;
                MatchStatus? ms = match?.Status;
                var teamAName = f.TeamAId is Guid a ? names.GetValueOrDefault(a, f.TeamASlot ?? "TBD") : (f.TeamASlot ?? "TBD");
                var teamBName = f.TeamBId is Guid b ? names.GetValueOrDefault(b, f.TeamBSlot ?? "TBD") : (f.TeamBSlot ?? "TBD");
                var resultText = string.Empty;
                if (match is { Status: MatchStatus.Completed }
                    && innsByMatch.TryGetValue(match.Id, out var matchInns))
                {
                    var (aRuns, aWkts) = FixtureTeamTotals(matchInns, match.TeamAId);
                    var (bRuns, bWkts) = FixtureTeamTotals(matchInns, match.TeamBId);
                    var firstBat = matchInns.OrderBy(i => i.InningsNumber).FirstOrDefault()?.BattingTeamId;
                    var aName = names.GetValueOrDefault(match.TeamAId, teamAName);
                    var bName = names.GetValueOrDefault(match.TeamBId, teamBName);
                    (resultText, _) = FixtureBuildResult(
                        match, aName, bName, aRuns, aWkts, bRuns, bWkts, firstBat,
                        MatchSquadSnapshot.SizeFor(match.SquadRosterJson, match.TeamAId, true, squadCounts.GetValueOrDefault(match.TeamAId)),
                        MatchSquadSnapshot.SizeFor(match.SquadRosterJson, match.TeamBId, false, squadCounts.GetValueOrDefault(match.TeamBId)));
                    if (string.Equals(resultText, "Match tied — both teams level", StringComparison.Ordinal)
                        && f.Stage != TournamentFixtureStage.Group)
                    {
                        var advancer = TournamentEngine.BetterOnGroupTable(
                            match.TeamAId, match.TeamBId, standings);
                        if (advancer is Guid aid)
                        {
                            var advName = names.GetValueOrDefault(aid, "?");
                            resultText = $"Match tied — {advName} advances (group Pts/NRR)";
                        }
                    }
                }
                else if (match is { Status: MatchStatus.InProgress }
                         && innsByMatch.TryGetValue(match.Id, out var liveInns))
                {
                    var (aRuns, aWkts) = FixtureTeamTotals(liveInns, match.TeamAId);
                    var (bRuns, bWkts) = FixtureTeamTotals(liveInns, match.TeamBId);
                    resultText = $"LIVE · {aRuns}/{aWkts} vs {bRuns}/{bWkts}";
                }

                var teamsReady = f.TeamAId is Guid && f.TeamBId is Guid;
                return new TournamentFixtureDto
                {
                    Id = f.Id,
                    Stage = (byte)f.Stage,
                    StageText = StageText(f.Stage),
                    GroupNumber = f.GroupNumber,
                    Sequence = f.Sequence,
                    Label = f.Label,
                    TeamAId = f.TeamAId,
                    TeamBId = f.TeamBId,
                    TeamAName = teamAName,
                    TeamBName = teamBName,
                    TeamASlot = f.TeamASlot,
                    TeamBSlot = f.TeamBSlot,
                    MatchId = f.MatchId,
                    MatchStatus = ms is null ? null : (byte)ms.Value,
                    MatchStatusText = ms switch
                    {
                        MatchStatus.Setup => "Setup",
                        MatchStatus.InProgress => "Live",
                        MatchStatus.Completed => "Completed",
                        MatchStatus.Abandoned => "Abandoned",
                        _ => ""
                    },
                    ResultText = resultText,
                    CanStart = teamsReady
                               && f.MatchId is null
                               && (t.Status is TournamentStatus.Scheduled or TournamentStatus.InProgress),
                    CanResume = false,
                    CanOpenScorecard = ms is MatchStatus.Completed or MatchStatus.InProgress or MatchStatus.Setup
                };
            }).ToList(),
            Standings = standingDtos
        };
    }

    private static (int Runs, int Wickets) FixtureTeamTotals(IReadOnlyList<Innings> inns, Guid teamId)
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

    private static (string Text, Guid? WinnerId) FixtureBuildResult(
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
