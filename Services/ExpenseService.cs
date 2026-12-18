using JPL.Data;
using JPL.Domain;
using Microsoft.EntityFrameworkCore;

namespace JPL.Services;

public sealed record ExpenseContributionDraft(Guid PlayerId, decimal Amount, string Status);
public sealed record ExpenseDraft(string Name, Guid PurchasedByPlayerId, decimal Amount,
    IReadOnlyList<ExpenseContributionDraft> Contributions);

public sealed class ExpenseListItem
{
    public Guid Id { get; init; }
    public Guid CreatedByUserId { get; init; }
    public string CreatedByUsername { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public Guid PurchasedByPlayerId { get; init; }
    public string PurchasedByPlayerName { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public decimal ContributedAmount { get; init; }
    public decimal OutstandingAmount { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public IReadOnlyList<ExpenseContributionItem> Contributions { get; init; } = Array.Empty<ExpenseContributionItem>();
    public bool CanEdit { get; init; }
    public decimal PaidAmount => Contributions.Where(x => string.Equals(x.Status, ExpenseContributionStatus.Paid, StringComparison.OrdinalIgnoreCase)).Sum(x => x.Amount);
    public decimal PendingAmount => Contributions.Where(x => !string.Equals(x.Status, ExpenseContributionStatus.Paid, StringComparison.OrdinalIgnoreCase)).Sum(x => x.Amount);
    public string DateText => CreatedAtUtc.ToString("dd MMM yyyy");
    public string AmountText => Amount.ToString("N0");
    public string ContributedText => ContributedAmount.ToString("N0");
    public string OutstandingText => OutstandingAmount.ToString("N0");
    public string ContributorsLine => Contributions.Count == 0 ? "No player contributions" : $"Paid {PaidAmount:N0} · Pending {PendingAmount:N0}";
    public string OwnerLine => $"Added by {CreatedByUsername}";
}

public sealed class ExpenseDetail
{
    public Guid Id { get; init; }
    public Guid CreatedByUserId { get; init; }
    public string CreatedByUsername { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public Guid PurchasedByPlayerId { get; init; }
    public string PurchasedByPlayerName { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public bool CanEdit { get; init; }
    public IReadOnlyList<ExpenseContributionItem> Contributions { get; init; } = Array.Empty<ExpenseContributionItem>();
}

public sealed class ExpenseContributionItem
{
    public Guid PlayerId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string Status { get; init; } = ExpenseContributionStatus.Pending;
}

public interface IExpenseService
{
    Task<ApiPagedResult<ExpenseListItem>> GetPageAsync(int skip, string? q, CancellationToken ct = default);
    Task<ExpenseDetail?> GetAsync(Guid id, CancellationToken ct = default);
    Task<ExpenseDetail> CreateAsync(ExpenseDraft draft, CancellationToken ct = default);
    Task<ExpenseDetail> UpdateAsync(Guid id, ExpenseDraft draft, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// Expenses live on the server for every role, the League Admin included: each read and write
/// is a direct API call (no local SQLite rows, no outbox, no Sync).
/// </summary>
public sealed class ExpenseService : IExpenseService
{
    private readonly IApiClient _api;
    private readonly IAuthService _auth;
    private readonly IDbContextFactory<JplDbContext> _dbFactory;

    public ExpenseService(IApiClient api, IAuthService auth, IDbContextFactory<JplDbContext> dbFactory)
    {
        _api = api; _auth = auth; _dbFactory = dbFactory;
    }

    public async Task<ApiPagedResult<ExpenseListItem>> GetPageAsync(int skip, string? q, CancellationToken ct = default)
    {
        var live = await LiveApi.RunAsync(() => _api.GetExpensesPageAsync(skip, q, ct)).ConfigureAwait(false);
        return live.WithItems((live.Items ?? [])
            .Select(dto => ToListItem(dto, CanEdit(dto.CreatedByUserId))).ToList());
    }

    public async Task<ExpenseDetail?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var live = await LiveApi.RunAsync(() => _api.GetExpenseAsync(id, ct)).ConfigureAwait(false);
        return live is null || live.IsDeleted ? null : ToDetail(live, CanEdit(live.CreatedByUserId));
    }

    public async Task<ExpenseDetail> CreateAsync(ExpenseDraft draft, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        Validate(draft);
        await EnsurePlayersAsync(draft, ct).ConfigureAwait(false);
        // Id from the app makes a retried create safe (the API returns the saved row).
        var saved = await LiveApi.RunAsync(() => _api.CreateExpenseAsync(Body(Guid.NewGuid(), draft), ct))
            .ConfigureAwait(false);
        return ToDetail(saved, CanEdit(saved.CreatedByUserId));
    }

    public async Task<ExpenseDetail> UpdateAsync(Guid id, ExpenseDraft draft, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        Validate(draft);
        await EnsurePlayersAsync(draft, ct).ConfigureAwait(false);
        var saved = await LiveApi.RunAsync(() => _api.UpdateExpenseAsync(id, Body(id, draft), ct))
            .ConfigureAwait(false);
        return ToDetail(saved, CanEdit(saved.CreatedByUserId));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        await LiveApi.DeleteAsync(() => _api.DeleteExpenseAsync(id, ct)).ConfigureAwait(false);
    }

    private Task EnsurePlayersAsync(ExpenseDraft draft, CancellationToken ct)
        => LiveApi.EnsurePlayersOnServerAsync(_dbFactory, _auth,
            draft.Contributions.Select(c => c.PlayerId).Append(draft.PurchasedByPlayerId), ct);

    private static object Body(Guid id, ExpenseDraft draft) => new
    {
        id,
        name = draft.Name.Trim(),
        purchasedByPlayerId = draft.PurchasedByPlayerId,
        amount = draft.Amount,
        contributions = draft.Contributions.Select(c => new
        {
            playerId = c.PlayerId,
            amount = c.Amount,
            status = ExpenseContributionStatus.Normalize(c.Status)
        }).ToList()
    };

    private ExpenseListItem ToListItem(ApiExpenseDto dto, bool canEdit) => new()
    {
        Id = dto.Id, CreatedByUserId = dto.CreatedByUserId, CreatedByUsername = dto.CreatedByUsername,
        Name = dto.Name, PurchasedByPlayerId = dto.PurchasedByPlayerId, PurchasedByPlayerName = dto.PurchasedByPlayerName,
        Amount = dto.Amount, ContributedAmount = dto.ContributedAmount, OutstandingAmount = dto.OutstandingAmount,
        CreatedAtUtc = dto.CreatedAtUtc, CanEdit = canEdit,
        Contributions = dto.Contributions.Select(ToContribution).ToList()
    };

    private ExpenseDetail ToDetail(ApiExpenseDto dto, bool canEdit) => new()
    {
        Id = dto.Id, CreatedByUserId = dto.CreatedByUserId, CreatedByUsername = dto.CreatedByUsername,
        Name = dto.Name, PurchasedByPlayerId = dto.PurchasedByPlayerId, PurchasedByPlayerName = dto.PurchasedByPlayerName,
        Amount = dto.Amount, CanEdit = canEdit, Contributions = dto.Contributions.Select(ToContribution).ToList()
    };

    private static ExpenseContributionItem ToContribution(ApiExpenseContributionDto row) => new()
    { PlayerId = row.PlayerId, PlayerName = row.PlayerName, Amount = row.Amount, Status = ExpenseContributionStatus.Normalize(row.Status) };

    private bool CanEdit(Guid ownerId) => _auth.CanWrite && _auth.Current?.UserId == ownerId;

    private static void Validate(ExpenseDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Name) || draft.Name.Trim().Length > 160) throw new ArgumentException("Expense name is required (maximum 160 characters).");
        if (draft.PurchasedByPlayerId == Guid.Empty) throw new ArgumentException("Select the player who purchased this expense.");
        if (draft.Amount < 0) throw new ArgumentException("Amount cannot be negative.");
        var ids = new HashSet<Guid>();
        foreach (var row in draft.Contributions)
        {
            if (row.PlayerId == Guid.Empty || !ids.Add(row.PlayerId)) throw new ArgumentException("Each contributing player should be added only once.");
            if (row.Amount < 0) throw new ArgumentException("Contribution amount cannot be negative.");
            if (!ExpenseContributionStatus.IsValid(row.Status)) throw new ArgumentException("Contribution status must be Pending or Paid.");
        }
    }
}
