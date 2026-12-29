using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
#if JPL_CLIENT
// Also compiled into the MAUI app, see StatsCalculator.cs.
using JPL.Domain;
using ApiDbContext = JPL.Data.JplDbContext;
#else
using JPL.Api.Data;
#endif
using JPL.Api.Models;

namespace JPL.Api.Services;

/// <summary>
/// Career best rank: the rankings are played back match by match with the same formulas as today's table,
/// and the best place every player and team ever held is kept.
/// </summary>
public static partial class StatsCalculator
{
    // Key = fingerprint of the completed matches, so a new or changed match is calculated again.
    private static readonly ConcurrentDictionary<string, (DateTime AtUtc, CareerBestRanksDto Value)> CareerBestCache = new();
    private static readonly TimeSpan CareerBestMaxAge = TimeSpan.FromHours(1);
    private const int CareerBestCapacity = 32;

    public static async Task<CareerBestRanksDto> BuildCareerBestRanksAsync(ApiDbContext db, CancellationToken ct = default)
    {
        var matches = (await db.Matches.AsNoTracking()
                .Where(m => m.Status == MatchStatus.Completed && !m.IsDeleted)
                .ToListAsync(ct).ConfigureAwait(false))
            .OrderBy(m => m.MatchDateUtc).ThenBy(m => m.CreatedAtUtc).ThenBy(m => m.Id)
            .ToList();
        if (matches.Count == 0)
            return new CareerBestRanksDto();

        var matchIds = matches.Select(m => m.Id).ToList();
        var deliveryCount = await db.Deliveries.AsNoTracking()
            .CountAsync(d => matchIds.Contains(d.MatchId), ct).ConfigureAwait(false);
        var players = await db.Players.AsNoTracking()
            .Where(p => !p.IsDeleted)
            .Select(p => new { p.Id, p.FullName })
            .ToListAsync(ct).ConfigureAwait(false);

        var text = new StringBuilder().Append(deliveryCount);
        foreach (var m in matches)
            text.Append('|').Append(m.Id).Append(m.Version).Append(m.MatchDateUtc.Ticks).Append(m.UpdatedAtUtc.Ticks);
        foreach (var p in players.OrderBy(p => p.Id))
            text.Append('|').Append(p.Id).Append(p.FullName);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        if (CareerBestCache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.AtUtc < CareerBestMaxAge)
            return hit.Value;

        var inningsByMatch = (await db.Innings.AsNoTracking()
                .Where(i => matchIds.Contains(i.MatchId))
                .Include(i => i.Deliveries)
                .ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(i => i.MatchId).ToDictionary(g => g.Key, g => g.ToList());
        var teams = await db.Teams.AsNoTracking()
            .Include(t => t.TeamPlayers)
            .ToDictionaryAsync(t => t.Id, t => t, ct).ConfigureAwait(false);

        var value = await Task.Run(() => PlayBack(
            matches, inningsByMatch, teams, players.ToDictionary(p => p.Id, p => p.FullName), ct), ct).ConfigureAwait(false);

        if (CareerBestCache.Count >= CareerBestCapacity)
            CareerBestCache.Clear();
        CareerBestCache[key] = (DateTime.UtcNow, value);
        return value;
    }

    /// <summary>Writes the career best places onto the rows of a ranking, filtered or not.</summary>
    public static void ApplyCareerBest(RankingsDto ranks, CareerBestRanksDto best)
    {
        static void Apply(IReadOnlyList<RankingRowDto> rows, IReadOnlyList<CareerBestRankDto> best)
        {
            var byId = best.ToDictionary(b => b.Id);
            foreach (var row in rows)
            {
                if (!byId.TryGetValue(row.PlayerId, out var b))
                    continue;
                row.CareerBestRank = b.Rank;
                row.CareerBestDateUtc = b.DateUtc;
            }
        }

        Apply(ranks.Batting, best.Batting);
        Apply(ranks.Bowling, best.Bowling);
        Apply(ranks.AllRounder, best.AllRounder);
        Apply(ranks.Fielder, best.Fielder);
        Apply(ranks.Captain, best.Captain);
        Apply(ranks.Team, best.Team);
    }

    private static CareerBestRanksDto PlayBack(
        List<Match> matches, Dictionary<Guid, List<Innings>> inningsByMatch,
        Dictionary<Guid, Team> teams, Dictionary<Guid, string> playerNames, CancellationToken ct)
    {
        var played = new List<Match>();
        var playedInnings = new Dictionary<Guid, List<Innings>>();
        var inningsById = new Dictionary<Guid, Innings>();
        var noDeliveries = new List<Delivery>();
        var batting = new Dictionary<Guid, List<Delivery>>();
        var bowling = new Dictionary<Guid, List<Delivery>>();
        var dismissals = new Dictionary<Guid, List<Delivery>>();
        var fielding = new Dictionary<Guid, List<Delivery>>();
        var captained = new Dictionary<Guid, List<Match>>();
        var board = new Dictionary<Guid, PlayerCareerDto>();
        var teamNames = teams.ToDictionary(t => t.Key, t => t.Value.Name);
        var noCaptains = new Dictionary<Guid, Guid?>();   // only used for the text of a row
        var noNames = new Dictionary<Guid, string>();
        var best = Enumerable.Range(0, 6).Select(_ => new Dictionary<Guid, CareerBestRankDto>()).ToArray();

        static List<Delivery> ListOf(Dictionary<Guid, List<Delivery>> map, Guid id)
        {
            if (!map.TryGetValue(id, out var list))
                map[id] = list = new List<Delivery>();
            return list;
        }

        foreach (var match in matches)
        {
            ct.ThrowIfCancellationRequested();
            var innings = inningsByMatch.GetValueOrDefault(match.Id) ?? new List<Innings>();
            played.Add(match);
            playedInnings[match.Id] = innings;

            // Only the numbers of people who took part in this match change.
            var changed = new HashSet<Guid>();
            void AddCaptain(Guid id, Match match)
            {
                changed.Add(id);
                if (!captained.TryGetValue(id, out var list))
                    captained[id] = list = new List<Match>();
                if (!list.Contains(match))
                    list.Add(match);
            }

            if ((match.TeamACaptainId ?? teams.GetValueOrDefault(match.TeamAId)?.CaptainPlayerId) is Guid captainA)
                AddCaptain(captainA, match);
            if ((match.TeamBCaptainId ?? teams.GetValueOrDefault(match.TeamBId)?.CaptainPlayerId) is Guid captainB)
                AddCaptain(captainB, match);
            foreach (var inning in innings)
            {
                inningsById[inning.Id] = inning;
                foreach (var d in inning.Deliveries)
                {
                    ListOf(batting, d.BatterId).Add(d);
                    ListOf(bowling, d.BowlerId).Add(d);
                    changed.Add(d.BatterId);
                    changed.Add(d.BowlerId);
                    if (d.DismissedPlayerId is Guid dismissed)
                    {
                        changed.Add(dismissed);
                        if (d.IsWicket)
                            ListOf(dismissals, dismissed).Add(d);
                    }
                    if (d.FielderId is Guid fielder)
                    {
                        changed.Add(fielder);
                        ListOf(fielding, fielder).Add(d);
                    }
                }
            }

            foreach (var playerId in changed)
            {
                if (!playerNames.TryGetValue(playerId, out var name))
                    continue;
                var asBatter = ListOf(batting, playerId);
                var asBowler = ListOf(bowling, playerId);
                var outs = ListOf(dismissals, playerId);
                var summary = new PlayerCareerDto { PlayerId = playerId, PlayerName = name };
                ApplyBatting(summary, asBatter);
                ApplyDismissals(summary, outs);
                ApplyBowling(summary, asBowler);
                ApplyBattingMilestones(summary, asBatter, outs);
                // Without the balls of the innings only the duck wickets stay empty; no ranking uses them.
                ApplyBowlingMilestones(summary, asBowler, noDeliveries, played, inningsById);
                ApplyFielding(summary, ListOf(fielding, playerId), playerId);
                // The rankings only need the results of the matches this player captained.
                if (captained.TryGetValue(playerId, out var led))
                    ApplyMatchResults(summary, playerId, led, playedInnings, inningsById, asBatter, asBowler, teams);
                board[playerId] = summary;
            }

            // Same order as the leaderboard, because it decides between equal rows.
            var ranks = BuildRankingsFromBoard(board.Values
                .OrderByDescending(x => x.Runs).ThenByDescending(x => x.Wickets).ThenBy(x => x.PlayerName).ToList());
            Keep(best[0], ranks.Batting, match);
            Keep(best[1], ranks.Bowling, match);
            Keep(best[2], ranks.AllRounder, match);
            Keep(best[3], ranks.Fielder, match);
            Keep(best[4], ranks.Captain, match);
            Keep(best[5], RankTeams(played, playedInnings, teamNames, noCaptains, noNames), match);
        }

        return new CareerBestRanksDto
        {
            Batting = best[0].Values.ToList(),
            Bowling = best[1].Values.ToList(),
            AllRounder = best[2].Values.ToList(),
            Fielder = best[3].Values.ToList(),
            Captain = best[4].Values.ToList(),
            Team = best[5].Values.ToList()
        };

        static void Keep(Dictionary<Guid, CareerBestRankDto> best, IReadOnlyList<RankingRowDto> rows, Match match)
        {
            foreach (var row in rows)
            {
                if (!best.TryGetValue(row.PlayerId, out var b) || row.Rank < b.Rank)
                    best[row.PlayerId] = new CareerBestRankDto { Id = row.PlayerId, Rank = row.Rank, DateUtc = match.MatchDateUtc };
            }
        }
    }
}
