using Reports.Resources;
using Reports.Services.BetterwayApi;
using Reports.Services.UI;

namespace Reports.Services.Drivers;

/// <summary>
/// The "load the CRM draft, then look the driver up in Betterway" flow shared by the
/// Driver, Reservation and Deposition pages.
/// </summary>
public sealed class DriverLookupFlow(
    IDriverDraftService draftService,
    IBetterwayDriverSearch driverSearch,
    INotificationService notifications)
{
    public Task<(CreateDriverDraft Draft, Reservation.ReservationReceipt? Reservation)> LoadDraftAsync(
        CreateDriverRequest request, CancellationToken ct = default) =>
        draftService.LoadDraftAsync(request, ct);

    /// <summary>
    /// Searches Betterway by phone. One hit is used automatically (with a short notice);
    /// several hits open a picker. Returns null when nothing was found or the user skipped the picker.
    /// </summary>
    public async Task<DriverSearchHit?> FindExistingDriverAsync(string? phone, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;

        var result = await driverSearch.SearchAllProfilesAsync(phone.Trim(), ct);
        ct.ThrowIfCancellationRequested();

        switch (result.AllHits.Count)
        {
            case 0:
                return null;

            case 1:
                notifications.Info(UiText.DriverFoundIn(string.Join(", ", result.ProfilesWithMatch)));
                return result.AllHits[0];

            default:
                var labels = result.AllHits
                    .Select(h => $"{h.Profile} — {h.Driver.Name} (ת.ז. {h.Driver.IdNumber})")
                    .ToList();
                var index = await notifications.PickAsync(UiText.PickDriverTitle, labels);
                if (index is null)
                {
                    notifications.Info(UiText.DriverPickCancelled);
                    return null;
                }
                return result.AllHits[index.Value];
        }
    }
}
