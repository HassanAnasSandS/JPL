using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JPL.Services;

namespace JPL.ViewModels;

/// <summary>One recorded fee in the league's payment history.</summary>
public sealed class SubscriptionPaymentRow
{
    public Guid Id { get; init; }
    public string AmountText { get; init; } = string.Empty;
    public string PaidText { get; init; } = string.Empty;
    public string PeriodText { get; init; } = string.Empty;
    public string? Notes { get; init; }
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool IsVoided { get; init; }
    public string? VoidText { get; init; }
    public bool CanVoid => !IsVoided;
    public double RowOpacity => IsVoided ? 0.55 : 1.0;
}

/// <summary>
/// Platform admin: league subscription — status, record a fee received (cash / bank / wallet),
/// payment history with void, and trial end adjustment. Live API only.
/// </summary>
[QueryProperty(nameof(LeagueId), "id")]
public partial class LeagueSubscriptionViewModel : ObservableObject
{
    private static readonly CultureInfo Pk = CultureInfo.InvariantCulture;
    private readonly ILeagueAdminService _leagues;
    private readonly IAuthService _auth;
    private readonly IUsersModuleGate _gate;
    private Guid _leagueId;
    private ApiSubscriptionStatus? _status;

    public string? LeagueId { get; set; }

    public ObservableCollection<SubscriptionPaymentRow> Payments { get; } = new();
    public IReadOnlyList<string> Methods { get; } = ["Cash", "Bank transfer", "JazzCash", "Easypaisa", "Cheque", "Other"];
    public IReadOnlyList<string> YearOptions { get; } = ["1 year", "2 years", "3 years", "4 years", "5 years"];
    public DateTime Today => DateTime.Today;

    [ObservableProperty] private string title = "League fees";
    [ObservableProperty] private string leagueName = string.Empty;
    [ObservableProperty] private string phaseText = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private Color statusColor = Colors.Gray;
    [ObservableProperty] private string datesText = string.Empty;

    [ObservableProperty] private string amountText = string.Empty;
    [ObservableProperty] private DateTime paidOn = DateTime.Today;
    [ObservableProperty] private string selectedMethod = "Cash";
    [ObservableProperty] private string? reference;
    [ObservableProperty] private string? notes;
    [ObservableProperty] private int yearsIndex;
    [ObservableProperty] private string coverPreview = string.Empty;

    [ObservableProperty] private DateTime trialEndsOn = DateTime.Today;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool isLoaded;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private string? successMessage;

    public LeagueSubscriptionViewModel(ILeagueAdminService leagues, IAuthService auth, IUsersModuleGate gate)
    {
        _leagues = leagues;
        _auth = auth;
        _gate = gate;
    }

    public bool HasPayments => Payments.Count > 0;
    public bool HasNoPayments => IsLoaded && Payments.Count == 0;
    public bool CanSave => IsLoaded && !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanSave));
    partial void OnIsLoadedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(HasNoPayments));
    }
    partial void OnPaidOnChanged(DateTime value) => UpdatePreview();
    partial void OnYearsIndexChanged(int value) => UpdatePreview();

    public async Task InitializeAsync()
    {
        if (_auth.Current?.CanManageLeagues != true || !_gate.IsUnlocked)
        {
            await Shell.Current.GoToAsync("..").ConfigureAwait(true);
            return;
        }

        if (!Guid.TryParse(LeagueId, out var id) || id == Guid.Empty)
        {
            ErrorMessage = "League not found.";
            return;
        }

        // Returning from a picker / prompt: keep what was typed.
        if (IsLoaded && id == _leagueId)
            return;
        _leagueId = id;
        await LoadAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (_leagueId == Guid.Empty)
            return;
        await RunAsync(() => _leagues.GetSubscriptionAsync(_leagueId), resetForm: true).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AddPaymentAsync()
    {
        if (!CanSave)
            return;
        ErrorMessage = null;
        SuccessMessage = null;
        if (!decimal.TryParse(AmountText?.Replace(",", string.Empty).Trim(), NumberStyles.Number, Pk, out var amount)
            || amount <= 0)
        {
            ErrorMessage = "Enter the amount received (e.g. 12000).";
            return;
        }

        var years = YearsIndex + 1;
        var ok = await Shell.Current.DisplayAlert(
            "Record payment?",
            $"{LeagueName}\nPKR {amount:N0} received on {PaidOn:dd MMM yyyy} by {SelectedMethod}.\n{CoverPreview}",
            "Record",
            "Cancel").ConfigureAwait(true);
        if (!ok)
            return;

        var draft = new SubscriptionPaymentDraft(
            amount, DateOnly.FromDateTime(PaidOn), SelectedMethod, Reference, Notes, years);
        if (await RunAsync(() => _leagues.AddPaymentAsync(_leagueId, draft), resetForm: true).ConfigureAwait(true))
            SuccessMessage = "Payment recorded. The league is renewed.";
    }

    [RelayCommand]
    private async Task VoidAsync(SubscriptionPaymentRow? row)
    {
        if (row is null || !row.CanVoid || !CanSave)
            return;
        ErrorMessage = null;
        SuccessMessage = null;
        var reason = await Shell.Current.DisplayPromptAsync(
            "Cancel this payment?",
            $"{row.AmountText} · {row.PaidText}\nThe league loses the time this payment added. Why is it being cancelled?",
            "Cancel payment",
            "Keep",
            placeholder: "e.g. entered twice",
            maxLength: 300).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(reason))
            return;
        if (await RunAsync(() => _leagues.VoidPaymentAsync(_leagueId, row.Id, reason), resetForm: false).ConfigureAwait(true))
            SuccessMessage = "Payment cancelled.";
    }

    [RelayCommand]
    private async Task SetTrialAsync()
    {
        if (!CanSave)
            return;
        ErrorMessage = null;
        SuccessMessage = null;
        var ok = await Shell.Current.DisplayAlert(
            "Change free trial?",
            $"Free trial for {LeagueName} will end on {TrialEndsOn:dd MMM yyyy}.",
            "Save",
            "Cancel").ConfigureAwait(true);
        if (!ok)
            return;
        if (await RunAsync(() => _leagues.SetTrialEndAsync(_leagueId, DateOnly.FromDateTime(TrialEndsOn)), resetForm: false)
                .ConfigureAwait(true))
            SuccessMessage = "Trial updated.";
    }

    private async Task<bool> RunAsync(Func<Task<ApiLeagueSubscriptionDetail>> call, bool resetForm)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            var detail = await call().ConfigureAwait(true);
            Apply(detail, resetForm);
            IsLoaded = true;
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = NetworkUi.IsNetworkFailure(ex) ? NetworkUi.OfflineMessage : ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(ApiLeagueSubscriptionDetail detail, bool resetForm)
    {
        _status = detail.Status;
        LeagueName = detail.LeagueName;
        Title = $"Fees · {detail.LeagueName}";
        var s = detail.Status;
        PhaseText = s.Phase switch
        {
            "Trial" => "FREE TRIAL",
            "Active" => "PAID",
            "Grace" => "PAYMENT DUE",
            _ => "EXPIRED · READ-ONLY"
        };
        StatusColor = LeagueSubscriptionColors.For(s.Phase, s.ShowWarning);
        StatusMessage = s.Message;
        DatesText = $"Free trial ends {s.TrialEndsOn:dd MMM yyyy}"
                    + (s.PaidThrough is DateOnly paid ? $"  ·  Paid through {paid:dd MMM yyyy}" : "  ·  No payments yet")
                    + $"\nAccess until {s.ExpiresOn:dd MMM yyyy}  ·  Read-only after {s.GraceEndsOn:dd MMM yyyy}";
        TrialEndsOn = s.TrialEndsOn.ToDateTime(TimeOnly.MinValue);

        Payments.Clear();
        foreach (var p in detail.Payments)
        {
            Payments.Add(new SubscriptionPaymentRow
            {
                Id = p.Id,
                AmountText = $"{p.Currency} {p.Amount:N0}",
                PaidText = $"{p.PaidOn:dd MMM yyyy} · {p.Method}"
                           + (string.IsNullOrWhiteSpace(p.Reference) ? string.Empty : $" · Ref {p.Reference}"),
                PeriodText = $"Covers {p.PeriodStart:dd MMM yyyy} – {p.PeriodEnd:dd MMM yyyy} ({p.Years} year{(p.Years == 1 ? "" : "s")})",
                Notes = p.Notes,
                IsVoided = p.IsVoided,
                VoidText = p.IsVoided ? $"Cancelled: {p.VoidReason}" : null
            });
        }
        OnPropertyChanged(nameof(HasPayments));
        OnPropertyChanged(nameof(HasNoPayments));

        if (resetForm)
        {
            AmountText = string.Empty;
            PaidOn = DateTime.Today;
            SelectedMethod = Methods[0];
            Reference = null;
            Notes = null;
            YearsIndex = 0;
        }
        UpdatePreview();
    }

    /// <summary>Same rule as the API: early or in-grace payments continue from the current end date.</summary>
    private void UpdatePreview()
    {
        if (_status is null)
        {
            CoverPreview = string.Empty;
            return;
        }
        var paid = DateOnly.FromDateTime(PaidOn);
        var years = Math.Clamp(YearsIndex + 1, 1, 5);
        var start = paid <= _status.GraceEndsOn ? _status.ExpiresOn.AddDays(1) : paid;
        var end = start.AddYears(years).AddDays(-1);
        CoverPreview = $"This payment will cover {start:dd MMM yyyy} – {end:dd MMM yyyy}.";
    }
}
