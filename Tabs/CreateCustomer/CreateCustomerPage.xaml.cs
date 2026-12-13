using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.BetterwayExternal;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Drivers;
using Reports.Services.FlexOffice;
using Reports.Services.Transfer;
using Reports.Services.UI;
using Reports.Tabs.Transfer;
using Reports.ViewModels;

namespace Reports.Tabs.CreateCustomer;

/// <summary>
/// Create Customer: the customer of a Betterway fine is loaded from the CRM (case or account link, or found in
/// FlexOffice by the car and the fine's time), reviewed, and the fine is transferred (הסבה) through
/// Betterway's external API with the customer's documents.
/// </summary>
public partial class CreateCustomerPage : Page
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly DriverLookupFlow _lookup;
    private readonly FlexCustomerFinder _finder;
    private readonly ITransferSubmissionService _transferService;
    private readonly TransferSession _session;
    private readonly TransferFlow _flow;
    private readonly INotificationService _notifications;
    private ExternalReport? _report;
    private bool _isFetching;

    public ChromeSyncStore SyncStore { get; }
    public CreateCustomerView View { get; } = new();

    public CreateCustomerPage(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        DriverLookupFlow lookup,
        FlexCustomerFinder finder,
        ITransferSubmissionService transferService,
        TransferSession session,
        TransferFlow flow,
        INotificationService notifications)
    {
        InitializeComponent();

        _brandResolver = brandResolver;
        _lookup = lookup;
        _finder = finder;
        _transferService = transferService;
        _session = session;
        _flow = flow;
        _notifications = notifications;
        SyncStore = syncStore;

        DataContext = this;
    }

    /// <summary>True while a fine from the transfer page is open here.</summary>
    public bool HoldsFine => _report is not null;

    /// <summary>The details loaded on Create Driver continue here (the switch on "נהג / לקוח").</summary>
    public void TakeOver(DriverFormViewModel from)
    {
        View.ClearFields();
        View.CopyFrom(from);
        if (!string.IsNullOrWhiteSpace(View.AccountFullName)) View.GuessCustomer();
    }

    /// <summary>
    /// Opens a fine. With a CRM link (e.g. the case just created) the customer is loaded right away; without,
    /// the user pastes a link or leaves it empty to search FlexOffice.
    /// </summary>
    public Task ShowReportAsync(ExternalReport report, string? crmLink)
    {
        _report = report;
        View.ClearFields();
        View.Url = crmLink ?? string.Empty;
        View.TransferText = $"הסבה{(_session.IsActive ? $" {_session.Position}" : "")}: {TransferSession.Describe(report)}";
        GoTo(DriverFormViewModel.UrlStep);
        return string.IsNullOrWhiteSpace(crmLink) ? Task.CompletedTask : FetchAsync();
    }

    private async void Fetch_Click(object sender, RoutedEventArgs e) => await FetchAsync();

    private async Task FetchAsync()
    {
        if (_isFetching) return;
        if (_report is not { } report)
        {
            _notifications.Warning("אין דוח פתוח. בחר דוח בדף ההסבה.");
            return;
        }

        _isFetching = true;
        try
        {
            using var scope = Loading.BeginScope(UiText.FetchingDriver, UiText.MayTakeSeconds, cancelable: true);
            var ct = scope.Token;

            // No link: the customer who had the car at the fine's time, from FlexOffice.
            var link = View.Url.Trim();
            FlexSubscriptionTab? subscription = null;
            if (link.Length == 0)
            {
                (subscription, link) = await _finder.FindAsync(Digits(report.PlateNumber), report.DateTaken, ct);
                View.Url = link;
            }

            var (draft, reservation) = await _lookup.LoadDraftAsync(new CreateDriverRequest { Url = link }, ct);

            View.ClearFields(keepUrl: true);
            View.FillFromReservation(reservation);
            View.FillFromDraft(draft);
            View.RememberFetch(link, _brandResolver.ServiceTypeFromUrl(link));

            // The fine is Betterway's: its car, number and time (the time decides the period and the rental).
            if (string.IsNullOrWhiteSpace(View.CarLicense)) View.CarLicense = FormatPlate(report.PlateNumber);
            View.ReportNumber = report.ReportNumber ?? View.ReportNumber;
            View.ReportEndDate = report.DateText;

            await _lookup.FillCompanyAddressAsync(View, ct);
            await _lookup.ApplySourceAsync(View, ct, planDownloads: true, knownSubscription: subscription);
            View.GuessCustomer();
            ct.ThrowIfCancellationRequested();
            GoTo(DriverFormViewModel.DriverStep);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.FetchFailed);
        }
        finally
        {
            _isFetching = false;
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_report is not { } report)
        {
            _notifications.Warning("אין דוח פתוח. בחר דוח בדף ההסבה.");
            return;
        }
        if (!View.ValidateStep(DriverFormViewModel.DriverStep))
        {
            View.GoToStep(DriverFormViewModel.DriverStep);
            FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.DriverStep);
            _notifications.Warning(UiText.FixFieldsFirst);
            return;
        }
        if (!FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.ReservationStep)) return;

        try
        {
            var (start, _) = View.RentalFor(report.DateTaken);
            if (report.DateTaken < start)
                throw new UserFacingException($"זמן הדוח ({report.DateText}) לפני תחילת השכירות ({start:dd/MM/yyyy HH:mm}). בדוק את הלקוח או את התאריכים.");

            if (!await _lookup.DownloadFlexFilesAsync(View, () => Loading.BeginScope(UiText.DownloadingFlexFiles, UiText.MayTakeSeconds)))
                return;

            TransferResult result;
            using (Loading.BeginScope("מסב את הדוח ב-Betterway...", UiText.MayTakeSeconds))
            {
                var brand = View.BrandForSubmit(() => _brandResolver.ServiceTypeFromUrl(View.Url));
                result = await _transferService.SubmitAsync(View.ToTransfer(report, brand));
            }

            if (!result.Api.Success)
            {
                // Betterway refused: keep everything so the user can fix and send again.
                await _notifications.AlertAsync("הדוח לא הוסב", $"Betterway: {result.Api.Message}");
                return;
            }

            _notifications.Success(
                $"הדוח {report.ReportNumber} הוסב ב-Betterway ({report.AccountName}). נשלחו: {string.Join(", ", result.Documents.Select(d => d.Label))}.",
                NotificationAction.OpenFolder(result.AccountFolder));

            var inQueue = ReferenceEquals(_session.Current, report);
            Reset();
            if (inQueue) await _flow.TransferredAsync();
        }
        catch (UserFacingException ex)
        {
            AppLog.Info($"Transfer not sent: {ex.Message}");
            await _notifications.AlertAsync("הדוח לא הוסב", ex.Message);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.SubmitFailed);
        }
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

    private void Reset()
    {
        _report = null;
        View.ClearFields();
        View.TransferText = string.Empty;
        GoTo(DriverFormViewModel.UrlStep);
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

    private void ToRentalPanel_Click(object sender, RoutedEventArgs e)
    {
        if (FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.DriverStep))
            GoTo(DriverFormViewModel.ReservationStep);
    }

    private void GoTo(int step)
    {
        View.GoToStep(step);
        FocusHelper.FocusFirstInputLater(this);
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
}
