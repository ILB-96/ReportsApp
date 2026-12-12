using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Reports.Resources;
using Reports.Services.BetterwayApi;
using Reports.Services.BetterwayExternal;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Drivers;
using Reports.Services.FlexOffice;
using Reports.Services.Reservation;
using Reports.Services.Transfer;
using Reports.Services.UI;
using Reports.Tabs.Transfer;
using Reports.ViewModels;

namespace Reports.Tabs.CreateDriver;

public partial class CreateDriverPage : Page
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly DriverLookupFlow _lookup;
    private readonly IDriverSubmissionService _driverSubmissionService;
    private readonly IBetterwayClientSearch _betterwayClientSearch;
    private readonly INotificationService _notifications;
    private readonly FlexCustomerFinder _finder;
    private readonly TransferSession _session;
    private readonly TransferFlow _flow;
    private readonly IBetterwayDriverTransfer _driverTransfer;
    private bool _isFetching;
    private bool _isPreparing;

    /// <summary>The Betterway fine this driver is created for (a queue from the Transfer page), or null.</summary>
    private ExternalReport? _report;

    public ChromeSyncStore SyncStore { get; }
    public IReadOnlyList<string> ServiceTypes { get; }
    public CreateDriverView View { get; } = new();

    public CreateDriverPage(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        DriverLookupFlow lookup,
        IDriverSubmissionService driverSubmissionService,
        IBetterwayClientSearch betterwayClientSearch,
        INotificationService notifications,
        FlexCustomerFinder finder,
        TransferSession session,
        TransferFlow flow,
        IBetterwayDriverTransfer driverTransfer)
    {
        InitializeComponent();

        _brandResolver = brandResolver;
        _lookup = lookup;
        _driverSubmissionService = driverSubmissionService;
        _betterwayClientSearch = betterwayClientSearch;
        _notifications = notifications;
        _finder = finder;
        _session = session;
        _flow = flow;
        _driverTransfer = driverTransfer;

        ServiceTypes = _brandResolver.ServiceTypes;
        SyncStore = syncStore;

        DataContext = this;
    }

    /// <summary>
    /// Fetches the CRM draft. Also used by the search button next to ת.ז.: when an ID was typed,
    /// the Betterway phone lookup is skipped and that ID is kept.
    /// </summary>
    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (_isFetching) return;
        // A fine from the Transfer page with no link: the customer is found in FlexOffice (car + fine time).
        if (_report is not null && View.CurrentStep == DriverFormViewModel.UrlStep && View.Url.Trim().Length == 0)
        {
            await FetchAsync(new CreateDriverRequest { Url = "" }, manualDriverId: "", preloaded: null);
            return;
        }
        // The search button on the driver step re-fetches the case already loaded, even if the
        // link field has since changed or emptied; from step 1 the link field is used and checked.
        var refetchLoadedCase = View.CurrentStep == DriverFormViewModel.DriverStep && View.FetchedUrl.Length > 0;
        if (!refetchLoadedCase && !FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.UrlStep)) return;

        var request = refetchLoadedCase ? View.ToDraftRequest(View.FetchedUrl) : View.ToDraftRequest();
        // Only the search button on the driver step re-fetches by a typed ID; a fresh fetch from
        // step 1 must not reuse the previous run's ID.
        var manualDriverId = View.CurrentStep == DriverFormViewModel.DriverStep ? View.DriverId.Trim() : "";
        await FetchAsync(request, manualDriverId, preloaded: null);
    }

    /// <summary>
    /// Called by the case page right after it created a case whose driver isn't in Betterway yet:
    /// fills the form from that case (the draft it already loaded) and stops on the driver step for review.
    /// </summary>
    public Task LoadFromCaseAsync(string caseUrl, CreateDriverDraft draft, ReservationReceipt? reservation)
    {
        _report = null;
        ShowServiceFromFine(false);
        View.TransferText = string.Empty;
        View.ClearFields();
        View.Url = caseUrl;
        GoTo(DriverFormViewModel.UrlStep);
        return FetchAsync(View.ToDraftRequest(), manualDriverId: "", preloaded: (draft, reservation));
    }

    /// <summary>True while a fine from the transfer page is open here.</summary>
    public bool HoldsFine => _report is not null;

    /// <summary>The details loaded on Create Customer continue here (the switch on "נהג / לקוח").</summary>
    public void TakeOver(DriverFormViewModel from)
    {
        View.ClearFields();
        View.CopyFrom(from);
        DocumentList.ItemsSource = null;
        Preview.Clear();
    }

    /// <summary>
    /// A fine from the Transfer page (website source): the driver is created for it. With a CRM link (the case
    /// just created) the details load right away; without, the user pastes a link or leaves it empty to search
    /// FlexOffice by the car and the fine's time.
    /// </summary>
    public Task ShowReportAsync(ExternalReport report, string? crmLink)
    {
        _report = report;
        ShowServiceFromFine(true);
        View.ClearFields();
        View.Url = crmLink ?? string.Empty;
        View.TransferText = $"הסבה לנהג{(_session.IsActive ? $" {_session.Position}" : "")}: {TransferSession.Describe(report)}";
        Preview.Clear();
        GoTo(DriverFormViewModel.UrlStep);
        return string.IsNullOrWhiteSpace(crmLink)
            ? Task.CompletedTask
            : FetchAsync(new CreateDriverRequest { Url = View.Url.Trim() }, manualDriverId: "", preloaded: null);
    }

    private async Task FetchAsync(CreateDriverRequest request, string manualDriverId,
        (CreateDriverDraft Draft, ReservationReceipt? Reservation)? preloaded)
    {
        if (_isFetching) return;
        _isFetching = true;
        FineContract? settled = null;
        try
        {
            using var scope = Loading.BeginScope(UiText.FetchingDriver, UiText.MayTakeSeconds, cancelable: true);
            var ct = scope.Token;

            // A fine with no link: the customer who had the car at the fine's time, from FlexOffice.
            FlexSubscriptionTab? subscription = null;
            if (_report is { } fine && request.Url.Length == 0 && preloaded is null)
            {
                string link;
                (subscription, link) = await _finder.FindAsync(Digits(fine.PlateNumber), fine.DateTaken, ct);
                View.Url = link;
                request = new CreateDriverRequest { Url = link };
            }

            var (draft, reservation) = preloaded ?? await _lookup.LoadDraftAsync(request, ct);

            View.ClearFields(keepUrl: true);
            View.FillFromReservation(reservation);
            View.FillFromDraft(draft);
            View.RememberFetch(request.Url, _brandResolver.ServiceTypeFromUrl(request.Url));

            // The fine is Betterway's: its car, number and time (the time decides the contract period), and the
            // service is the profile it came from.
            if (_report is { } report)
            {
                View.ServiceType = report.ServiceType;
                if (string.IsNullOrWhiteSpace(View.CarLicense)) View.CarLicense = FormatPlate(report.PlateNumber);
                View.ReportNumber = report.ReportNumber ?? View.ReportNumber;
                View.ReportEndDate = report.DateText;
            }

            if (manualDriverId.Length > 0)
            {
                View.DriverId = manualDriverId;
            }
            else
            {
                var hit = await _lookup.FindExistingDriverAsync(draft.Phone, ct, serviceType: View.ServiceType);
                if (hit is not null) View.FillFromDriver(hit.Driver);
            }

            if (!string.IsNullOrWhiteSpace(View.DriverId))
            {
                var clients = await _betterwayClientSearch.SearchAllProfilesAsync(View.DriverId, ct);
                if (clients.AllHits.Count >= 1)
                    _notifications.Info($"נמצא לקוח קיים ב: {string.Join(", ", clients.ProfilesWithMatch)}.");
            }

            // A website fine in the queue may already have a driver contract: nothing to create then.
            if (InQueue && _report is { Source: ReportSource.Web } webFine)
            {
                var contract = await _driverTransfer.CheckContractAsync(webFine, View.DriverId, ct);
                if (contract.State is FineContractState.SameDriver or FineContractState.OtherDriver) settled = contract;
                else if (contract.State == FineContractState.Unknown)
                    _notifications.Warning($"{contract.Note}. בדוק את הדוח ב-Betterway לפני יצירת הנהג.");
            }

            if (settled is null)
            {
                await _lookup.FillCompanyAddressAsync(View, ct);
                await _lookup.ApplySourceAsync(View, ct, planDownloads: true, knownSubscription: subscription);
                ct.ThrowIfCancellationRequested();
                GoTo(DriverFormViewModel.DriverStep);
            }
        }
        catch (Exception ex)
        {
            settled = null;
            _notifications.Error(ex, UiText.FetchFailed);
        }
        finally
        {
            _isFetching = false;
        }

        if (settled is not null) await SettleExistingContractAsync(settled);
    }

    /// <summary>Rental step → documents: everything the driver will get is built and shown, nothing is sent.</summary>
    private async void ToDocumentsPanel_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateBeforeDocuments()) return;
        GoTo(DriverFormViewModel.DocumentsStep);
        await PrepareAsync();
    }

    private async void Prepare_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateBeforeDocuments()) return;
        await PrepareAsync();
    }

    private bool ValidateBeforeDocuments()
    {
        if (!View.ValidateStep(DriverFormViewModel.DriverStep))
        {
            View.GoToStep(DriverFormViewModel.DriverStep);
            FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.DriverStep);
            _notifications.Warning(UiText.FixFieldsFirst);
            return false;
        }
        if (!View.ValidateStep(DriverFormViewModel.ReservationStep))
        {
            View.GoToStep(DriverFormViewModel.ReservationStep);
            FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.ReservationStep);
            return false;
        }
        return true;
    }

    /// <summary>Downloads what FlexOffice still holds, then builds the documents in a staging folder.</summary>
    private async Task PrepareAsync()
    {
        if (_isPreparing) return;
        _isPreparing = true;
        try
        {
            Preview.Clear();
            if (!await _lookup.DownloadFlexFilesAsync(View, () => Loading.BeginScope(UiText.DownloadingFlexFiles, UiText.MayTakeSeconds)))
                return;

            var brand = View.BrandForSubmit(() => _brandResolver.ServiceTypeFromUrl(View.Url));
            var submission = View.ToSubmission(brand);
            var reservation = View.ToReservation(brand);
            PreparedDriverDocuments prepared;
            using (Loading.BeginScope("מכין את המסמכים...", UiText.MayTakeSeconds))
                prepared = await _driverSubmissionService.PrepareDocumentsAsync(submission, reservation);

            View.SetDocuments(prepared, CreateDriverView.Fingerprint(submission, reservation));
            var items = new ListCollectionView(prepared.Items.ToList());
            items.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PreparedDocument.Group)));
            DocumentList.ItemsSource = items;
            DocumentList.SelectedItem = prepared.Items.FirstOrDefault(i => i.IsReady) ?? prepared.Items.FirstOrDefault();
        }
        catch (OperationCanceledException)
        {
            _notifications.Info("הכנת המסמכים בוטלה.");
        }
        catch (UserFacingException ex)
        {
            await _notifications.AlertAsync("המסמכים לא הוכנו", ex.Message);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "הכנת המסמכים נכשלה.");
        }
        finally
        {
            _isPreparing = false;
        }
    }

    private async void DocumentList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DocumentList.SelectedItem is not PreparedDocument doc)
        {
            Preview.Clear();
            return;
        }
        if (!doc.IsReady)
        {
            Preview.Clear($"{doc.Label}: {doc.Note}");
            return;
        }
        await Preview.ShowAsync(doc.FilePath, doc.StartPage, doc.PageCount);
    }

    private void BackToReservation_Click(object sender, RoutedEventArgs e) => GoTo(DriverFormViewModel.ReservationStep);

    /// <summary>Creates the driver with the documents shown (prepared again first if the details changed since).</summary>
    private async void SendData_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateBeforeDocuments()) return;

        try
        {
            var brand = View.BrandForSubmit(() => _brandResolver.ServiceTypeFromUrl(View.Url));
            var submission = View.ToSubmission(brand);
            var reservation = View.ToReservation(brand);
            if (View.Documents is not { } prepared || !View.DocumentsMatch(CreateDriverView.Fingerprint(submission, reservation)))
            {
                _notifications.Warning("הפרטים השתנו מאז שהמסמכים הוכנו. המסמכים מוכנים מחדש: בדוק אותם ולחץ שוב \"צור נהג\".");
                GoTo(DriverFormViewModel.DocumentsStep);
                await PrepareAsync();
                return;
            }

            DriverSubmissionResult result;
            using (Loading.BeginScope(UiText.CreatingDriver, UiText.MayTakeSeconds))
                result = await _driverSubmissionService.SubmitPreparedAsync(submission, reservation, prepared);

            if (!DriverResultMessages.IsSuccess(result))
            {
                // Betterway refused: keep everything as it is so the user can fix and send again.
                await _notifications.AlertAsync(UiText.DriverNotCreatedTitle, DriverResultMessages.RejectionMessage(result));
                return;
            }

            DriverResultMessages.Report(_notifications, result,
                _report is { } fine ? $"{UiText.DriverCreated} דוח {fine.ReportNumber} ({fine.AccountName})." : UiText.DriverCreated);
            var inQueue = InQueue;
            var report = _report;

            // The driver now has a contract covering the fine: the transfer goes to the driver (not the customer).
            var driverLog = "נוצר נהג";
            if (report is { Source: ReportSource.Web })
            {
                (bool Sent, string Note) transfer;
                using (Loading.BeginScope("שולח הסבה לנהג ב-Betterway", UiText.MayTakeSeconds))
                    transfer = await _driverTransfer.SendToDriverAsync(report);
                if (transfer.Sent) _notifications.Success($"נשלחה הסבה לנהג לדוח {report.ReportNumber}.");
                else _notifications.Warning($"ההסבה לנהג לדוח {report.ReportNumber} {transfer.Note}. שלח אותה מ-Betterway.");
                driverLog = $"נוצר נהג, {transfer.Note}";
            }

            Reset();
            if (inQueue) await _flow.TransferredAsync(driverLog);
        }
        catch (UserFacingException ex)
        {
            // A known reason (dates outside the car's contract, a missing field, …): popup, stay on this step.
            AppLog.Info($"Driver not created: {ex.Message}");
            await _notifications.AlertAsync(UiText.DriverNotCreatedTitle, ex.Message);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.SubmitFailed);
        }
    }

    private bool InQueue => _report is not null && ReferenceEquals(_session.Current, _report);

    /// <summary>
    /// The fine already has a driver contract. The same driver: no driver to create, the transfer to the driver
    /// is sent. Another driver: creating a contract would always fail, so the fine is skipped and logged.
    /// </summary>
    private async Task SettleExistingContractAsync(FineContract contract)
    {
        if (_report is not { } report || !InQueue) return;
        if (contract.State == FineContractState.SameDriver)
        {
            (bool Sent, string Note) transfer;
            using (Loading.BeginScope("לדוח כבר יש חוזה של הנהג: שולח הסבה לנהג", UiText.MayTakeSeconds))
                transfer = await _driverTransfer.SendToDriverAsync(report);
            AppLog.Info($"Report {report.Id}: same driver's contract exists; transfer {(transfer.Sent ? "sent" : "not sent")}.");
            if (transfer.Sent) _notifications.Success($"לדוח {report.ReportNumber} כבר יש חוזה של הנהג: נשלחה הסבה לנהג.");
            else _notifications.Warning($"לדוח {report.ReportNumber} כבר יש חוזה של הנהג, אבל ההסבה {transfer.Note}.");
            Reset();
            await _flow.TransferredAsync($"חוזה קיים לאותו נהג, {transfer.Note}");
            return;
        }

        AppLog.Info($"Report {report.Id}: another driver's contract covers the fine, skipped.");
        _notifications.Warning($"לדוח {report.ReportNumber} כבר יש חוזה של נהג אחר: הנהג לא נוצר, הדוח דולג (רשום במעקב).");
        Reset();
        await _flow.DriverSkippedAsync("דולג: חוזה של נהג אחר",
            contract.DriverName.Length > 0 ? $"לדוח כבר יש חוזה נהג של {contract.DriverName}" : "לדוח כבר יש חוזה של נהג אחר");
    }

    private async void Skip_Click(object sender, RoutedEventArgs e)
    {
        var inQueue = _report is not null && ReferenceEquals(_session.Current, _report);
        Reset();
        if (inQueue) await _flow.SkipAsync();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        Reset();
        _flow.Stop();
    }

    /// <summary>A fine fixes the service (its Betterway profile): shown read-only instead of the picker.</summary>
    private void ShowServiceFromFine(bool fromFine)
    {
        ServiceBox.Visibility = fromFine ? Visibility.Collapsed : Visibility.Visible;
        ServiceFromFine.Visibility = fromFine ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Reset()
    {
        _report = null;
        ShowServiceFromFine(false);
        View.ClearFields();
        View.TransferText = string.Empty;
        DocumentList.ItemsSource = null;
        Preview.Clear();
        GoTo(DriverFormViewModel.UrlStep);
    }

    private static string Digits(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());

    private static string FormatPlate(string? plate)
    {
        var d = Digits(plate);
        return d.Length switch
        {
            8 => $"{d[..3]}-{d[3..5]}-{d[5..]}",
            7 => $"{d[..2]}-{d[2..5]}-{d[5..]}",
            _ => d,
        };
    }

    private void OpenCrm_Click(object sender, RoutedEventArgs e) => OpenInBrowser(View.CrmCustomerUrl);

    private void OpenFlex_Click(object sender, RoutedEventArgs e) => OpenInBrowser(View.FlexDealUrl);

    private void OpenInBrowser(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { _notifications.Error(ex, "לא ניתן לפתוח את הקישור."); }
    }

    private void PasteCustomerImage_Click(object sender, RoutedEventArgs e) =>
        Reports.Behaviors.ImagePaste.PasteInto(CustomerLinkBox);

    private void ToInputPanel_Click(object sender, RoutedEventArgs e) => GoTo(DriverFormViewModel.UrlStep);

    private void ToDataPanel_Click(object sender, RoutedEventArgs e) => GoTo(DriverFormViewModel.DriverStep);

    private void ToReservationPanel_Click(object sender, RoutedEventArgs e)
    {
        if (FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.DriverStep))
            GoTo(DriverFormViewModel.ReservationStep);
    }

    private void GoTo(int step)
    {
        View.GoToStep(step);
        FocusHelper.FocusFirstInputLater(this);
    }
}
