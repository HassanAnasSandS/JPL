namespace JPL.Api.Models;

/// <summary>
/// One annual fee received for a league (cash / bank / wallet — collected outside the app and
/// recorded here by the platform admin). Each payment extends the league by <see cref="Years"/>.
/// Payments are never deleted: a mistake is voided with a reason so the history stays honest.
/// </summary>
public sealed class LeagueSubscriptionPayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LeagueId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "PKR";
    /// <summary>Day the money was received.</summary>
    public DateOnly PaidOn { get; set; }
    /// <summary>Cash, Bank transfer, JazzCash, Easypaisa, Other…</summary>
    public string Method { get; set; } = string.Empty;
    /// <summary>Receipt / transaction id.</summary>
    public string? Reference { get; set; }
    public string? Notes { get; set; }
    public int Years { get; set; } = 1;
    /// <summary>First day this payment covers (inclusive).</summary>
    public DateOnly PeriodStart { get; set; }
    /// <summary>Last day this payment covers (inclusive).</summary>
    public DateOnly PeriodEnd { get; set; }
    public Guid? RecordedByUserId { get; set; }
    public long RecordedAtUnixMs { get; set; }
    public bool IsVoided { get; set; }
    public string? VoidReason { get; set; }
    public long? VoidedAtUnixMs { get; set; }
}
