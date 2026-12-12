using Reports.Resources;
using Reports.Services.BetterwayApi;
using System.IO;
using Reports.Services.Files;
using Reports.Services.FlexOffice;
using Reports.Services.Registry;
using Reports.Services.UI;
using Reports.Utilities;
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
    ICaseSourceResolver sourceResolver,
    IFlexOfficeClient flexOffice,
    INotificationService notifications)
{
    /// <summary>
    /// Decides FlexOffice vs back office for the fetched case. For a FlexOffice case: sets the contract
    /// dates to when this car was with the customer, and downloads + selects the contract and the
    /// handover/return forms. Back-office cases are left exactly as they were. Never blocks: a FlexOffice
    /// problem only shows a notice, and the form can be completed by hand.
    /// </summary>
    /// <param name="planDownloads">Create Driver page only: plan the contract/handover/return downloads, which
    /// happen when the driver is created (<see cref="DownloadFlexFilesAsync"/>). Other pages only get the dates.</param>
    /// <param name="knownSubscription">The subscription is already known (the customer was found through it):
    /// used as is, without looking or asking again.</param>
    public async Task ApplySourceAsync(DriverFormViewModel view, CancellationToken ct = default, bool planDownloads = false,
        Reports.Services.ChromeSync.FlexSubscriptionTab? knownSubscription = null)
    {
        // "תאריך סיום חוזה" (ReportEndDate) holds the fine's date and time and stays that way;
        // it finds the subscription and picks the right handover period.
        DateTime? fineTime = DateInputParser.TryParse(view.ReportEndDate, out var t) ? t : null;

        var decision = knownSubscription is not null
            ? new CaseSourceDecision(CaseSource.FlexOffice(knownSubscription), [], 0)
            : await sourceResolver.ResolveAsync(view.ReservationNumber, view.CarLicense, fineTime, ct);
        view.Source = decision.Source;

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
        {
            if (decision.LookupProblem is { } problem)
                notifications.Info(problem);
            else if (decision.Source.Kind == CaseSourceKind.None && decision.UnmatchedFlexTabs > 0)
                notifications.Info(UiText.FlexTabsNotMatched);
            return;
        }

        view.Source = CaseSource.FlexOffice(tab);
        if (decision.FoundByLookup && decision.Candidates.Count == 0)
            notifications.Info(UiText.FlexFoundByLookup(CaseSource.ShortId(tab)));

        try
        {
            var subscription = await flexOffice.GetSubscriptionAsync(tab.SubscriptionId, ct);
            var audit = await flexOffice.GetAuditAsync(tab.SubscriptionId, ct);

            // The lookup that found the subscription already knows the period: it stands in when reading the
            // audit again gives nothing (it happened: the dates stayed empty although the customer was found).
            var fromAudit = FlexOfficeRules.PeriodFor(view.CarLicense, audit, fineTime);
            var period = fromAudit ?? tab.Period;
            AppLog.Info($"FlexOffice period for subscription {CaseSource.ShortId(tab)}: " +
                        (fromAudit is not null ? "from the audit" : period is not null ? "from the lookup" : "none") +
                        $" ({audit.Count} audit entries)");
            if (period is null)
            {
                notifications.Info(UiText.FlexNoHandover(view.CarLicense));
                return;
            }

            var end = period.End ?? subscription.ExpectedEndDate;
            view.ReportStartDate = FlexOfficeRules.FormatForForm(period.Start);
            // The contract's end goes to "סיום הזמנה"; Betterway gets the later of it and the fine time.
            if (end is { } e) view.ReservationEndDate = FlexOfficeRules.FormatForForm(e);

            var choice = FlexOfficeRules.ChooseDocuments(period, subscription.Documents);
            var contracts = FlexOfficeRules.Contracts(subscription.Documents);

            if (planDownloads)
            {
                // The files are downloaded only when the driver is created; until then, nothing guessed from
                // Downloads may stand in for them.
                view.ContractLink = view.PickupLink = view.ReturnLink = string.Empty;
                view.PendingFlexDownload = new FlexDownloadPlan(
                    tab.SubscriptionId, view.CarLicense, period, fineTime, choice.Pickup, choice.Return, contracts);
            }

            notifications.Info(UiText.FlexDriverPlanned(
                FlexOfficeRules.FormatForForm(period.Start),
                end is { } shownEnd ? FlexOfficeRules.FormatForForm(shownEnd) : null,
                carStillOut: period.End is null,
                planDownloads,
                hasContracts: contracts.Count > 0,
                hasPickup: choice.Pickup is not null,
                hasReturn: choice.Return is not null));

            if (fineTime is { } ft && !period.Contains(ft))
                notifications.Warning(UiText.FineOutsidePeriod(FlexOfficeRules.FormatForForm(ft)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, "FlexOffice driver lookup");
            notifications.Info(ex is UserFacingException ufe ? ufe.Message : UiText.FlexOfficeFailed);
        }
    }

    /// <summary>
    /// Create Driver only, right before the driver is created: downloads the planned FlexOffice files and
    /// fills the contract/handover/return fields that are still empty (a file the user chose is kept).
    /// The contract is the one whose text names this car — see <see cref="FlexOfficeRules.ChooseContract"/>.
    /// Contracts checked but not used are deleted. Returns false if the user chose to stop.
    /// </summary>
    /// <summary>
    /// Copies a freshly downloaded file into Downloads under a name no other file has ("name (1).pdf" when
    /// taken), so an older file with the same name is never used instead of it.
    /// </summary>
    private static string CopyToDownloads(string source)
    {
        var folder = FileFinder.DownloadsPath;
        var name = Path.GetFileNameWithoutExtension(source);
        var ext = Path.GetExtension(source);
        var target = Path.Combine(folder, name + ext);
        for (var i = 1; File.Exists(target); i++)
            target = Path.Combine(folder, $"{name} ({i}){ext}");
        Directory.CreateDirectory(folder);
        File.Copy(source, target);
        return target;
    }

    public async Task<bool> DownloadFlexFilesAsync(DriverFormViewModel view, Func<IDisposable> showLoading, CancellationToken ct = default)
    {
        var plan = view.PendingFlexDownload;
        if (plan is null) return true;

        var tempFolder = Path.Combine(Path.GetTempPath(), "FinesDesk", "flex-contracts", Guid.NewGuid().ToString("N"));
        try
        {
            var downloaded = new List<string>();
            ContractMatch match;
            using (showLoading())
            {
                // 1. Contract: check every contract of the subscription for this car's plate.
                var contractPath = string.Empty;
                match = ContractMatch.NotFound;
                if (string.IsNullOrWhiteSpace(view.ContractLink))
                {
                    var scanned = new List<ScannedContract>();
                    foreach (var doc in plan.Contracts)
                    {
                        // Each contract in its own folder: two contracts from the same day have the same name.
                        var (path, _) = await flexOffice.DownloadAsync(doc, Path.Combine(tempFolder, scanned.Count.ToString()), ct);
                        scanned.Add(new ScannedContract(doc, path, ContractPageSelector.FindPlates(path)));
                    }

                    var (chosen, how) = FlexOfficeRules.ChooseContract(plan.Plate, plan.Period, plan.FineTime, scanned);
                    match = how;
                    AppLog.Info(DescribeContractChoice(plan, scanned, chosen, how));
                    if (chosen is not null)
                    {
                        // Always a new file: FlexOffice names are generic ("customerContract - <date> - …"), so a
                        // file with the same name in Downloads may be another customer's contract.
                        contractPath = CopyToDownloads(chosen.LocalPath);
                        view.ContractLink = contractPath;
                        downloaded.Add(UiText.ContractFromFlex(chosen.Document.AddedDate.ToString("dd/MM/yyyy"), how));
                    }
                }
                else
                {
                    match = ContractMatch.ByPlate;   // the user chose a contract; don't second-guess it
                }

                // 2. Handover / return forms.
                if (plan.Pickup is not null && string.IsNullOrWhiteSpace(view.PickupLink))
                {
                    view.PickupLink = CopyToDownloads((await flexOffice.DownloadAsync(plan.Pickup, Path.Combine(tempFolder, "pickup"), ct)).Path);
                    downloaded.Add("טופס מסירה");
                }
                if (plan.Return is not null && string.IsNullOrWhiteSpace(view.ReturnLink))
                {
                    view.ReturnLink = CopyToDownloads((await flexOffice.DownloadAsync(plan.Return, Path.Combine(tempFolder, "return"), ct)).Path);
                    downloaded.Add("טופס החזרה");
                }
            }

            view.PendingFlexDownload = null;
            if (downloaded.Count > 0) notifications.Info(UiText.FlexDownloaded(downloaded));

            return match switch
            {
                ContractMatch.NoPlateClosestToHandover => await notifications.ConfirmAsync(
                    UiText.ContractUnconfirmedTitle, UiText.ContractUnconfirmed(Path.GetFileName(view.ContractLink)),
                    UiText.ContinueAnyway, UiText.Cancel),
                ContractMatch.NotFound => await notifications.ConfirmAsync(
                    UiText.ContractNotFoundTitle, UiText.ContractNotFoundForPlate(plan.Plate),
                    UiText.ContinueWithoutContract, UiText.Cancel),
                _ => true,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, "FlexOffice download");
            return await notifications.ConfirmAsync(UiText.FlexDownloadFailedTitle,
                ex is UserFacingException ufe ? ufe.Message : UiText.FlexDownloadFailed,
                UiText.ContinueWithoutFiles, UiText.Cancel);
        }
        finally
        {
            try { if (Directory.Exists(tempFolder)) Directory.Delete(tempFolder, recursive: true); }
            catch (IOException) { /* a file still open; the temp folder is cleaned by Windows eventually */ }
        }
    }

    /// <summary>One log line per decision (dates and plates only), so a wrong pick can be traced.</summary>
    private static string DescribeContractChoice(FlexDownloadPlan plan, IReadOnlyList<ScannedContract> scanned,
        ScannedContract? chosen, ContractMatch how)
    {
        var candidates = string.Join("; ", scanned.Select(s =>
            $"{s.Document.AddedDate:dd/MM/yyyy HH:mm} [{(s.Plates.Count == 0 ? "no plate" : string.Join(",", s.Plates))}]"));
        return $"FlexOffice contract for {plan.Plate} (subscription {plan.SubscriptionId}): handover {plan.Period.Start:dd/MM/yyyy HH:mm}, " +
               $"fine {plan.FineTime?.ToString("dd/MM/yyyy HH:mm") ?? "unknown"}; candidates: {candidates}; " +
               $"chosen: {chosen?.Document.AddedDate.ToString("dd/MM/yyyy HH:mm") ?? "none"} ({how})";
    }

    /// <summary>
    /// For a company (ח.פ.) whose address is incomplete, fills the empty address fields from the
    /// Companies Registrar. Never blocks: a failed lookup only shows a short notice.
    /// </summary>
    public async Task FillCompanyAddressAsync(DriverFormViewModel view, CancellationToken ct = default)
    {
        if (!companyRegistry.IsCompanyNumber(view.DriverId)) return;

        try
        {
            var found = await companyRegistry.FindAsync(view.DriverId, ct);
            if (found is null)
            {
                notifications.Info(UiText.CompanyNotInRegistry);
                return;
            }

            // A company's official address is the registry's: it replaces what the CRM (or an existing
            // Betterway driver) had, as a whole, so the street and city never come from two places.
            // A field the registry leaves empty keeps its value.
            var before = $"{view.Address}|{view.House}|{view.City}|{view.PostalCode}";
            if (!string.IsNullOrWhiteSpace(found.Street)) view.Address = found.Street;
            if (!string.IsNullOrWhiteSpace(found.HouseNumber)) view.House = found.HouseNumber;
            if (!string.IsNullOrWhiteSpace(found.City)) view.City = found.City;
            if (!string.IsNullOrWhiteSpace(found.PostalCode)) view.PostalCode = found.PostalCode;
            AppLog.Info($"Company address from the registry: {(before == $"{view.Address}|{view.House}|{view.City}|{view.PostalCode}" ? "same as before" : "replaced the loaded address")}");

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
    /// <summary>
    /// The Betterway driver with this phone. With several, the one in <paramref name="serviceType"/>'s profile (the
    /// profile the fine came from) is taken without asking; the user picks only when that profile has none, or
    /// more than one.
    /// </summary>
    public async Task<DriverSearchHit?> FindExistingDriverAsync(string? phone, CancellationToken ct = default,
        string? serviceType = null)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;

        var result = await driverSearch.SearchAllProfilesAsync(phone.Trim(), ct);
        ct.ThrowIfCancellationRequested();

        BetterwayProfile? preferred = null;
        try { if (!string.IsNullOrWhiteSpace(serviceType)) preferred = BetterwayProfileResolver.Resolve(serviceType); }
        catch (InvalidOperationException) { }
        var inProfile = preferred is { } p ? result.AllHits.Where(h => h.Profile == p).ToList() : [];

        if (result.AllHits.Count > 1 && inProfile.Count == 1)
        {
            AppLog.Info($"{result.AllHits.Count} drivers found; the one in {preferred} (the fine's profile) was taken.");
            notifications.Info(UiText.DriverFoundIn(inProfile[0].Profile.ToString()));
            return inProfile[0];
        }

        // Several in the fine's own profile: the choice is among those.
        var hits = inProfile.Count > 1 ? inProfile : result.AllHits.ToList();

        switch (hits.Count)
        {
            case 0:
                return null;

            case 1:
                notifications.Info(UiText.DriverFoundIn(string.Join(", ", result.ProfilesWithMatch)));
                return hits[0];

            default:
                var labels = hits
                    .Select(h => $"{h.Profile} — {h.Driver.Name} (ת.ז. {h.Driver.IdNumber})")
                    .ToList();
                var index = await notifications.PickAsync(UiText.PickDriverTitle, labels);
                if (index is null)
                {
                    notifications.Info(UiText.DriverPickCancelled);
                    return null;
                }
                return hits[index.Value];
        }
    }
}
