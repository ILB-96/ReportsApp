using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.BetterwayApi;
using Reports.Services.BetterwayExternal;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Drivers;
using Reports.Services.FlexOffice;
using Reports.Services.Incident;
using Reports.Services.Transfer;
using Reports.Services.UI;
using Reports.Tabs.CreateDriver;
using Reports.Tabs.Transfer;

namespace Reports.Tabs.CreateIncident;

public partial class CreateIncident : Page
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly IIncidentDraftService _incidentDraftService;
    private readonly IIncidentSubmissionService _incidentSubmissionService;
    private readonly INotificationService _notifications;
    private readonly ICaseSourceResolver _sourceResolver;
    private readonly IFlexOfficeClient _flexOffice;
    private readonly DriverLookupFlow _driverLookup;
    private readonly IBetterwayDriverSearch _driverSearch;
    private readonly CreateDriverPage _driverPage;
    private readonly TransferSession _transfer;
    private readonly TransferFlow _transferFlow;
    private readonly CaseDriverResolver _caseDrivers;

    /// <summary>The Betterway fine this case is opened for (null = an ordinary case).</summary>
    private ExternalReport? _transferReport;

    public ChromeSyncStore SyncStore { get; }
    public IReadOnlyList<string> ServiceTypes { get; }
    public CreateIncidentView View { get; } = new();

    public CreateIncident(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        IIncidentDraftService incidentDraftService,
        IIncidentSubmissionService incidentSubmissionService,
        INotificationService notifications,
        ICaseSourceResolver sourceResolver,
        IFlexOfficeClient flexOffice,
        DriverLookupFlow driverLookup,
        IBetterwayDriverSearch driverSearch,
        CreateDriverPage driverPage,
        TransferSession transfer,
        TransferFlow transferFlow,
        CaseDriverResolver caseDrivers)
    {
        InitializeComponent();
        _caseDrivers = caseDrivers;

        _incidentDraftService = incidentDraftService;
        _incidentSubmissionService = incidentSubmissionService;
        _notifications = notifications;
        _sourceResolver = sourceResolver;
        _flexOffice = flexOffice;
        _driverLookup = driverLookup;
        _driverSearch = driverSearch;
        _driverPage = driverPage;
        _transfer = transfer;
        _transferFlow = transferFlow;
        ServiceTypes = brandResolver.ServiceTypes;
        _brandResolver = brandResolver;
        SyncStore = syncStore;

        DataContext = this;
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, 0)) return;

        try
        {
            string? existing;
            using (var scope = Loading.BeginScope(UiText.FetchingCase, UiText.MayTakeSeconds, cancelable: true))
            {
                var ct = scope.Token;
                var request = View.ToDraftRequest();

                // No CRM link: the customer is found in FlexOffice by the car and the fine's time, and the
                // subscription's own CRM link is used. A pasted link always wins.
                (FlexSubscriptionTab Tab, bool FoundByLookup)? foundInFlex = null;
                if (string.IsNullOrWhiteSpace(request.Url))
                {
                    var (tab, foundByLookup, crmLink) = await FindCustomerInFlexOfficeAsync(request.Data, ct);
                    foundInFlex = (tab, foundByLookup);
                    request = new CreateIncidentView.IncidentRequestData { Url = crmLink, Data = request.Data };
                    View.Url = crmLink;
                }

                var draft = await _incidentDraftService.LoadDraftAsync(request, ct);
                ct.ThrowIfCancellationRequested();

                if (draft is null)
                    throw new UserFacingException("לא נמצאו פרטי דוח בטקסט שהודבק. בדוק את הטקסט ונסה שוב.");

                // A case for this fine already exists: stop here (sending checks again).
                existing = await FindExistingCaseQuietlyAsync(request.Url, draft.ReportNumber, ct);
                if (existing is null)
                {
                    View.DropFlexOffice();   // nothing from a previous case's subscription may carry over
                    View.FillFromDraft(draft);
                    View.RememberFetch(request.Url, _brandResolver.ServiceTypeFromUrl(request.Url));
                    View.CustomerName = await _incidentDraftService.GetCustomerNameAsync(request.Url, View.AccountId, ct);
                    if (foundInFlex is { } found)
                        ApplySubscription(found.Tab, found.FoundByLookup);
                    else
                        await ApplySourceAsync(ct);
                    GoTo(1);
                }
            }

            if (existing is not null)
                await CaseAlreadyExistsAsync(existing);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.FetchFailed);
        }
    }

    /// <summary>The existing case's link, or null; a failed check doesn't block fetching.</summary>
    private async Task<string?> FindExistingCaseQuietlyAsync(string crmUrl, string? reportNumber, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reportNumber)) return null;
        try
        {
            return await _incidentSubmissionService.FindExistingCaseAsync(crmUrl, reportNumber, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, "Existing-case check on fetch");
            return null;
        }
    }

    /// <summary>
    /// Opens a case for a Betterway fine (transfer queue): the fine's details stand in for the pasted text.
    /// The user leaves the CRM link empty to find the customer in FlexOffice, or pastes it, then fetches.
    /// </summary>
    public void ShowReport(ExternalReport report)
    {
        View.Clear();
        View.Data = TransferSession.FineText(report);
        View.TransferText = $"הסבה {_transfer.Position}: {TransferSession.Describe(report)}";
        _transferReport = report;
        GoTo(0);
    }

    private bool InTransfer => _transferReport is not null && ReferenceEquals(_transfer.Current, _transferReport);

    private async void SkipTransfer_Click(object sender, RoutedEventArgs e)
    {
        if (!InTransfer) return;
        EndTransferMode();
        await _transferFlow.SkipAsync();
    }

    private void EndTransferMode()
    {
        _transferReport = null;
        View.TransferText = string.Empty;
    }

    /// <summary>
    /// Only the fine text was given: finds the subscription in which this car was with a customer at the
    /// fine's time and returns its CRM account link. Throws a Hebrew message when that isn't possible.
    /// </summary>
    private async Task<(FlexSubscriptionTab Tab, bool FoundByLookup, string CrmLink)> FindCustomerInFlexOfficeAsync(
        string data, CancellationToken ct)
    {
        var fine = _incidentDraftService.ParseFine(data);
        if (string.IsNullOrWhiteSpace(fine.VehiclePlateNumber))
            throw new UserFacingException("לא נמצאו פרטי דוח בטקסט שהודבק. בדוק את הטקסט ונסה שוב.");

        var decision = await _sourceResolver.ResolveAsync(null, fine.VehiclePlateNumber, FineTimeInIsrael(fine.ExecutionDate), ct);
        var tab = await ChooseSubscriptionAsync(decision);
        if (tab is null)
            throw new UserFacingException(decision.LookupProblem ?? UiText.NoFlexSubscriptionForFine);

        var subscription = await _flexOffice.GetSubscriptionAsync(tab.SubscriptionId, ct);
        if (!Uri.TryCreate(subscription.CrmAccountLink, UriKind.Absolute, out var link) ||
            !link.Host.EndsWith(".crm4.dynamics.com", StringComparison.OrdinalIgnoreCase))
            throw new UserFacingException(UiText.FlexSubscriptionHasNoCrmLink);

        AppLog.Info($"Case customer from FlexOffice subscription {CaseSource.ShortId(tab)} (by lookup: {decision.FoundByLookup}).");
        return (tab, decision.FoundByLookup, link.ToString());
    }

    /// <summary>FlexOffice or back office? Fills the subscription fields when it's a FlexOffice case.</summary>
    private async Task ApplySourceAsync(CancellationToken ct)
    {
        var decision = await _sourceResolver.ResolveAsync(View.ReservationNumber, View.CarLicense, FineTimeInIsrael(View.ExecutionDate), ct);
        var subscription = await ChooseSubscriptionAsync(decision);

        if (subscription is not null)
            ApplySubscription(subscription, decision.FoundByLookup);
        else if (decision.LookupProblem is { } problem)
            _notifications.Info(problem);
        else if (decision.Source.Kind == CaseSourceKind.None && decision.UnmatchedFlexTabs > 0)
            _notifications.Info(UiText.FlexTabsNotMatched);
    }

    /// <summary>The decided subscription, or the one the user picks when there are several (null if none).</summary>
    private async Task<FlexSubscriptionTab?> ChooseSubscriptionAsync(CaseSourceDecision decision)
    {
        if (decision.Candidates.Count == 0) return decision.Source.Subscription;

        var labels = decision.Candidates.Select(UiText.FlexSubscriptionChoice).ToList();
        var picked = await _notifications.PickAsync(
            decision.FoundByLookup ? UiText.PickFlexLookupTitle : UiText.PickFlexSubscriptionTitle, labels);
        return picked is int i ? decision.Candidates[i] : null;
    }

    private void ApplySubscription(FlexSubscriptionTab subscription, bool foundByLookup)
    {
        var filled = View.ApplyFlexOffice(subscription);
        if (foundByLookup) _notifications.Info(UiText.FlexFoundByLookup(CaseSource.ShortId(subscription)));
        _notifications.Info(UiText.FlexOfficeApplied(CaseSource.ShortId(subscription), filled));
        if (subscription.IsColmobil is null)
            _notifications.Info(UiText.FlexHeaderUnknown);
    }

    /// <summary>The fine's time (stored as UTC "…Z") in Israel time, as FlexOffice keeps it.</summary>
    private static DateTime? FineTimeInIsrael(string executionDateUtc) =>
        DateTime.TryParse(executionDateUtc, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var utc)
            ? FlexOfficeRules.UtcToIsrael(utc)
            : null;

    /// <summary>
    /// For a FlexOffice case: warns (and lets the user still send) when the fine's date is outside the
    /// period the car was with the customer. A FlexOffice problem never blocks sending.
    /// </summary>
    private async Task<bool> ConfirmFineInFlexPeriodAsync()
    {
        if (View.Source is not { Kind: CaseSourceKind.FlexOffice, Subscription: { } subscription }) return true;
        if (FineTimeInIsrael(View.ExecutionDate) is not { } fineTime) return true;

        VehiclePeriod? period;
        try
        {
            using (Loading.BeginScope(UiText.CheckingFlexPeriod, UiText.MayTakeSeconds))
            {
                var audit = await _flexOffice.GetAuditAsync(subscription.SubscriptionId);
                period = FlexOfficeRules.PeriodFor(View.CarLicense, audit, fineTime);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "FlexOffice period check");
            return true;
        }

        if (period is null || period.Contains(fineTime)) return true;

        var end = period.End is { } e ? FlexOfficeRules.FormatForForm(e) : UiText.StillWithCustomer;
        return await _notifications.ConfirmAsync(UiText.FineOutsidePeriodTitle,
            UiText.FineOutsideContract(FlexOfficeRules.FormatForForm(fineTime), FlexOfficeRules.FormatForForm(period.Start), end),
            UiText.SendAnyway, UiText.Cancel);
    }

    private void DismissFlexOffice_Click(object sender, RoutedEventArgs e)
    {
        View.DropFlexOffice();
        _notifications.Info(UiText.FlexOfficeDismissed);
    }

    private async void SendFinal_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, 1)) return;

        if (!await ConfirmFineInFlexPeriodAsync()) return;

        try
        {
            var request = View.ToSubmitRequest();
            CaseSubmitResult? result = null;
            string? existing;
            // Never a second case for the same fine.
            using (Loading.BeginScope(UiText.CreatingCase, UiText.MayTakeSeconds))
                existing = await _incidentSubmissionService.FindExistingCaseAsync(request.Url, View.ReportNumber);

            CaseDriver? driver = null;
            if (existing is null)
            {
                var (proceed, chosen) = await ChooseCaseDriverAsync(request.Url);
                if (!proceed) return;
                driver = chosen;
            }

            using (Loading.BeginScope(UiText.CreatingCase, UiText.MayTakeSeconds))
            {
                if (existing is null)
                {
                    var email = View.SendEmail
                        ? new Services.Email.FineEmailData(
                            FullName: View.CustomerName,
                            Fine: View.ReportNumber,
                            Car: View.CarLicense,
                            When: FineTimeInIsrael(View.ExecutionDate) ?? DateTime.Now,
                            Reservation: string.IsNullOrWhiteSpace(View.ReservationNumber) ? "ליסינג" : View.ReservationNumber.Trim(),
                            Address: View.ReportAddress,
                            Municipality: View.Municipality,
                            Reason: View.ReportReason,
                            Amount: View.CostValue)
                        : null;
                    result = await _incidentSubmissionService.SubmitAsync(View.ToSubmission(), request, email,
                        leasing: View.ServiceType is "colmobil" or "lease", driver: driver);
                }
            }

            if (existing is not null)
            {
                await CaseAlreadyExistsAsync(existing);
                return;
            }
            if (result is null) throw new InvalidOperationException("CRM did not return the new case's id.");

            var inTransfer = InTransfer;
            var hasReservation = !string.IsNullOrWhiteSpace(View.ReservationNumber);
            View.Clear();
            EndTransferMode();
            FocusHelper.FocusFirstInputLater(this);
            var opened = result.CaseUrl;
            _notifications.Success(result.EmailNote.Length == 0 ? UiText.CaseCreated : $"{UiText.CaseCreated} מייל: {result.EmailNote}.",
                new NotificationAction("פתח קייס", () => OpenInBrowser(opened)));
            if (result.EmailNote.StartsWith("לא נשלח", StringComparison.Ordinal))
                _notifications.Warning($"הקייס נוצר, אבל המייל {result.EmailNote}");

            // A Betterway transfer continues to Create Customer / Driver from the customer's record;
            // an ordinary case may prepare a driver.
            if (inTransfer) await _transferFlow.CaseCreatedAsync(result.CustomerUrl, result.CaseUrl, fromReservation: hasReservation);
            else await PrepareDriverAsync(result.CaseUrl);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.SubmitFailed);
        }
    }

    /// <summary>
    /// The responsible driver for a car-sharing case (not FlexOffice): the account's only driver, or the reservation's
    /// driver; with several and no match, the user picks. False when the user closed the picker (nothing is sent).
    /// </summary>
    private async Task<(bool Proceed, CaseDriver? Driver)> ChooseCaseDriverAsync(string crmUrl)
    {
        if (View.ServiceType is "colmobil" or "lease" || string.IsNullOrWhiteSpace(View.AccountId)) return (true, null);

        CaseDriverChoice choice;
        try
        {
            using (Loading.BeginScope("מחפש את הנהג ב-CRM...", UiText.MayTakeSeconds))
                choice = await _caseDrivers.ResolveAsync(crmUrl, View.AccountId, View.ReservationNumber);
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Finding the case driver");
            _notifications.Warning("לא ניתן לבדוק את הנהגים ב-CRM. הקייס ייפתח בלי נהג.");
            return (true, null);
        }

        if (choice.Chosen is not null || choice.Drivers.Count == 0) return (true, choice.Chosen);

        var labels = choice.Drivers.Select(d => d.Label).Append("בלי נהג").ToList();
        var picked = await _notifications.PickAsync("לא ברור מי הנהג בהזמנה. בחר נהג לקייס", labels);
        if (picked is not { } index) return (false, null);
        return (true, index < choice.Drivers.Count ? choice.Drivers[index] : null);
    }

    /// <summary>
    /// After the case: when no Betterway driver has the customer's phone, opens Create Driver filled from the
    /// new case (for review; nothing is created). The case already exists, so a problem here is only a warning.
    /// </summary>
    private async Task PrepareDriverAsync(string caseUrl)
    {
        CreateDriverDraft draft;
        Services.Reservation.ReservationReceipt? reservation;
        try
        {
            using (Loading.BeginScope(UiText.CheckingDriverInBetterway, UiText.MayTakeSeconds))
            {
                (draft, reservation) = await _driverLookup.LoadDraftAsync(new CreateDriverRequest { Url = caseUrl });

                if (!string.IsNullOrWhiteSpace(draft.Phone))
                {
                    var existing = await _driverSearch.SearchAllProfilesAsync(draft.Phone.Trim());
                    if (existing.AllHits.Count > 0)
                    {
                        _notifications.Info(UiText.DriverAlreadyInBetterway(string.Join(", ", existing.ProfilesWithMatch)));
                        return;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Preparing the driver after the case");
            _notifications.Warning(UiText.DriverPrepFailed);
            return;
        }

        (Application.Current.MainWindow as MainWindow)?.NavigateTo(typeof(DriverCustomerPage));
        App.Services.GetRequiredService<DriverCustomerPage>().ShowDriver();
        await _driverPage.LoadFromCaseAsync(caseUrl, draft, reservation);
        _notifications.Info(UiText.DriverFormReady);
    }

    /// <summary>
    /// The fine already has a case: in a transfer queue it is logged and the queue moves on; otherwise the user
    /// may open the existing case.
    /// </summary>
    private async Task CaseAlreadyExistsAsync(string caseUrl)
    {
        if (InTransfer)
        {
            View.Clear();
            EndTransferMode();
            _notifications.Info("כבר קיים קייס לדוח הזה. הדוח נרשם בלשונית מעקב, ממשיכים לדוח הבא.");
            await _transferFlow.CaseExistsAsync(caseUrl);
            return;
        }

        if (await _notifications.ConfirmAsync("קייס קיים", "כבר קיים ב-CRM קייס עם מספר הדוח הזה. קייס נוסף לא נפתח.",
                "פתח את הקייס הקיים", UiText.Cancel))
            OpenInBrowser(caseUrl);
    }

    private void OpenInBrowser(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { _notifications.Error(ex, "לא ניתן לפתוח את הקישור."); }
    }

    private void PreviousPage_Click(object sender, RoutedEventArgs e) => GoTo(0);

    private void GoTo(int step)
    {
        View.GoToStep(step);
        FocusHelper.FocusFirstInputLater(this);
    }
}
