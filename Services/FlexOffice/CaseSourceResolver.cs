using Microsoft.Extensions.DependencyInjection;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.UI;

namespace Reports.Services.FlexOffice;

public enum CaseSourceKind
{
    /// <summary>No source detected: everything is filled by hand, as before.</summary>
    None,

    /// <summary>The case has a reservation number: back-office flow, untouched by FlexOffice.</summary>
    BackOffice,

    /// <summary>No reservation number, and an open FlexOffice subscription shows the fine's plate.</summary>
    FlexOffice,
}

/// <summary>Where a case's/driver's data comes from. Decided once per fetch.</summary>
public sealed record CaseSource(CaseSourceKind Kind, string? ReservationNumber = null, FlexSubscriptionTab? Subscription = null)
{
    public static CaseSource None { get; } = new(CaseSourceKind.None);

    public static CaseSource BackOffice(string reservationNumber) => new(CaseSourceKind.BackOffice, reservationNumber.Trim());

    public static CaseSource FlexOffice(FlexSubscriptionTab subscription) => new(CaseSourceKind.FlexOffice, Subscription: subscription);

    /// <summary>Short id for display: the first 8 characters of the subscription id.</summary>
    public static string ShortId(FlexSubscriptionTab s) => s.SubscriptionId.Length > 8 ? s.SubscriptionId[..8] + "…" : s.SubscriptionId;
}

/// <param name="Source">The decision.</param>
/// <param name="Candidates">The user must pick (Source is None): several subscriptions matched, or only a private (B2C) one.</param>
/// <param name="UnmatchedFlexTabs">FlexOffice subscription tabs that are open but show a different plate (ignored).</param>
/// <param name="FoundByLookup">FinesDesk found the subscription itself, by the car and the fine's time (no tab needed).</param>
/// <param name="LookupProblem">Why the lookup couldn't run (e.g. not signed in to FlexOffice), for the user.</param>
public sealed record CaseSourceDecision(
    CaseSource Source,
    IReadOnlyList<FlexSubscriptionTab> Candidates,
    int UnmatchedFlexTabs,
    bool FoundByLookup = false,
    string? LookupProblem = null);

public interface ICaseSourceResolver
{
    /// <summary>Open FlexOffice tabs only.</summary>
    CaseSourceDecision Resolve(string? reservationNumber, string? plate);

    /// <summary>
    /// Open FlexOffice tabs first (as <see cref="Resolve"/>); when none matches and the fine's time is known,
    /// finds the subscription in FlexOffice by the car: the one whose audit shows this car with the customer then.
    /// </summary>
    Task<CaseSourceDecision> ResolveAsync(string? reservationNumber, string? plate, DateTime? fineTime, CancellationToken ct = default);
}

/// <summary>
/// The one place that decides FlexOffice vs back office, so the case page and the driver pages
/// (which share forms) can never disagree. A reservation number always means back office.
/// </summary>
public sealed class CaseSourceResolver(ChromeSyncStore store, IServiceProvider services) : ICaseSourceResolver
{
    /// <summary>More than this many subscriptions for one car is unusual; only the newest are checked.</summary>
    private const int MaxSubscriptionsChecked = 12;

    public CaseSourceDecision Resolve(string? reservationNumber, string? plate) =>
        Decide(reservationNumber, plate, store.GetFlexSubscriptions());

    public async Task<CaseSourceDecision> ResolveAsync(string? reservationNumber, string? plate, DateTime? fineTime,
        CancellationToken ct = default)
    {
        var decision = Resolve(reservationNumber, plate);
        if (decision.Source.Kind != CaseSourceKind.None || decision.Candidates.Count > 0) return decision;
        if (fineTime is not { } time || Digits(plate).Length < 7) return decision;

        try
        {
            var matches = await LookUpAsync(plate!, time, ct);
            AppLog.Info($"FlexOffice lookup for plate {plate} at {time:dd/MM/yyyy HH:mm}: {matches.Count} match(es)" +
                        string.Concat(matches.Select(m => $" [{m.Subscription.Id[..Math.Min(8, m.Subscription.Id.Length)]} {m.Subscription.Store}]")));

            // One subscription (business or private) is the answer. Among several, a single business one is.
            var business = matches.Where(m => m.Subscription.IsBusiness).ToList();
            var only = matches.Count == 1 ? matches[0] : business.Count == 1 ? business[0] : null;
            if (only is not null)
                return decision with { Source = CaseSource.FlexOffice(ToTab(only, plate!)), FoundByLookup = true };

            // Several: the user decides.
            return matches.Count == 0
                ? decision
                : decision with { Candidates = matches.Select(m => ToTab(m, plate!)).ToList(), FoundByLookup = true };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, "FlexOffice lookup by plate");
            return decision with { LookupProblem = ex is UserFacingException ufe ? ufe.Message : UiText.FlexOfficeFailed };
        }
    }

    private async Task<IReadOnlyList<SubscriptionMatch>> LookUpAsync(string plate, DateTime fineTime, CancellationToken ct)
    {
        var flexOffice = services.GetRequiredService<IFlexOfficeClient>();
        if (await flexOffice.FindVehicleIdAsync(plate, ct) is not { } vehicleId) return [];

        var candidates = FlexOfficeRules.SubscriptionCandidates(await flexOffice.GetVehicleSubscriptionsAsync(vehicleId, ct), fineTime)
            .OrderByDescending(s => s.Delivery ?? s.Start ?? DateTime.MinValue)
            .Take(MaxSubscriptionsChecked)
            .ToList();

        var audits = await Task.WhenAll(candidates.Select(async s => (s, await flexOffice.GetAuditAsync(s.Id, ct))));
        return FlexOfficeRules.MatchSubscriptions(plate, fineTime, audits);
    }

    private static FlexSubscriptionTab ToTab(SubscriptionMatch match, string plate)
    {
        var s = match.Subscription;
        var store = string.IsNullOrWhiteSpace(s.Store) ? "B2B" : s.Store;
        return new FlexSubscriptionTab(
            Url: $"https://flexoffice.gotoglobal.com/il/stores/{Uri.EscapeDataString(store)}/subscriptions/{s.Id}",
            SubscriptionId: s.Id,
            IsColmobil: FlexOfficeRules.IsColmobilOrder(s.OrderType),
            Plates: [plate],
            Summary: UiText.FlexLookupChoice(s.CustomerName, FlexOfficeRules.FormatForForm(match.Period.Start),
                match.Period.End is { } end ? FlexOfficeRules.FormatForForm(end) : null, isPrivate: !s.IsBusiness),
            Period: match.Period);
    }

    public static CaseSourceDecision Decide(string? reservationNumber, string? plate, IReadOnlyList<FlexSubscriptionTab> openTabs)
    {
        if (!string.IsNullOrWhiteSpace(reservationNumber))
            return new(CaseSource.BackOffice(reservationNumber), [], 0);

        var plateDigits = Digits(plate);
        if (plateDigits.Length < 7 || openTabs.Count == 0)
            return new(CaseSource.None, [], 0);

        var matches = openTabs
            .Where(t => t.Plates.Any(p => Digits(p) == plateDigits))
            .DistinctBy(t => t.SubscriptionId)
            .ToList();

        var unmatched = openTabs.Select(t => t.SubscriptionId).Distinct().Count() - matches.Count;

        return matches.Count switch
        {
            1 => new(CaseSource.FlexOffice(matches[0]), [], unmatched),
            0 => new(CaseSource.None, [], unmatched),
            _ => new(CaseSource.None, matches, unmatched),
        };
    }

    private static string Digits(string? s) => new((s ?? string.Empty).Where(char.IsDigit).ToArray());
}
