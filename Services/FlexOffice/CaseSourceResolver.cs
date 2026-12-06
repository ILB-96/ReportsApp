using Reports.Services.ChromeSync;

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
/// <param name="Candidates">More than one FlexOffice subscription matched the plate: the user must pick (Source is None).</param>
/// <param name="UnmatchedFlexTabs">FlexOffice subscription tabs that are open but show a different plate (ignored).</param>
public sealed record CaseSourceDecision(CaseSource Source, IReadOnlyList<FlexSubscriptionTab> Candidates, int UnmatchedFlexTabs);

public interface ICaseSourceResolver
{
    CaseSourceDecision Resolve(string? reservationNumber, string? plate);
}

/// <summary>
/// The one place that decides FlexOffice vs back office, so the case page and the driver pages
/// (which share forms) can never disagree. A reservation number always means back office.
/// </summary>
public sealed class CaseSourceResolver(ChromeSyncStore store) : ICaseSourceResolver
{
    public CaseSourceDecision Resolve(string? reservationNumber, string? plate) =>
        Decide(reservationNumber, plate, store.GetFlexSubscriptions());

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
