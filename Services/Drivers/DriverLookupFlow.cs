using Reports.Resources;
using Reports.Services.BetterwayApi;
using Reports.Services.Registry;
using Reports.Services.UI;
using Reports.ViewModels;

namespace Reports.Services.Drivers;

/// <summary>
/// The "load the CRM draft, then look the driver up in Betterway" flow shared by the
/// Driver, Reservation and Deposition pages.
/// </summary>
public sealed class DriverLookupFlow(
    IDriverDraftService draftService,
    IBetterwayDriverSearch driverSearch,
    ICompanyRegistryLookup companyRegistry,
    INotificationService notifications)
{
    /// <summary>
    /// For a company (ח.פ.) whose address is incomplete, fills the empty address fields from the
    /// Companies Registrar. Never blocks: a failed lookup only shows a short notice.
    /// </summary>
    public async Task FillCompanyAddressAsync(DriverFormViewModel view, CancellationToken ct = default)
    {
        if (!companyRegistry.IsCompanyNumber(view.DriverId)) return;
        if (!string.IsNullOrWhiteSpace(view.Address) && !string.IsNullOrWhiteSpace(view.House) &&
            !string.IsNullOrWhiteSpace(view.City) && !string.IsNullOrWhiteSpace(view.PostalCode)) return;

        try
        {
            var found = await companyRegistry.FindAsync(view.DriverId, ct);
            if (found is null)
            {
                notifications.Info(UiText.CompanyNotInRegistry);
                return;
            }

            if (string.IsNullOrWhiteSpace(view.Address)) view.Address = found.Street;
            if (string.IsNullOrWhiteSpace(view.House)) view.House = found.HouseNumber;
            if (string.IsNullOrWhiteSpace(view.City)) view.City = found.City;
            if (string.IsNullOrWhiteSpace(view.PostalCode)) view.PostalCode = found.PostalCode;

            notifications.Info(UiText.CompanyAddressFilled($"{found.Street} {found.HouseNumber}, {found.City}"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, "Company registry lookup");
            notifications.Info(UiText.CompanyLookupFailed);
        }
    }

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
