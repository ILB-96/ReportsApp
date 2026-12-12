using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.UI;

namespace Reports.Services.FlexOffice;

/// <summary>
/// Finds the customer who had a car at a given time: the FlexOffice subscription (asking the user when there
/// are several) and its CRM account link. Throws a Hebrew message when that isn't possible.
/// </summary>
public sealed class FlexCustomerFinder(ICaseSourceResolver sourceResolver, IFlexOfficeClient flexOffice, INotificationService notifications)
{
    /// <summary>
    /// Without asking: the one subscription that had the car at that time and its CRM link; or the candidates
    /// when there are several; or the problem when there is none.
    /// </summary>
    public async Task<FlexCustomerLookup> LookupAsync(string plate, DateTime fineTimeInIsrael, CancellationToken ct = default)
    {
        var decision = await sourceResolver.ResolveAsync(null, plate, fineTimeInIsrael, ct);
        if (decision.Candidates.Count > 1)
            return new FlexCustomerLookup(null, null, decision.Candidates, null);

        var tab = decision.Candidates.Count == 1 ? decision.Candidates[0] : decision.Source.Subscription;
        if (tab is null)
            return new FlexCustomerLookup(null, null, [], decision.LookupProblem ?? UiText.NoFlexSubscriptionForFine);

        var subscription = await flexOffice.GetSubscriptionAsync(tab.SubscriptionId, ct);
        if (!Uri.TryCreate(subscription.CrmAccountLink, UriKind.Absolute, out var link) ||
            !link.Host.EndsWith(".crm4.dynamics.com", StringComparison.OrdinalIgnoreCase))
            return new FlexCustomerLookup(tab, null, [], UiText.FlexSubscriptionHasNoCrmLink);

        return new FlexCustomerLookup(tab, link.ToString(), [], null);
    }

    public async Task<(FlexSubscriptionTab Subscription, string CrmLink)> FindAsync(string plate, DateTime fineTimeInIsrael, CancellationToken ct = default)
    {
        var decision = await sourceResolver.ResolveAsync(null, plate, fineTimeInIsrael, ct);

        // A single candidate needs no choice.
        var tab = decision.Candidates.Count == 1 ? decision.Candidates[0] : decision.Source.Subscription;
        if (decision.Candidates.Count > 1)
        {
            var labels = decision.Candidates.Select(UiText.FlexSubscriptionChoice).ToList();
            var picked = await notifications.PickAsync(
                decision.FoundByLookup ? UiText.PickFlexLookupTitle : UiText.PickFlexSubscriptionTitle, labels);
            tab = picked is int i ? decision.Candidates[i] : null;
        }

        if (tab is null)
            throw new UserFacingException(decision.LookupProblem ?? UiText.NoFlexSubscriptionForFine);

        var subscription = await flexOffice.GetSubscriptionAsync(tab.SubscriptionId, ct);
        if (!Uri.TryCreate(subscription.CrmAccountLink, UriKind.Absolute, out var link) ||
            !link.Host.EndsWith(".crm4.dynamics.com", StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException(UiText.FlexSubscriptionHasNoCrmLink);

        AppLog.Info($"Transfer customer from FlexOffice subscription {CaseSource.ShortId(tab)} (by lookup: {decision.FoundByLookup}).");
        return (tab, link.ToString());
    }
}

/// <summary>The result of <see cref="FlexCustomerFinder.LookupAsync"/>.</summary>
public sealed record FlexCustomerLookup(
    FlexSubscriptionTab? Subscription,
    string? CrmLink,
    IReadOnlyList<FlexSubscriptionTab> Candidates,
    string? Problem)
{
    public bool Found => CrmLink is not null;
}
