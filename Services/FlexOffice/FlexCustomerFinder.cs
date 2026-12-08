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
    public async Task<(FlexSubscriptionTab Subscription, string CrmLink)> FindAsync(string plate, DateTime fineTimeInIsrael, CancellationToken ct = default)
    {
        var decision = await sourceResolver.ResolveAsync(null, plate, fineTimeInIsrael, ct);

        var tab = decision.Source.Subscription;
        if (decision.Candidates.Count > 0)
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
