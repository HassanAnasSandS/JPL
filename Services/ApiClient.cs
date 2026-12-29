using System.Net.Http.Json;
using System.Text.Json;

namespace JPL.Services;

public sealed record ApiLoginResult(
    Guid UserId,
    string Username,
    string Role,
    string Token,
    Guid? LeagueId = null,
    bool NeedsLeaguePicker = false,
    string? WhatsAppNumber = null,
    string? LeagueName = null,
    ApiSubscriptionStatus? Subscription = null);

/// <summary>League subscription state from the API (see LeagueSubscriptionState for the rules).</summary>
public sealed record ApiSubscriptionStatus(
    string Phase,
    DateOnly TrialEndsOn,
    DateOnly? PaidThrough,
    DateOnly ExpiresOn,
    DateOnly GraceEndsOn,
    int DaysLeft,
    bool IsReadOnly,
    bool ShowWarning,
    string Message);

public sealed record ApiSubscriptionPayment(
    Guid Id,
    decimal Amount,
    string Currency,
    DateOnly PaidOn,
    string Method,
    string? Reference,
    string? Notes,
    int Years,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    DateTime RecordedAt,
    bool IsVoided,
    string? VoidReason);

public sealed record ApiLeagueSubscriptionDetail(
    Guid LeagueId,
    string LeagueName,
    ApiSubscriptionStatus Status,
    IReadOnlyList<ApiSubscriptionPayment> Payments);

public sealed record ApiLeagueDto(
    Guid Id,
    string Name,
    string? ImageBase64,
    bool IsActive,
    DateTime CreatedAtUtc,
    int LiveMatchCount = 0,
    int LiveNetsCount = 0);

/// <summary>SuperAdmin League management row (GET api/leagues/manage/...).</summary>
public sealed record ApiLeagueAdminDto(
    Guid Id,
    string Name,
    string? ImageBase64,
    bool IsActive,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc = null,
    int AdminCount = 0,
    int UserCount = 0,
    int LiveMatchCount = 0,
    int LiveNetsCount = 0,
    ApiSubscriptionStatus? Subscription = null);

public sealed record ApiUserDto(
    Guid Id,
    string Username,
    string Role,
    bool IsActive,
    DateTime CreatedAtUtc,
    Guid? LeagueId = null,
    string? LeagueName = null,
    string? WhatsAppNumber = null);

public sealed record ApiPlayerDto(
    Guid Id,
    string FullName,
    long Version,
    DateTime UpdatedAtUtc,
    bool IsDeleted,
    bool IsActive = true,
    string? NickName = null,
    string? PlayingRole = null,
    string? BattingStyle = null,
    string? BowlingStyle = null,
    string? Bio = null);

public sealed record ApiTeamDto(
    Guid Id,
    string Name,
    Guid? CaptainPlayerId,
    IReadOnlyList<Guid> PlayerIds,
    long Version,
    DateTime UpdatedAtUtc,
    bool IsDeleted,
    bool IsActive,
    IReadOnlyList<Guid>? PlayingPlayerIds = null);

public sealed record ApiTeamListDto(
    Guid Id,
    string Name,
    Guid? CaptainPlayerId,
    string? CaptainName,
    int PlayerCount,
    int PlayingCount,
    bool IsActive);

public sealed record ApiMatchSummaryDto(
    Guid Id,
    string Title,
    Guid TeamAId,
    Guid TeamBId,
    string TeamAName,
    string TeamBName,
    byte Status,
    byte Format,
    DateTime MatchDateUtc,
    int OversLimit,
    string? Venue,
    int TeamARuns,
    int TeamAWickets,
    int TeamBRuns,
    int TeamBWickets,
    string ResultText,
    Guid? WinnerTeamId,
    Guid? PlayerOfTheMatchPlayerId = null,
    string? PlayerOfTheMatchName = null,
    byte OversMode = 0,
    Guid? TournamentId = null,
    Guid? SeriesId = null,
    string? LiveStreamUrl = null,
    Guid? PlayerTeamId = null)
{
    public string TeamALabel => PlayerTeamId == TeamAId ? $"{TeamAName} (You)" : TeamAName;
    public string TeamBLabel => PlayerTeamId == TeamBId ? $"{TeamBName} (You)" : TeamBName;
    public string PlayerOutcomeText => PlayerTeamId is not Guid teamId
        ? "PLAYED"
        : WinnerTeamId is not Guid winnerId
            ? "TIED"
            : winnerId == teamId ? "WON" : "LOST";
}

/// <summary>Raw Match + Innings + Delivery rows used to rebuild scoring after a reinstall.</summary>
public sealed record ApiMatchExportDto(
    ApiMatchRowDto Match,
    IReadOnlyList<ApiInningsRowDto> Innings,
    IReadOnlyList<ApiDeliveryRowDto> Deliveries);

public sealed record ApiMatchRowDto(
    Guid Id,
    string Title,
    Guid TeamAId,
    Guid TeamBId,
    Guid? TeamACaptainId,
    Guid? TeamBCaptainId,
    int OversLimit,
    byte OversMode,
    byte Format,
    Guid? FormatId,
    DateTime MatchDateUtc,
    string? Venue,
    byte Status,
    Guid? TossWinnerTeamId,
    bool TossWinnerBatsFirst,
    bool LastBatsmanCanBatAsSingleWicket,
    int BowlerMaxOvers,
    Guid? PlayerOfTheMatchPlayerId,
    Guid? TournamentId,
    Guid? TournamentFixtureId,
    Guid? SeriesId,
    Guid? SeriesFixtureId,
    long Version,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    bool IsDeleted,
    string? SquadRosterJson,
    bool IsLiveTelecast,
    string? LiveStreamUrl,
    Guid? StartedByUserId,
    Guid? StartedOnDeviceId);

public sealed record ApiInningsRowDto(
    Guid Id,
    Guid MatchId,
    int InningsNumber,
    Guid BattingTeamId,
    Guid BowlingTeamId,
    bool IsCompleted,
    bool IsFollowOn,
    DateTime StartedAtUtc);

public sealed record ApiDeliveryRowDto(
    Guid Id,
    Guid MatchId,
    Guid InningsId,
    int Sequence,
    int OverNumber,
    int BallInOver,
    Guid BatterId,
    Guid NonStrikerId,
    Guid BowlerId,
    int RunsOffBat,
    int ExtraRuns,
    byte ExtraType,
    bool IsWicket,
    byte WicketType,
    Guid? DismissedPlayerId,
    Guid? FielderId,
    bool IsDroppedCatch,
    bool IsLegalDelivery,
    DateTime CreatedAtUtc,
    long Version);

public sealed record ApiNetSessionSummaryDto(
    Guid Id,
    string Name,
    DateTime SessionDateUtc,
    byte Status,
    int PlayerCount,
    int Runs,
    int Wickets,
    int Overs,
    int BallsInOver);

public sealed class HallOfFameBundle
{
    public List<TrophyRow> PlayerOfTheMatch { get; set; } = new();
    public List<TrophyRow> CaptainTrophies { get; set; } = new();
    public List<TrophyRow> TournamentChampionTrophies { get; set; } = new();
    public List<TrophyRow> SeriesChampionTrophies { get; set; } = new();
    public List<TrophyRow> PlayerOfTheTournament { get; set; } = new();
    public List<TrophyRow> PlayerOfTheSeries { get; set; } = new();
    public List<TrophyRow> BestBatsman { get; set; } = new();
    public List<TrophyRow> BestBowler { get; set; } = new();
    public List<TrophyRow> BestFielder { get; set; } = new();
}

public sealed class StatsFilterOptionDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class StatsFilterOptionsDto
{
    public List<StatsFilterOptionDto> Tournaments { get; set; } = new();
    public List<StatsFilterOptionDto> Series { get; set; } = new();
    public List<StatsFilterOptionDto> Matches { get; set; } = new();
    public List<StatsFilterOptionDto> Captains { get; set; } = new();
}

public sealed class TrophyRow
{
    public int Rank { get; set; }
    public Guid PlayerId { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    public int Trophies { get; set; }
    public string Detail { get; set; } = string.Empty;
    public string RankText => $"#{Rank}";
    public string TrophyText => Trophies == 1 ? "1 trophy" : $"{Trophies} trophies";
}

public sealed class ApiAuctionDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime AuctionDateUtc { get; set; }
    public string? Notes { get; set; }
    public long Version { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
    public List<ApiAuctionCaptainDto> Captains { get; set; } = new();
    public List<ApiAuctionLotDto> Lots { get; set; } = new();
}

public sealed class ApiAuctionCaptainDto
{
    public Guid PlayerId { get; set; }
    public int WalletAmount { get; set; }
}

public sealed class ApiAuctionLotDto
{
    public Guid Id { get; set; }
    public Guid PlayerId { get; set; }
    public int BasePrice { get; set; }
    public bool IsSold { get; set; }
    public int? SoldPrice { get; set; }
    public Guid? SoldToCaptainPlayerId { get; set; }
}

public sealed class ApiFormatDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public byte Format { get; set; }
    public int OversLimit { get; set; }
    public byte OversMode { get; set; }
    public string DetailsLine { get; set; } = string.Empty;
    public string Hint { get; set; } = string.Empty;
    public long Version { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
}

public sealed class ApiVenueDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public long Version { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
}

public sealed class ApiVenueBookingDto
{
    public Guid Id { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string CreatedByUsername { get; set; } = string.Empty;
    public Guid VenueId { get; set; }
    public string VenueName { get; set; } = string.Empty;
    public DateTime BookingDateUtc { get; set; }
    public Guid BookedByPlayerId { get; set; }
    public string BookedByPlayerName { get; set; } = string.Empty;
    public decimal BookingCost { get; set; }
    public long Version { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
    public List<ApiVenueBookingParticipantDto> Participants { get; set; } = new();
}

public sealed class ApiVenueBookingParticipantDto
{
    public Guid PlayerId { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    public string Status { get; set; } = "Pending";
    public decimal Amount { get; set; }
}

public sealed class ApiExpenseDto
{
    public Guid Id { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string CreatedByUsername { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid PurchasedByPlayerId { get; set; }
    public string PurchasedByPlayerName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public decimal ContributedAmount { get; set; }
    public decimal OutstandingAmount { get; set; }
    public long Version { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
    public bool CanEdit { get; set; }
    public List<ApiExpenseContributionDto> Contributions { get; set; } = new();
}

public sealed class ApiExpenseContributionDto
{
    public Guid PlayerId { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Status { get; set; } = "Pending";
}

public sealed class ApiTournamentListDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int GroupCount { get; set; }
    public int QualifyPerGroup { get; set; }
    public byte Status { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public int TeamCount { get; set; }
    public int FixtureCount { get; set; }
    public Guid? WinnerTeamId { get; set; }
    public string? WinnerTeamName { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class ApiTournamentDetailDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int GroupCount { get; set; }
    public int QualifyPerGroup { get; set; }
    public byte KnockoutFormat { get; set; }
    public byte RoundRobinType { get; set; }
    public int MatchesPerTeam { get; set; }
    public string? CustomPairsJson { get; set; }
    public bool CustomFixturesReady { get; set; }
    public Guid VenueId { get; set; }
    public string VenueName { get; set; } = string.Empty;
    public Guid? FormatId { get; set; }
    public byte Format { get; set; }
    public string FormatText { get; set; } = string.Empty;
    public int OversLimit { get; set; }
    public byte OversMode { get; set; }
    public bool LastBatsmanCanBatAsSingleWicket { get; set; }
    public int BowlerMaxOvers { get; set; }
    public byte Status { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public Guid? WinnerTeamId { get; set; }
    public string? WinnerTeamName { get; set; }
    public Guid? PlayerOfTheTournamentPlayerId { get; set; }
    public string? PlayerOfTheTournamentName { get; set; }
    public Guid? BestBatsmanPlayerId { get; set; }
    public string? BestBatsmanName { get; set; }
    public Guid? BestBowlerPlayerId { get; set; }
    public string? BestBowlerName { get; set; }
    public Guid? BestFielderPlayerId { get; set; }
    public string? BestFielderName { get; set; }
    public long Version { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public List<ApiTournamentTeamDto> Teams { get; set; } = new();
    public List<ApiTournamentFixtureDto> Fixtures { get; set; } = new();
    public List<ApiTournamentStandingDto> Standings { get; set; } = new();
}

public sealed class ApiTournamentTeamDto
{
    public Guid TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public int GroupNumber { get; set; }
}

public sealed class ApiTournamentFixtureDto
{
    public Guid Id { get; set; }
    public byte Stage { get; set; }
    public string StageText { get; set; } = string.Empty;
    public int? GroupNumber { get; set; }
    public int Sequence { get; set; }
    public string Label { get; set; } = string.Empty;
    public Guid? TeamAId { get; set; }
    public Guid? TeamBId { get; set; }
    public string TeamAName { get; set; } = string.Empty;
    public string TeamBName { get; set; } = string.Empty;
    public string? TeamASlot { get; set; }
    public string? TeamBSlot { get; set; }
    public Guid? MatchId { get; set; }
    public byte? MatchStatus { get; set; }
    public string MatchStatusText { get; set; } = string.Empty;
    public string ResultText { get; set; } = string.Empty;
    public bool CanStart { get; set; }
    public bool CanResume { get; set; }
    public bool CanOpenScorecard { get; set; }
}

public sealed class ApiTournamentStandingDto
{
    public int GroupNumber { get; set; }
    public Guid TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public int Played { get; set; }
    public int Won { get; set; }
    public int Lost { get; set; }
    public int Tied { get; set; }
    public int Points { get; set; }
    public double NetRunRate { get; set; }
    public int Rank { get; set; }
}

public sealed class ApiSeriesListDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid TeamAId { get; set; }
    public Guid TeamBId { get; set; }
    public string TeamAName { get; set; } = string.Empty;
    public string TeamBName { get; set; } = string.Empty;
    public int MatchCount { get; set; }
    public byte Status { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public int FixtureCount { get; set; }
    public int TeamAWins { get; set; }
    public int TeamBWins { get; set; }
    public Guid? WinnerTeamId { get; set; }
    public string? WinnerTeamName { get; set; }
    public bool IsTied { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class ApiSeriesDetailDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid TeamAId { get; set; }
    public Guid TeamBId { get; set; }
    public string TeamAName { get; set; } = string.Empty;
    public string TeamBName { get; set; } = string.Empty;
    public int MatchCount { get; set; }
    public Guid VenueId { get; set; }
    public string VenueName { get; set; } = string.Empty;
    public Guid? FormatId { get; set; }
    public byte Format { get; set; }
    public string FormatText { get; set; } = string.Empty;
    public int OversLimit { get; set; }
    public byte OversMode { get; set; }
    public bool LastBatsmanCanBatAsSingleWicket { get; set; }
    public int BowlerMaxOvers { get; set; }
    public byte Status { get; set; }
    public string StatusText { get; set; } = string.Empty;
    public Guid? WinnerTeamId { get; set; }
    public string? WinnerTeamName { get; set; }
    public Guid? PlayerOfTheSeriesPlayerId { get; set; }
    public string? PlayerOfTheSeriesName { get; set; }
    public Guid? BestBatsmanPlayerId { get; set; }
    public string? BestBatsmanName { get; set; }
    public Guid? BestBowlerPlayerId { get; set; }
    public string? BestBowlerName { get; set; }
    public Guid? BestFielderPlayerId { get; set; }
    public string? BestFielderName { get; set; }
    public bool IsTied { get; set; }
    public long Version { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public List<ApiSeriesFixtureDto> Fixtures { get; set; } = new();
    public List<ApiSeriesStandingDto> Standings { get; set; } = new();
}

public sealed class ApiSeriesFixtureDto
{
    public Guid Id { get; set; }
    public int Sequence { get; set; }
    public string Label { get; set; } = string.Empty;
    public Guid TeamAId { get; set; }
    public Guid TeamBId { get; set; }
    public string TeamAName { get; set; } = string.Empty;
    public string TeamBName { get; set; } = string.Empty;
    public Guid? MatchId { get; set; }
    public byte? MatchStatus { get; set; }
    public string MatchStatusText { get; set; } = string.Empty;
    public string ResultText { get; set; } = string.Empty;
    public bool CanStart { get; set; }
    public bool CanResume { get; set; }
    public bool CanOpenScorecard { get; set; }
}

public sealed class ApiSeriesStandingDto
{
    public Guid TeamId { get; set; }
    public string TeamName { get; set; } = string.Empty;
    public int Played { get; set; }
    public int Won { get; set; }
    public int Lost { get; set; }
    public int Tied { get; set; }
    public int Points { get; set; }
    public double NetRunRate { get; set; }
    public int Rank { get; set; }
}

/// <summary>
/// JPL.Api only (cric360.shoptick.shop → :5025).
/// Login, league users, leagues, matches, venues, live hub.
/// Never send grounds catalog or ground-booking traffic here.
/// Live scoring (matches + nets) uses local SQLite + outbox sync on complete — never POST create.
/// </summary>
public sealed record ApiLeagueRegistered(Guid LeagueId, string LeagueName, string Username);

public interface IApiClient
{
    Task<bool> PingAsync(CancellationToken ct = default);
    Task<ApiLoginResult?> LoginAsync(string username, string password, CancellationToken ct = default);
    /// <summary>Public sign-up: creates a league and its League Admin.</summary>
    Task<ApiLeagueRegistered> RegisterLeagueAsync(object body, CancellationToken ct = default);
    /// <summary>Validates current Bearer session; inactive/deleted account → SessionExpiredException.</summary>
    Task<ApiLoginResult?> GetMeAsync(CancellationToken ct = default);
    /// <summary>Ends the given session on the server (best effort).</summary>
    Task LogoutAsync(string token, CancellationToken ct = default);

    Task<IReadOnlyList<ApiUserDto>> GetUsersAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiUserDto>> GetUsersPageAsync(
        int skip, string? q = null, string? status = null, Guid? leagueId = null, string? role = null,
        CancellationToken ct = default);
    Task<ApiUserDto?> GetUserAsync(Guid id, CancellationToken ct = default);
    Task<ApiUserDto> CreateUserAsync(object body, CancellationToken ct = default);
    Task<ApiUserDto> UpdateUserAsync(Guid id, object body, CancellationToken ct = default);
    Task DeleteUserAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ApiPlayerDto>> GetPlayersAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiPlayerDto>> GetPlayersPageAsync(
        int skip, string? q = null, string? status = null, string? role = null, string? hand = null,
        CancellationToken ct = default);
    Task<ApiPlayerDto?> GetPlayerAsync(Guid id, CancellationToken ct = default);
    Task<ApiPlayerDto> CreatePlayerAsync(object body, CancellationToken ct = default);
    Task<ApiPlayerDto> UpdatePlayerAsync(Guid id, object body, CancellationToken ct = default);
    Task DeletePlayerAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> GetPlayerPhotoIdsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ApiPhotoVersion>> GetPlayerPhotoVersionsAsync(CancellationToken ct = default);
    Task<byte[]?> GetPlayerImageAsync(Guid id, CancellationToken ct = default);
    Task UploadPlayerImageAsync(Guid id, byte[] bytes, string fileName, CancellationToken ct = default);
    Task DeletePlayerImageAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ApiTeamDto>> GetTeamsAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiTeamListDto>> GetTeamsPageAsync(
        int skip, string? q = null, string? captain = null, string? status = null, CancellationToken ct = default);
    Task<ApiTeamDto?> GetTeamAsync(Guid id, CancellationToken ct = default);
    Task<ApiTeamDto> CreateTeamAsync(object body, CancellationToken ct = default);
    Task<ApiTeamDto> UpdateTeamAsync(Guid id, object body, CancellationToken ct = default);
    Task DeleteTeamAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> GetTeamPhotoIdsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ApiPhotoVersion>> GetTeamPhotoVersionsAsync(CancellationToken ct = default);
    Task<byte[]?> GetTeamImageAsync(Guid id, CancellationToken ct = default);
    Task UploadTeamImageAsync(Guid id, byte[] bytes, string fileName, CancellationToken ct = default);
    Task DeleteTeamImageAsync(Guid id, CancellationToken ct = default);

    /// <summary>Completed matches from server (ongoing stays local).</summary>
    Task<IReadOnlyList<ApiMatchSummaryDto>> GetCompletedMatchesAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiMatchSummaryDto>> GetCompletedMatchesPageAsync(
        int skip, string? q = null, string? captain = null, string? date = null, CancellationToken ct = default);
    Task<IReadOnlyList<ApiMatchSummaryDto>> GetLiveMatchesAsync(CancellationToken ct = default);
    Task<MatchFullScorecard?> GetMatchScorecardAsync(Guid matchId, CancellationToken ct = default);
    /// <summary>Raw scoring rows so a device without the local match can rebuild and resume it.</summary>
    Task<ApiMatchExportDto?> GetMatchExportAsync(Guid matchId, CancellationToken ct = default);
    Task<PlayerMatchReport?> GetPlayerMatchReportAsync(Guid matchId, Guid playerId, CancellationToken ct = default);
    Task<MatchAnalyticsReport?> GetMatchAnalyticsAsync(Guid matchId, CancellationToken ct = default);

    /// <summary>Completed nets sessions from server (live scoring stays local until complete + outbox sync).</summary>
    Task<IReadOnlyList<ApiNetSessionSummaryDto>> GetCompletedNetSessionsAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiNetSessionSummaryDto>> GetCompletedNetSessionsPageAsync(
        int skip, string? q = null, string? date = null, CancellationToken ct = default);
    Task<IReadOnlyList<ApiNetSessionSummaryDto>> GetLiveNetSessionsAsync(CancellationToken ct = default);
    Task<NetSessionScorecard?> GetNetSessionScorecardAsync(Guid sessionId, CancellationToken ct = default);
    Task<ApiPagedResult<NetSessionAwardsRow>> GetNetSessionAwardsPageAsync(
        int skip, string? q = null, CancellationToken ct = default);

    Task<StatsFilterOptionsDto> GetStatsFilterOptionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PlayerCareerSummary>> GetStatsLeaderboardAsync(
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        string source = "matches",
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        bool attendanceFromDebut = false,
        bool asCaptain = false,
        Guid? captainPlayerId = null,
        bool captainOpponentSide = false,
        bool asPlayer = false,
        CancellationToken ct = default);
    Task<ApiPagedResult<PlayerCareerSummary>> GetStatsLeaderboardPageAsync(
        int skip,
        string? q = null,
        string? sort = null,
        bool ascending = false,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        string source = "matches",
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        bool attendanceFromDebut = false,
        bool asCaptain = false,
        Guid? captainPlayerId = null,
        bool captainOpponentSide = false,
        bool asPlayer = false,
        CancellationToken ct = default);
    Task<PlayerCareerSummary?> GetPlayerCareerAsync(Guid playerId, string source = "matches", CancellationToken ct = default);
    Task<IReadOnlyList<ApiMatchSummaryDto>> GetPlayerMatchesAsync(Guid playerId, CancellationToken ct = default);
    Task<IReadOnlyList<ConfrontationStat>> GetBattingVsBowlersAsync(Guid playerId, string source = "matches", HeadToHeadFilter? filter = null, CancellationToken ct = default);
    Task<IReadOnlyList<ConfrontationStat>> GetBowlingVsBattersAsync(Guid playerId, string source = "matches", HeadToHeadFilter? filter = null, CancellationToken ct = default);
    Task<IReadOnlyList<FieldingVsStat>> GetFieldingVsAsync(Guid playerId, string source = "matches", HeadToHeadFilter? filter = null, CancellationToken ct = default);
    Task<IReadOnlyList<CaptainVsStat>> GetCaptainVsAsync(Guid playerId, HeadToHeadFilter? filter = null, CancellationToken ct = default);
    Task<IReadOnlyList<PartnershipStat>> GetPartnershipsAsync(Guid playerId, HeadToHeadFilter? filter = null, CancellationToken ct = default);
    /// <summary>One player's batting record per batting position, under the leaderboard's filters.</summary>
    Task<IReadOnlyList<BattingPositionStat>> GetBattingPositionsAsync(
        Guid playerId, HeadToHeadFilter filter, bool asCaptain = false, Guid? captainPlayerId = null,
        bool captainOpponentSide = false, bool asPlayer = false, CancellationToken ct = default);
    Task<IReadOnlyList<PartnershipMatchStat>> GetPartnershipMatchesAsync(
        Guid playerId,
        Guid partnerId,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<PartnershipStat>> GetPartnershipLeaderboardAsync(
        string? query = null,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<ApiPagedResult<PartnershipStat>> GetPartnershipLeaderboardPageAsync(
        int skip,
        string? query = null,
        string? sort = null,
        bool ascending = false,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<RankingsBundle> GetRankingsAsync(CancellationToken ct = default);
    Task<CareerBestRanks> GetCareerBestRanksAsync(CancellationToken ct = default);
    Task<ApiPagedResult<RankingRow>> GetRankingsPageAsync(
        int skip,
        string category,
        string? q = null,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<RankingRow>> GetTeamRankingsAsync(
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<TeamCareerSummary>> GetTeamLeaderboardAsync(
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<ApiPagedResult<TeamCareerSummary>> GetTeamLeaderboardPageAsync(
        int skip,
        string? q = null,
        string? sort = null,
        bool ascending = false,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<IReadOnlyList<TeamVsStat>> GetTeamVsAsync(
        Guid teamId,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<HallOfFameBundle> GetHallOfFameAsync(
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);
    Task<ApiPagedResult<TrophyRow>> GetHallOfFamePageAsync(
        int skip,
        string category,
        string? q = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<ApiFormatDto>> GetFormatsAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiFormatDto>> GetFormatsPageAsync(int skip, string? q = null, CancellationToken ct = default);
    Task<ApiFormatDto?> GetFormatAsync(Guid id, CancellationToken ct = default);
    Task<ApiFormatDto> CreateFormatAsync(object body, CancellationToken ct = default);
    Task<ApiFormatDto> UpdateFormatAsync(Guid id, object body, CancellationToken ct = default);
    Task DeleteFormatAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ApiAuctionDto>> GetAuctionsAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiAuctionDto>> GetAuctionsPageAsync(int skip, string? q = null, CancellationToken ct = default);
    Task<ApiAuctionDto?> GetAuctionAsync(Guid id, CancellationToken ct = default);
    Task<ApiAuctionDto> CreateAuctionAsync(object body, CancellationToken ct = default);
    Task<ApiAuctionDto> UpdateAuctionAsync(Guid id, object body, CancellationToken ct = default);
    Task DeleteAuctionAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<AuctionReportRow>> GetAuctionReportAsync(CancellationToken ct = default);

    Task<IReadOnlyList<ApiVenueDto>> GetVenuesAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiVenueDto>> GetVenuesPageAsync(int skip, string? q = null, CancellationToken ct = default);
    Task<ApiVenueDto?> GetVenueAsync(Guid id, CancellationToken ct = default);
    Task<ApiVenueDto> CreateVenueAsync(object body, CancellationToken ct = default);
    Task<ApiVenueDto> UpdateVenueAsync(Guid id, object body, CancellationToken ct = default);
    Task DeleteVenueAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ApiVenueBookingDto>> GetVenueBookingsAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiVenueBookingDto>> GetVenueBookingsPageAsync(int skip, string? q = null, CancellationToken ct = default);
    Task<ApiVenueBookingDto?> GetVenueBookingAsync(Guid id, CancellationToken ct = default);
    Task<ApiVenueBookingDto> CreateVenueBookingAsync(object body, CancellationToken ct = default);
    Task<ApiVenueBookingDto> UpdateVenueBookingAsync(Guid id, object body, CancellationToken ct = default);
    Task DeleteVenueBookingAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ApiExpenseDto>> GetExpensesAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiExpenseDto>> GetExpensesPageAsync(int skip, string? q = null, CancellationToken ct = default);
    Task<ApiExpenseDto?> GetExpenseAsync(Guid id, CancellationToken ct = default);
    Task<ApiExpenseDto> CreateExpenseAsync(object body, CancellationToken ct = default);
    Task<ApiExpenseDto> UpdateExpenseAsync(Guid id, object body, CancellationToken ct = default);
    Task DeleteExpenseAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ApiTournamentListDto>> GetTournamentsAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiTournamentListDto>> GetTournamentsPageAsync(int skip, string? q = null, CancellationToken ct = default);
    Task<ApiTournamentDetailDto?> GetTournamentAsync(Guid id, CancellationToken ct = default);
    Task<ApiTournamentDetailDto> CreateTournamentAsync(object body, CancellationToken ct = default);
    Task<ApiTournamentDetailDto> UpdateTournamentAsync(Guid id, object body, CancellationToken ct = default);
    Task<ApiTournamentDetailDto> GenerateTournamentAsync(Guid id, CancellationToken ct = default);
    Task<ApiTournamentDetailDto> LinkTournamentMatchAsync(Guid id, Guid fixtureId, Guid matchId, CancellationToken ct = default);
    Task DeleteTournamentAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ApiSeriesListDto>> GetSeriesListAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiSeriesListDto>> GetSeriesPageAsync(int skip, string? q = null, CancellationToken ct = default);
    Task<ApiSeriesDetailDto?> GetSeriesAsync(Guid id, CancellationToken ct = default);
    Task<ApiSeriesDetailDto> CreateSeriesAsync(object body, CancellationToken ct = default);
    Task<ApiSeriesDetailDto> UpdateSeriesAsync(Guid id, object body, CancellationToken ct = default);
    Task<ApiSeriesDetailDto> GenerateSeriesAsync(Guid id, CancellationToken ct = default);
    Task<ApiSeriesDetailDto> LinkSeriesMatchAsync(Guid id, Guid fixtureId, Guid matchId, CancellationToken ct = default);
    Task DeleteSeriesAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<ApiLeagueDto>> GetLeaguesAsync(CancellationToken ct = default);
    Task<ApiPagedResult<ApiLeagueDto>> GetLeaguesPageAsync(int skip, string? q = null, CancellationToken ct = default);
    Task<ApiLeagueDto?> GetLeagueAsync(Guid id, CancellationToken ct = default);
    Task<ApiLeagueDto> CreateLeagueAsync(object body, CancellationToken ct = default);
    Task<ApiLeagueDto> UpdateLeagueAsync(Guid id, object body, CancellationToken ct = default);
    Task DeleteLeagueAsync(Guid id, CancellationToken ct = default);
    /// <summary>SuperAdmin: all non-deleted leagues incl. inactive. status = active | inactive | null.</summary>
    Task<ApiPagedResult<ApiLeagueAdminDto>> GetManagedLeaguesPageAsync(int skip, string? q = null, string? status = null, CancellationToken ct = default);
    Task<ApiLeagueAdminDto?> GetManagedLeagueAsync(Guid id, CancellationToken ct = default);
    Task<ApiLeagueAdminDto> CreateManagedLeagueAsync(object body, CancellationToken ct = default);
    Task<ApiLeagueAdminDto> UpdateManagedLeagueAsync(Guid id, object body, CancellationToken ct = default);
    Task<ApiLeagueAdminDto> SetLeagueActiveAsync(Guid id, bool isActive, CancellationToken ct = default);
    Task<ApiLeagueSubscriptionDetail> GetLeagueSubscriptionAsync(Guid leagueId, CancellationToken ct = default);
    Task<ApiLeagueSubscriptionDetail> AddLeagueSubscriptionPaymentAsync(Guid leagueId, object body, CancellationToken ct = default);
    Task<ApiLeagueSubscriptionDetail> VoidLeagueSubscriptionPaymentAsync(Guid leagueId, Guid paymentId, string reason, CancellationToken ct = default);
    Task<ApiLeagueSubscriptionDetail> SetLeagueTrialEndAsync(Guid leagueId, DateOnly trialEndsOn, CancellationToken ct = default);
}

public sealed class ApiClient : IApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IHttpClientFactory _httpClientFactory;

    public ApiClient(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    private Task<ApiPagedResult<T>> GetPagedAsync<T>(string url, CancellationToken ct)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiPagedResult<T>>(JsonOptions, ct)
                .ConfigureAwait(false)
                ?? new ApiPagedResult<T>([], 0);
        }, ct);

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            var http = _httpClientFactory.CreateClient(ApiOptions.HttpClientName);
            using var response = await http.GetAsync("api/health", ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public Task<ApiLoginResult?> LoginAsync(string username, string password, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.PostAsJsonAsync(
                    "api/auth/login",
                    new { username, password },
                    JsonOptions,
                    ct)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<ApiLoginResult>(JsonOptions, ct)
                    .ConfigureAwait(false);
            }

            if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized
                or System.Net.HttpStatusCode.TooManyRequests)
            {
                // 429 = too many wrong attempts; show the server's "try again in N minutes".
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (AuthMessages.TryFromApiBody(body, out var authError))
                    throw authError;
                return null;
            }

            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return null;
        }, ct);

    public Task<ApiLeagueRegistered> RegisterLeagueAsync(object body, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.PostAsJsonAsync("api/public/leagues/register", body, JsonOptions, ct)
                .ConfigureAwait(false);
            if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.MethodNotAllowed)
                throw new InvalidOperationException("League registration is not available on the server yet.");
            if (!response.IsSuccessStatusCode && (int)response.StatusCode is not (502 or 503 or 504))
            {
                // The server's own sentence ("Username is already taken"), without the "API 409:" prefix.
                var text = (await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
                if (text.StartsWith('"'))
                    text = System.Text.Json.JsonSerializer.Deserialize<string>(text) ?? string.Empty;
                throw new InvalidOperationException(
                    text.Length is 0 or > 300 || text[0] is '{' or '<'
                        ? "Your league could not be registered. Please try again."
                        : text);
            }
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiLeagueRegistered>(JsonOptions, ct).ConfigureAwait(false)
                   ?? throw new InvalidDataException("The server did not confirm the registration.");
        }, ct);

    public async Task LogoutAsync(string token, CancellationToken ct = default)
    {
        try
        {
            var http = _httpClientFactory.CreateClient(ApiOptions.HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/logout");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        }
        catch
        {
            /* offline / old server — the session simply expires on its own */
        }
    }

    public Task<ApiLoginResult?> GetMeAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/auth/me", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (AuthMessages.IsAccountGone(body))
                    throw new SessionExpiredException(
                        string.IsNullOrWhiteSpace(body)
                            ? "Your account is no longer active. Please sign in again."
                            : body);
                return null;
            }
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiLoginResult>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiUserDto>> GetUsersAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/users", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiUserDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiUserDto>)(list ?? new List<ApiUserDto>());
        }, ct);

    public Task<ApiPagedResult<ApiUserDto>> GetUsersPageAsync(
        int skip, string? q = null, string? status = null, Guid? leagueId = null, string? role = null,
        CancellationToken ct = default)
        => GetPagedAsync<ApiUserDto>(
            "api/users/page" + ListPaging.Query(skip,
                ("q", q),
                ("status", status),
                ("leagueId", leagueId is Guid id && id != Guid.Empty ? id.ToString("D") : null),
                ("role", role)),
            ct);

    public Task<ApiUserDto?> GetUserAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/users/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiUserDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<ApiUserDto> CreateUserAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiUserDto>(HttpMethod.Post, "api/users", body, ct);

    public Task<ApiUserDto> UpdateUserAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiUserDto>(HttpMethod.Put, $"api/users/{id:D}", body, ct);

    public Task DeleteUserAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/users/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiPlayerDto>> GetPlayersAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/players", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiPlayerDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiPlayerDto>)(list ?? new List<ApiPlayerDto>());
        }, ct);

    public Task<ApiPagedResult<ApiPlayerDto>> GetPlayersPageAsync(
        int skip, string? q = null, string? status = null, string? role = null, string? hand = null,
        CancellationToken ct = default)
        => GetPagedAsync<ApiPlayerDto>(
            "api/players/page" + ListPaging.Query(skip, ("q", q), ("status", status), ("role", role), ("hand", hand)), ct);

    public Task<ApiPlayerDto?> GetPlayerAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/players/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiPlayerDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<ApiPlayerDto> CreatePlayerAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiPlayerDto>(HttpMethod.Post, "api/players", body, ct);

    public Task<ApiPlayerDto> UpdatePlayerAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiPlayerDto>(HttpMethod.Put, $"api/players/{id:D}", body, ct);

    public Task DeletePlayerAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/players/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    private Task<IReadOnlyList<ApiPhotoVersion>> GetPhotoVersionsAsync(string url, CancellationToken ct)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiPhotoVersion>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiPhotoVersion>)(list ?? new List<ApiPhotoVersion>());
        }, ct);

    public Task<IReadOnlyList<Guid>> GetPlayerPhotoIdsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/players/photos", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<Guid>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<Guid>)(list ?? new List<Guid>());
        }, ct);

    public Task<IReadOnlyList<ApiPhotoVersion>> GetPlayerPhotoVersionsAsync(CancellationToken ct = default)
        => GetPhotoVersionsAsync("api/players/photos/versions", ct);

    public Task<byte[]?> GetPlayerImageAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/players/{id:D}/image", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        }, ct);

    public Task UploadPlayerImageAsync(Guid id, byte[] bytes, string fileName, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var content = new MultipartFormDataContent();
            var part = new ByteArrayContent(bytes);
            part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            content.Add(part, "file", string.IsNullOrWhiteSpace(fileName) ? "photo.jpg" : fileName);
            using var response = await http.PostAsync($"api/players/{id:D}/image", content, ct)
                .ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new InvalidOperationException(
                    "Photo upload is not on the server yet. Publish the latest API, then try again.");
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task DeletePlayerImageAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/players/{id:D}/image", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiTeamDto>> GetTeamsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/teams", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiTeamDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiTeamDto>)(list ?? new List<ApiTeamDto>());
        }, ct);

    public Task<ApiPagedResult<ApiTeamListDto>> GetTeamsPageAsync(
        int skip, string? q = null, string? captain = null, string? status = null, CancellationToken ct = default)
        => GetPagedAsync<ApiTeamListDto>(
            "api/teams/page" + ListPaging.Query(skip, ("q", q), ("captain", captain), ("status", status)), ct);

    public Task<ApiTeamDto?> GetTeamAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/teams/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiTeamDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<ApiTeamDto> CreateTeamAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiTeamDto>(HttpMethod.Post, "api/teams", body, ct);

    public Task<ApiTeamDto> UpdateTeamAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiTeamDto>(HttpMethod.Put, $"api/teams/{id:D}", body, ct);

    public Task DeleteTeamAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/teams/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<Guid>> GetTeamPhotoIdsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/teams/photos", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<Guid>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<Guid>)(list ?? new List<Guid>());
        }, ct);

    public Task<IReadOnlyList<ApiPhotoVersion>> GetTeamPhotoVersionsAsync(CancellationToken ct = default)
        => GetPhotoVersionsAsync("api/teams/photos/versions", ct);

    public Task<byte[]?> GetTeamImageAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/teams/{id:D}/image", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        }, ct);

    public Task UploadTeamImageAsync(Guid id, byte[] bytes, string fileName, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var content = new MultipartFormDataContent();
            var part = new ByteArrayContent(bytes);
            part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            content.Add(part, "file", string.IsNullOrWhiteSpace(fileName) ? "logo.jpg" : fileName);
            using var response = await http.PostAsync($"api/teams/{id:D}/image", content, ct)
                .ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new InvalidOperationException(
                    "Logo upload is not on the server yet. Publish the latest API, then try again.");
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task DeleteTeamImageAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/teams/{id:D}/image", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiMatchSummaryDto>> GetCompletedMatchesAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/matches", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiMatchSummaryDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiMatchSummaryDto>)(list ?? new List<ApiMatchSummaryDto>());
        }, ct);

    public Task<ApiPagedResult<ApiMatchSummaryDto>> GetCompletedMatchesPageAsync(
        int skip, string? q = null, string? captain = null, string? date = null, CancellationToken ct = default)
        => GetPagedAsync<ApiMatchSummaryDto>(
            "api/matches/page" + ListPaging.Query(skip, ("q", q), ("captain", captain), ("date", date)), ct);

    public Task<IReadOnlyList<ApiMatchSummaryDto>> GetLiveMatchesAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/live/matches", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiMatchSummaryDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiMatchSummaryDto>)(list ?? new List<ApiMatchSummaryDto>());
        }, ct);

    public Task<MatchFullScorecard?> GetMatchScorecardAsync(Guid matchId, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/matches/{matchId:D}/scorecard", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<MatchFullScorecard>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<ApiMatchExportDto?> GetMatchExportAsync(Guid matchId, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/matches/{matchId:D}/export", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiMatchExportDto>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<PlayerMatchReport?> GetPlayerMatchReportAsync(Guid matchId, Guid playerId, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/matches/{matchId:D}/players/{playerId:D}/report", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<PlayerMatchReport>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<MatchAnalyticsReport?> GetMatchAnalyticsAsync(Guid matchId, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/matches/{matchId:D}/analytics", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<MatchAnalyticsReport>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiNetSessionSummaryDto>> GetCompletedNetSessionsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/netsessions", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiNetSessionSummaryDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiNetSessionSummaryDto>)(list ?? new List<ApiNetSessionSummaryDto>());
        }, ct);

    public Task<ApiPagedResult<ApiNetSessionSummaryDto>> GetCompletedNetSessionsPageAsync(
        int skip, string? q = null, string? date = null, CancellationToken ct = default)
        => GetPagedAsync<ApiNetSessionSummaryDto>(
            "api/netsessions/page" + ListPaging.Query(skip, ("q", q), ("date", date)), ct);

    public Task<IReadOnlyList<ApiNetSessionSummaryDto>> GetLiveNetSessionsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/live/nets", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiNetSessionSummaryDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiNetSessionSummaryDto>)(list ?? new List<ApiNetSessionSummaryDto>());
        }, ct);

    public Task<NetSessionScorecard?> GetNetSessionScorecardAsync(Guid sessionId, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/netsessions/{sessionId:D}/scorecard", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<NetSessionScorecard>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<ApiPagedResult<NetSessionAwardsRow>> GetNetSessionAwardsPageAsync(
        int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<NetSessionAwardsRow>(
            "api/stats/nets/awards/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<StatsFilterOptionsDto> GetStatsFilterOptionsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/stats/filter-options", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var dto = await response.Content.ReadFromJsonAsync<StatsFilterOptionsDto>(JsonOptions, ct)
                .ConfigureAwait(false);
            return dto ?? new StatsFilterOptionsDto();
        }, ct);

    public Task<IReadOnlyList<PlayerCareerSummary>> GetStatsLeaderboardAsync(
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        string source = "matches",
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        bool attendanceFromDebut = false,
        bool asCaptain = false,
        Guid? captainPlayerId = null,
        bool captainOpponentSide = false,
        bool asPlayer = false,
        CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var query = new List<string>();
            if (fromUtc is DateTime from)
                query.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
            if (toExclusiveUtc is DateTime to)
                query.Add($"toExclusiveUtc={Uri.EscapeDataString(to.ToString("O"))}");
            if (venueId is Guid vid && vid != Guid.Empty)
                query.Add($"venueId={vid:D}");
            if (!string.IsNullOrWhiteSpace(source)
                && !string.Equals(source, "matches", StringComparison.OrdinalIgnoreCase))
                query.Add($"source={Uri.EscapeDataString(source)}");
            if (attendanceFromDebut)
                query.Add("attendanceFromDebut=true");
            if (asCaptain)
                query.Add("asCaptain=true");
            if (asPlayer)
                query.Add("asPlayer=true");
            if (captainPlayerId is Guid captainId && captainId != Guid.Empty)
                query.Add($"captainPlayerId={captainId:D}");
            if (captainOpponentSide)
                query.Add("captainOpponentSide=true");
            AppendFormatIds(query, formatIds);
            AppendGuidIds(query, "tournamentIds", tournamentIds);
            AppendGuidIds(query, "seriesIds", seriesIds);
            AppendGuidIds(query, "matchIds", matchIds);
            var url = "api/stats/leaderboard" + (query.Count == 0 ? string.Empty : "?" + string.Join("&", query));
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<PlayerCareerSummary>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<PlayerCareerSummary>)(list ?? new List<PlayerCareerSummary>());
        }, ct);

    public Task<ApiPagedResult<PlayerCareerSummary>> GetStatsLeaderboardPageAsync(
        int skip,
        string? q = null,
        string? sort = null,
        bool ascending = false,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        string source = "matches",
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        bool attendanceFromDebut = false,
        bool asCaptain = false,
        Guid? captainPlayerId = null,
        bool captainOpponentSide = false,
        bool asPlayer = false,
        CancellationToken ct = default)
    {
        var query = StatsPageQuery(
                skip, q, sort, ascending, fromUtc, toExclusiveUtc, venueId, source, formatIds,
                tournamentIds: tournamentIds, seriesIds: seriesIds, matchIds: matchIds,
                attendanceFromDebut: attendanceFromDebut);
        if (asCaptain) query += "&asCaptain=true";
        if (asPlayer) query += "&asPlayer=true";
        if (captainPlayerId is Guid captainId && captainId != Guid.Empty)
            query += $"&captainPlayerId={captainId:D}";
        if (captainOpponentSide) query += "&captainOpponentSide=true";
        return GetPagedAsync<PlayerCareerSummary>("api/stats/leaderboard/page" + query, ct);
    }

    public Task<PlayerCareerSummary?> GetPlayerCareerAsync(Guid playerId, string source = "matches", CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var url = $"api/stats/players/{playerId:D}";
            if (!string.IsNullOrWhiteSpace(source)
                && !string.Equals(source, "matches", StringComparison.OrdinalIgnoreCase))
                url += $"?source={Uri.EscapeDataString(source)}";
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<PlayerCareerSummary>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ConfrontationStat>> GetBattingVsBowlersAsync(Guid playerId, string source = "matches", HeadToHeadFilter? filter = null, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var url = $"api/stats/confrontations/{playerId:D}/vs-bowlers" + HeadToHeadQuery(filter, source);
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ConfrontationStat>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ConfrontationStat>)(list ?? new List<ConfrontationStat>());
        }, ct);

    public Task<IReadOnlyList<ConfrontationStat>> GetBowlingVsBattersAsync(Guid playerId, string source = "matches", HeadToHeadFilter? filter = null, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var url = $"api/stats/confrontations/{playerId:D}/vs-batters" + HeadToHeadQuery(filter, source);
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ConfrontationStat>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ConfrontationStat>)(list ?? new List<ConfrontationStat>());
        }, ct);

    public Task<IReadOnlyList<FieldingVsStat>> GetFieldingVsAsync(Guid playerId, string source = "matches", HeadToHeadFilter? filter = null, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var url = $"api/stats/confrontations/{playerId:D}/vs-fielding" + HeadToHeadQuery(filter, source);
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (IReadOnlyList<FieldingVsStat>)Array.Empty<FieldingVsStat>();
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<FieldingVsStat>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<FieldingVsStat>)(list ?? new List<FieldingVsStat>());
        }, ct);

    public Task<IReadOnlyList<CaptainVsStat>> GetCaptainVsAsync(Guid playerId, HeadToHeadFilter? filter = null, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/stats/confrontations/{playerId:D}/vs-captains" + HeadToHeadQuery(filter), ct)
                .ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (IReadOnlyList<CaptainVsStat>)Array.Empty<CaptainVsStat>();
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<CaptainVsStat>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<CaptainVsStat>)(list ?? new List<CaptainVsStat>());
        }, ct);

    public Task<IReadOnlyList<PartnershipStat>> GetPartnershipsAsync(Guid playerId, HeadToHeadFilter? filter = null, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/stats/confrontations/{playerId:D}/partnerships" + HeadToHeadQuery(filter), ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<PartnershipStat>>(JsonOptions, ct).ConfigureAwait(false);
            return (IReadOnlyList<PartnershipStat>)(list ?? new List<PartnershipStat>());
        }, ct);

    public Task<IReadOnlyList<PartnershipMatchStat>> GetPartnershipMatchesAsync(
        Guid playerId,
        Guid partnerId,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var queryParams = new List<string>();
            if (fromUtc is DateTime from)
                queryParams.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
            if (toExclusiveUtc is DateTime to)
                queryParams.Add($"toExclusiveUtc={Uri.EscapeDataString(to.ToString("O"))}");
            if (venueId is Guid vid && vid != Guid.Empty)
                queryParams.Add($"venueId={vid:D}");
            AppendFormatIds(queryParams, formatIds);
            AppendGuidIds(queryParams, "tournamentIds", tournamentIds);
            AppendGuidIds(queryParams, "seriesIds", seriesIds);
            AppendGuidIds(queryParams, "matchIds", matchIds);
            var url = $"api/stats/partnerships/{playerId:D}/{partnerId:D}/matches"
                + (queryParams.Count == 0 ? string.Empty : "?" + string.Join("&", queryParams));
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<PartnershipMatchStat>>(JsonOptions, ct).ConfigureAwait(false);
            return (IReadOnlyList<PartnershipMatchStat>)(list ?? new List<PartnershipMatchStat>());
        }, ct);

    public Task<IReadOnlyList<PartnershipStat>> GetPartnershipLeaderboardAsync(
        string? query = null,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var queryParams = new List<string>();
            if (!string.IsNullOrWhiteSpace(query))
                queryParams.Add($"q={Uri.EscapeDataString(query.Trim())}");
            if (fromUtc is DateTime from)
                queryParams.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
            if (toExclusiveUtc is DateTime to)
                queryParams.Add($"toExclusiveUtc={Uri.EscapeDataString(to.ToString("O"))}");
            if (venueId is Guid vid && vid != Guid.Empty)
                queryParams.Add($"venueId={vid:D}");
            AppendFormatIds(queryParams, formatIds);
            AppendGuidIds(queryParams, "tournamentIds", tournamentIds);
            AppendGuidIds(queryParams, "seriesIds", seriesIds);
            AppendGuidIds(queryParams, "matchIds", matchIds);
            var url = "api/stats/partnerships" + (queryParams.Count == 0 ? string.Empty : "?" + string.Join("&", queryParams));
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<PartnershipStat>>(JsonOptions, ct).ConfigureAwait(false);
            return (IReadOnlyList<PartnershipStat>)(list ?? new List<PartnershipStat>());
        }, ct);

    public Task<ApiPagedResult<PartnershipStat>> GetPartnershipLeaderboardPageAsync(
        int skip,
        string? query = null,
        string? sort = null,
        bool ascending = false,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
    {
        var queryParams = new List<string>
        {
            $"skip={Math.Max(0, skip)}",
            $"take={ListPaging.PageSize}",
            $"sort={Uri.EscapeDataString(string.IsNullOrWhiteSpace(sort) ? "PartnershipRuns" : sort)}",
            $"ascending={(ascending ? "true" : "false")}"
        };
        if (!string.IsNullOrWhiteSpace(query))
            queryParams.Add($"q={Uri.EscapeDataString(query.Trim())}");
        if (fromUtc is DateTime from)
            queryParams.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
        if (toExclusiveUtc is DateTime to)
            queryParams.Add($"toExclusiveUtc={Uri.EscapeDataString(to.ToString("O"))}");
        if (venueId is Guid vid && vid != Guid.Empty)
            queryParams.Add($"venueId={vid:D}");
        AppendFormatIds(queryParams, formatIds);
        AppendGuidIds(queryParams, "tournamentIds", tournamentIds);
        AppendGuidIds(queryParams, "seriesIds", seriesIds);
        AppendGuidIds(queryParams, "matchIds", matchIds);
        return GetPagedAsync<PartnershipStat>("api/stats/partnerships/page?" + string.Join("&", queryParams), ct);
    }

    public Task<IReadOnlyList<ApiMatchSummaryDto>> GetPlayerMatchesAsync(Guid playerId, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/stats/players/{playerId:D}/matches", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return (IReadOnlyList<ApiMatchSummaryDto>)(await response.Content
                .ReadFromJsonAsync<List<ApiMatchSummaryDto>>(JsonOptions, ct).ConfigureAwait(false)
                ?? new List<ApiMatchSummaryDto>());
        }, ct);

    public Task<RankingsBundle> GetRankingsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/stats/rankings", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                var board = await GetStatsLeaderboardAsync(ct: ct).ConfigureAwait(false);
                return RankingsBuilder.FromLeaderboard(board);
            }

            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var dto = await response.Content.ReadFromJsonAsync<RankingsBundle>(JsonOptions, ct).ConfigureAwait(false);
            return dto ?? new RankingsBundle();
        }, ct);

    public Task<CareerBestRanks> GetCareerBestRanksAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/stats/rankings/career-best", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<CareerBestRanks>(JsonOptions, ct).ConfigureAwait(false)
                ?? new CareerBestRanks();
        }, ct);

    public Task<ApiPagedResult<RankingRow>> GetRankingsPageAsync(
        int skip,
        string category,
        string? q = null,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => GetPagedAsync<RankingRow>(
            "api/stats/rankings/page" + StatsPageQuery(
                skip, q, sort: null, ascending: false, fromUtc, toExclusiveUtc, venueId: null, source: null, formatIds, category,
                tournamentIds, seriesIds, matchIds),
            ct);

    public Task<IReadOnlyList<RankingRow>> GetTeamRankingsAsync(
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var query = new List<string>();
            if (fromUtc is DateTime from)
                query.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
            if (toExclusiveUtc is DateTime to)
                query.Add($"toExclusiveUtc={Uri.EscapeDataString(to.ToString("O"))}");
            AppendFormatIds(query, formatIds);
            AppendGuidIds(query, "tournamentIds", tournamentIds);
            AppendGuidIds(query, "seriesIds", seriesIds);
            AppendGuidIds(query, "matchIds", matchIds);
            var url = "api/stats/team-rankings" + (query.Count == 0 ? string.Empty : "?" + string.Join("&", query));
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (IReadOnlyList<RankingRow>)Array.Empty<RankingRow>();
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<RankingRow>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<RankingRow>)(list ?? new List<RankingRow>());
        }, ct);

    public Task<IReadOnlyList<TeamCareerSummary>> GetTeamLeaderboardAsync(
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var query = new List<string>();
            if (fromUtc is DateTime from)
                query.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
            if (toExclusiveUtc is DateTime to)
                query.Add($"toExclusiveUtc={Uri.EscapeDataString(to.ToString("O"))}");
            if (venueId is Guid vid && vid != Guid.Empty)
                query.Add($"venueId={vid:D}");
            AppendFormatIds(query, formatIds);
            AppendGuidIds(query, "tournamentIds", tournamentIds);
            AppendGuidIds(query, "seriesIds", seriesIds);
            AppendGuidIds(query, "matchIds", matchIds);
            var url = "api/stats/teams" + (query.Count == 0 ? string.Empty : "?" + string.Join("&", query));
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (IReadOnlyList<TeamCareerSummary>)Array.Empty<TeamCareerSummary>();
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<TeamCareerSummary>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<TeamCareerSummary>)(list ?? new List<TeamCareerSummary>());
        }, ct);

    public Task<ApiPagedResult<TeamCareerSummary>> GetTeamLeaderboardPageAsync(
        int skip,
        string? q = null,
        string? sort = null,
        bool ascending = false,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => GetPagedAsync<TeamCareerSummary>(
            "api/stats/teams/page" + StatsPageQuery(
                skip, q, sort, ascending, fromUtc, toExclusiveUtc, venueId, source: null, formatIds,
                tournamentIds: tournamentIds, seriesIds: seriesIds, matchIds: matchIds),
            ct);

    public Task<IReadOnlyList<TeamVsStat>> GetTeamVsAsync(
        Guid teamId,
        DateTime? fromUtc = null,
        DateTime? toExclusiveUtc = null,
        Guid? venueId = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var query = new List<string>();
            if (fromUtc is DateTime from)
                query.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
            if (toExclusiveUtc is DateTime to)
                query.Add($"toExclusiveUtc={Uri.EscapeDataString(to.ToString("O"))}");
            if (venueId is Guid vid && vid != Guid.Empty)
                query.Add($"venueId={vid:D}");
            AppendFormatIds(query, formatIds);
            AppendGuidIds(query, "tournamentIds", tournamentIds);
            AppendGuidIds(query, "seriesIds", seriesIds);
            AppendGuidIds(query, "matchIds", matchIds);
            var url = $"api/stats/teams/{teamId:D}/vs" + (query.Count == 0 ? string.Empty : "?" + string.Join("&", query));
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return (IReadOnlyList<TeamVsStat>)Array.Empty<TeamVsStat>();
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<TeamVsStat>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<TeamVsStat>)(list ?? new List<TeamVsStat>());
        }, ct);

    public Task<HallOfFameBundle> GetHallOfFameAsync(
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var query = new List<string>();
            AppendFormatIds(query, formatIds);
            AppendGuidIds(query, "tournamentIds", tournamentIds);
            AppendGuidIds(query, "seriesIds", seriesIds);
            AppendGuidIds(query, "matchIds", matchIds);
            var url = "api/hall-of-fame" + (query.Count == 0 ? string.Empty : "?" + string.Join("&", query));
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var dto = await response.Content.ReadFromJsonAsync<HallOfFameBundle>(JsonOptions, ct).ConfigureAwait(false);
            return dto ?? new HallOfFameBundle();
        }, ct);

    public Task<ApiPagedResult<TrophyRow>> GetHallOfFamePageAsync(
        int skip,
        string category,
        string? q = null,
        IReadOnlyList<Guid>? formatIds = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        CancellationToken ct = default)
        => GetPagedAsync<TrophyRow>(
            "api/hall-of-fame/page" + StatsPageQuery(
                skip, q, sort: null, ascending: false, fromUtc: null, toExclusiveUtc: null, venueId: null, source: null, formatIds, category,
                tournamentIds, seriesIds, matchIds),
            ct);

    public Task<IReadOnlyList<ApiFormatDto>> GetFormatsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/formats", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiFormatDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiFormatDto>)(list ?? new List<ApiFormatDto>());
        }, ct);

    public Task<ApiPagedResult<ApiFormatDto>> GetFormatsPageAsync(int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<ApiFormatDto>("api/formats/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<ApiFormatDto?> GetFormatAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/formats/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiFormatDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<ApiFormatDto> CreateFormatAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiFormatDto>(HttpMethod.Post, "api/formats", body, ct);

    public Task<ApiFormatDto> UpdateFormatAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiFormatDto>(HttpMethod.Put, $"api/formats/{id:D}", body, ct);

    public Task DeleteFormatAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/formats/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiAuctionDto>> GetAuctionsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/auctions", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiAuctionDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiAuctionDto>)(list ?? new List<ApiAuctionDto>());
        }, ct);

    public Task<ApiPagedResult<ApiAuctionDto>> GetAuctionsPageAsync(int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<ApiAuctionDto>("api/auctions/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<ApiAuctionDto?> GetAuctionAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/auctions/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiAuctionDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);
    public Task<ApiAuctionDto> CreateAuctionAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiAuctionDto>(HttpMethod.Post, "api/auctions", body, ct);

    public Task<ApiAuctionDto> UpdateAuctionAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiAuctionDto>(HttpMethod.Put, $"api/auctions/{id:D}", body, ct);

    public Task DeleteAuctionAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/auctions/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<AuctionReportRow>> GetAuctionReportAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/auctions/report", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<AuctionReportRow>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<AuctionReportRow>)(list ?? new List<AuctionReportRow>());
        }, ct);

    public Task<IReadOnlyList<ApiVenueDto>> GetVenuesAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/venues", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiVenueDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiVenueDto>)(list ?? new List<ApiVenueDto>());
        }, ct);

    public Task<ApiPagedResult<ApiVenueDto>> GetVenuesPageAsync(int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<ApiVenueDto>("api/venues/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<ApiVenueDto?> GetVenueAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/venues/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiVenueDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<ApiVenueDto> CreateVenueAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiVenueDto>(HttpMethod.Post, "api/venues", body, ct);

    public Task<ApiVenueDto> UpdateVenueAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiVenueDto>(HttpMethod.Put, $"api/venues/{id:D}", body, ct);

    public Task DeleteVenueAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/venues/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiVenueBookingDto>> GetVenueBookingsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/venuebookings", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiVenueBookingDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiVenueBookingDto>)(list ?? new List<ApiVenueBookingDto>());
        }, ct);

    public Task<ApiPagedResult<ApiVenueBookingDto>> GetVenueBookingsPageAsync(int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<ApiVenueBookingDto>("api/venuebookings/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<ApiVenueBookingDto?> GetVenueBookingAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/venuebookings/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiVenueBookingDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<ApiVenueBookingDto> CreateVenueBookingAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiVenueBookingDto>(HttpMethod.Post, "api/venuebookings", body, ct);

    public Task<ApiVenueBookingDto> UpdateVenueBookingAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiVenueBookingDto>(HttpMethod.Put, $"api/venuebookings/{id:D}", body, ct);

    public Task DeleteVenueBookingAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/venuebookings/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiExpenseDto>> GetExpensesAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/expenses", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiExpenseDto>>(JsonOptions, ct).ConfigureAwait(false);
            return (IReadOnlyList<ApiExpenseDto>)(list ?? new List<ApiExpenseDto>());
        }, ct);

    public Task<ApiPagedResult<ApiExpenseDto>> GetExpensesPageAsync(int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<ApiExpenseDto>("api/expenses/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<ApiExpenseDto?> GetExpenseAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/expenses/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiExpenseDto>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<ApiExpenseDto> CreateExpenseAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiExpenseDto>(HttpMethod.Post, "api/expenses", body, ct);

    public Task<ApiExpenseDto> UpdateExpenseAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiExpenseDto>(HttpMethod.Put, $"api/expenses/{id:D}", body, ct);

    public Task DeleteExpenseAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/expenses/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiTournamentListDto>> GetTournamentsAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/tournaments", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiTournamentListDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiTournamentListDto>)(list ?? new List<ApiTournamentListDto>());
        }, ct);

    public Task<ApiPagedResult<ApiTournamentListDto>> GetTournamentsPageAsync(int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<ApiTournamentListDto>("api/tournaments/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<ApiTournamentDetailDto?> GetTournamentAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/tournaments/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiTournamentDetailDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<ApiTournamentDetailDto> CreateTournamentAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiTournamentDetailDto>(HttpMethod.Post, "api/tournaments", body, ct);

    public Task<ApiTournamentDetailDto> UpdateTournamentAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiTournamentDetailDto>(HttpMethod.Put, $"api/tournaments/{id:D}", body, ct);

    public Task<ApiTournamentDetailDto> GenerateTournamentAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.PostAsync($"api/tournaments/{id:D}/generate", null, ct)
                .ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiTournamentDetailDto>(JsonOptions, ct)
                       .ConfigureAwait(false)
                   ?? throw new InvalidOperationException("Empty API response.");
        }, ct);

    public Task<ApiTournamentDetailDto> LinkTournamentMatchAsync(
        Guid id, Guid fixtureId, Guid matchId, CancellationToken ct = default)
        => SendJsonAsync<ApiTournamentDetailDto>(
            HttpMethod.Post,
            $"api/tournaments/{id:D}/fixtures/{fixtureId:D}/link-match",
            new { matchId },
            ct);

    public Task DeleteTournamentAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/tournaments/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiSeriesListDto>> GetSeriesListAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/series", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiSeriesListDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiSeriesListDto>)(list ?? new List<ApiSeriesListDto>());
        }, ct);

    public Task<ApiPagedResult<ApiSeriesListDto>> GetSeriesPageAsync(int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<ApiSeriesListDto>("api/series/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<ApiSeriesDetailDto?> GetSeriesAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/series/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiSeriesDetailDto>(JsonOptions, ct)
                .ConfigureAwait(false);
        }, ct);

    public Task<ApiSeriesDetailDto> CreateSeriesAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiSeriesDetailDto>(HttpMethod.Post, "api/series", body, ct);

    public Task<ApiSeriesDetailDto> UpdateSeriesAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiSeriesDetailDto>(HttpMethod.Put, $"api/series/{id:D}", body, ct);

    public Task<ApiSeriesDetailDto> GenerateSeriesAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.PostAsync($"api/series/{id:D}/generate", null, ct)
                .ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiSeriesDetailDto>(JsonOptions, ct)
                       .ConfigureAwait(false)
                   ?? throw new InvalidOperationException("Empty API response.");
        }, ct);

    public Task<ApiSeriesDetailDto> LinkSeriesMatchAsync(
        Guid id, Guid fixtureId, Guid matchId, CancellationToken ct = default)
        => SendJsonAsync<ApiSeriesDetailDto>(
            HttpMethod.Post,
            $"api/series/{id:D}/fixtures/{fixtureId:D}/link-match",
            new { matchId },
            ct);

    public Task DeleteSeriesAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/series/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<ApiLeagueDto>> GetLeaguesAsync(CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync("api/leagues", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<ApiLeagueDto>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<ApiLeagueDto>)(list ?? new List<ApiLeagueDto>());
        }, ct);

    public Task<ApiPagedResult<ApiLeagueDto>> GetLeaguesPageAsync(int skip, string? q = null, CancellationToken ct = default)
        => GetPagedAsync<ApiLeagueDto>("api/leagues/page" + ListPaging.Query(skip, ("q", q)), ct);

    public Task<ApiLeagueDto?> GetLeagueAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/leagues/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiLeagueDto>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<ApiLeagueDto> CreateLeagueAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiLeagueDto>(HttpMethod.Post, "api/leagues", body, ct);

    public Task<ApiLeagueDto> UpdateLeagueAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiLeagueDto>(HttpMethod.Put, $"api/leagues/{id:D}", body, ct);

    public Task DeleteLeagueAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.DeleteAsync($"api/leagues/{id:D}", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
        }, ct);

    public Task<ApiPagedResult<ApiLeagueAdminDto>> GetManagedLeaguesPageAsync(
        int skip, string? q = null, string? status = null, CancellationToken ct = default)
        => GetPagedAsync<ApiLeagueAdminDto>(
            "api/leagues/manage/page" + ListPaging.Query(skip, ("q", q), ("status", status)), ct);

    public Task<ApiLeagueAdminDto?> GetManagedLeagueAsync(Guid id, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/leagues/manage/{id:D}", ct).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return null;
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            return await response.Content.ReadFromJsonAsync<ApiLeagueAdminDto>(JsonOptions, ct).ConfigureAwait(false);
        }, ct);

    public Task<ApiLeagueSubscriptionDetail> GetLeagueSubscriptionAsync(Guid leagueId, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            using var response = await http.GetAsync($"api/leagues/{leagueId:D}/subscription", ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var result = await response.Content.ReadFromJsonAsync<ApiLeagueSubscriptionDetail>(JsonOptions, ct).ConfigureAwait(false);
            return result ?? throw new InvalidOperationException("Empty API response.");
        }, ct);

    public Task<ApiLeagueSubscriptionDetail> AddLeagueSubscriptionPaymentAsync(Guid leagueId, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiLeagueSubscriptionDetail>(HttpMethod.Post, $"api/leagues/{leagueId:D}/subscription/payments", body, ct);

    public Task<ApiLeagueSubscriptionDetail> VoidLeagueSubscriptionPaymentAsync(Guid leagueId, Guid paymentId, string reason, CancellationToken ct = default)
        => SendJsonAsync<ApiLeagueSubscriptionDetail>(
            HttpMethod.Post, $"api/leagues/{leagueId:D}/subscription/payments/{paymentId:D}/void", new { reason }, ct);

    public Task<ApiLeagueSubscriptionDetail> SetLeagueTrialEndAsync(Guid leagueId, DateOnly trialEndsOn, CancellationToken ct = default)
        => SendJsonAsync<ApiLeagueSubscriptionDetail>(
            HttpMethod.Put, $"api/leagues/{leagueId:D}/subscription/trial", new { trialEndsOn }, ct);

    public Task<ApiLeagueAdminDto> CreateManagedLeagueAsync(object body, CancellationToken ct = default)
        => SendJsonAsync<ApiLeagueAdminDto>(HttpMethod.Post, "api/leagues", body, ct);

    public Task<ApiLeagueAdminDto> UpdateManagedLeagueAsync(Guid id, object body, CancellationToken ct = default)
        => SendJsonAsync<ApiLeagueAdminDto>(HttpMethod.Put, $"api/leagues/{id:D}", body, ct);

    public Task<ApiLeagueAdminDto> SetLeagueActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
        => SendJsonAsync<ApiLeagueAdminDto>(
            HttpMethod.Post,
            $"api/leagues/{id:D}/{(isActive ? "activate" : "deactivate")}",
            new { },
            ct);

    private static string StatsPageQuery(
        int skip,
        string? q,
        string? sort,
        bool ascending,
        DateTime? fromUtc,
        DateTime? toExclusiveUtc,
        Guid? venueId,
        string? source,
        IReadOnlyList<Guid>? formatIds,
        string? category = null,
        IReadOnlyList<Guid>? tournamentIds = null,
        IReadOnlyList<Guid>? seriesIds = null,
        IReadOnlyList<Guid>? matchIds = null,
        bool attendanceFromDebut = false)
    {
        var extra = new List<(string Key, string? Value)>
        {
            ("q", q),
            ("sort", sort),
            ("dir", sort is null ? null : ascending ? "asc" : "desc"),
            ("category", category),
            ("source", string.IsNullOrWhiteSpace(source)
                       || string.Equals(source, "matches", StringComparison.OrdinalIgnoreCase)
                ? null
                : source),
            ("fromUtc", fromUtc?.ToString("O")),
            ("toExclusiveUtc", toExclusiveUtc?.ToString("O")),
            ("venueId", venueId is Guid vid && vid != Guid.Empty ? vid.ToString("D") : null),
            ("attendanceFromDebut", attendanceFromDebut ? "true" : null)
        };
        var qs = ListPaging.Query(skip, extra.ToArray());
        qs = AppendGuidIdsToQuery(qs, "formatIds", formatIds);
        qs = AppendGuidIdsToQuery(qs, "tournamentIds", tournamentIds);
        qs = AppendGuidIdsToQuery(qs, "seriesIds", seriesIds);
        qs = AppendGuidIdsToQuery(qs, "matchIds", matchIds);
        return qs;
    }

    private static string AppendGuidIdsToQuery(string qs, string key, IReadOnlyList<Guid>? ids)
    {
        if (ids is null)
            return qs;
        foreach (var id in ids)
        {
            if (id != Guid.Empty)
                qs += $"&{key}={id:D}";
        }
        return qs;
    }

    public Task<IReadOnlyList<BattingPositionStat>> GetBattingPositionsAsync(
        Guid playerId, HeadToHeadFilter filter, bool asCaptain = false, Guid? captainPlayerId = null,
        bool captainOpponentSide = false, bool asPlayer = false, CancellationToken ct = default)
        => RunAsync(async http =>
        {
            var extra = new List<string>();
            if (asCaptain) extra.Add("asCaptain=true");
            if (asPlayer) extra.Add("asPlayer=true");
            if (captainPlayerId is Guid captainId && captainId != Guid.Empty)
                extra.Add($"captainPlayerId={captainId:D}");
            if (captainOpponentSide) extra.Add("captainOpponentSide=true");
            var url = $"api/stats/batting-positions/{playerId:D}" + HeadToHeadQuery(filter, null, extra);
            using var response = await http.GetAsync(url, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var list = await response.Content.ReadFromJsonAsync<List<BattingPositionStat>>(JsonOptions, ct)
                .ConfigureAwait(false);
            return (IReadOnlyList<BattingPositionStat>)(list ?? new List<BattingPositionStat>());
        }, ct);

    /// <summary>Empty, or "?..." with every filter that is set.</summary>
    private static string HeadToHeadQuery(HeadToHeadFilter? filter, string? source = null, List<string>? extra = null)
    {
        var query = extra ?? new List<string>();
        if (!string.IsNullOrWhiteSpace(source)
            && !string.Equals(source, "matches", StringComparison.OrdinalIgnoreCase))
            query.Add($"source={Uri.EscapeDataString(source)}");
        if (filter is not null)
        {
            if (filter.FromUtc is DateTime from)
                query.Add($"fromUtc={Uri.EscapeDataString(from.ToString("O"))}");
            if (filter.ToExclusiveUtc is DateTime to)
                query.Add($"toExclusiveUtc={Uri.EscapeDataString(to.ToString("O"))}");
            if (filter.VenueId is Guid venueId && venueId != Guid.Empty)
                query.Add($"venueId={venueId:D}");
            AppendFormatIds(query, filter.FormatIds);
            AppendGuidIds(query, "tournamentIds", filter.TournamentIds);
            AppendGuidIds(query, "seriesIds", filter.SeriesIds);
            AppendGuidIds(query, "matchIds", filter.MatchIds);
        }
        return query.Count == 0 ? string.Empty : "?" + string.Join("&", query);
    }

    private static void AppendFormatIds(List<string> query, IReadOnlyList<Guid>? formatIds)
        => AppendGuidIds(query, "formatIds", formatIds);

    private static void AppendGuidIds(List<string> query, string key, IReadOnlyList<Guid>? ids)
    {
        if (ids is null)
            return;
        foreach (var id in ids)
        {
            if (id != Guid.Empty)
                query.Add($"{key}={id:D}");
        }
    }

    private Task<T> SendJsonAsync<T>(HttpMethod method, string url, object body, CancellationToken ct)
        => RunAsync(async http =>
        {
            using var request = new HttpRequestMessage(method, url)
            {
                Content = JsonContent.Create(body, options: JsonOptions)
            };
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            await EnsureSuccessAsync(response, ct).ConfigureAwait(false);
            var result = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct).ConfigureAwait(false);
            return result ?? throw new InvalidOperationException("Empty API response.");
        }, ct);

    private async Task<T> RunAsync<T>(Func<HttpClient, Task<T>> work, CancellationToken ct)
    {
        try
        {
            // Do not trust Connectivity.NetworkAccess here — on Windows it often reports
            // "no internet" even when HTTPS / LAN works, which blocked Statistics entirely.
            var http = _httpClientFactory.CreateClient(ApiOptions.HttpClientName);
            return await work(http).ConfigureAwait(false);
        }
        catch (SessionExpiredException)
        {
            throw;
        }
        catch (AuthFailedException)
        {
            throw;
        }
        catch (OfflineException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex) when (NetworkUi.IsHttpTimeout(ex))
        {
            // Reachable host, slow Cloudflare/API — not "offline / unreachable".
            throw new TimeoutException(NetworkUi.SlowServerMessage, ex);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException)
        {
            // Never mask parse/schema mismatches as Offline — Sync UI must show the real cause.
            throw new InvalidDataException(
                "The API returned data this app could not read. Check the deployed API version.",
                ex);
        }
        catch (Exception ex) when (NetworkUi.IsNetworkFailure(ex))
        {
            throw new OfflineException(NetworkUi.OfflineMessage, ex);
        }
    }

    private async Task RunAsync(Func<HttpClient, Task> work, CancellationToken ct)
    {
        await RunAsync(async http =>
        {
            await work(http).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return;

        var code = (int)response.StatusCode;
        var detail = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var reason = string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail.Trim();
        if (reason is { Length: >= 2 } && reason[0] == '"' && reason[^1] == '"')
            reason = reason[1..^1];
        // Origin down behind Cloudflare — true unreachable.
        if (code is 502 or 503 or 504)
            throw new OfflineException(NetworkUi.OfflineMessage);

        throw new HttpRequestException($"API {code}: {reason}", null, response.StatusCode);
    }
}
