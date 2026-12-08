using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.BetterwayApi;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Drivers;
using Reports.Services.Reservation;
using Reports.Services.UI;
using Reports.ViewModels;

namespace Reports.Tabs.CreateDriver;

public partial class CreateDriverPage : Page
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly DriverLookupFlow _lookup;
    private readonly IDriverSubmissionService _driverSubmissionService;
    private readonly IBetterwayClientSearch _betterwayClientSearch;
    private readonly INotificationService _notifications;
    private bool _isFetching;

    public ChromeSyncStore SyncStore { get; }
    public IReadOnlyList<string> ServiceTypes { get; }
    public CreateDriverView View { get; } = new();

    public CreateDriverPage(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        DriverLookupFlow lookup,
        IDriverSubmissionService driverSubmissionService,
        IBetterwayClientSearch betterwayClientSearch,
        INotificationService notifications)
    {
        InitializeComponent();

        _brandResolver = brandResolver;
        _lookup = lookup;
        _driverSubmissionService = driverSubmissionService;
        _betterwayClientSearch = betterwayClientSearch;
        _notifications = notifications;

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
        View.ClearFields();
        View.Url = caseUrl;
        GoTo(DriverFormViewModel.UrlStep);
        return FetchAsync(View.ToDraftRequest(), manualDriverId: "", preloaded: (draft, reservation));
    }

    private async Task FetchAsync(CreateDriverRequest request, string manualDriverId,
        (CreateDriverDraft Draft, ReservationReceipt? Reservation)? preloaded)
    {
        if (_isFetching) return;
        _isFetching = true;
        try
        {
            using var scope = Loading.BeginScope(UiText.FetchingDriver, UiText.MayTakeSeconds, cancelable: true);
            var ct = scope.Token;

            var (draft, reservation) = preloaded ?? await _lookup.LoadDraftAsync(request, ct);

            View.ClearFields(keepUrl: true);
            View.FillFromReservation(reservation);
            View.FillFromDraft(draft);
            View.RememberFetch(request.Url, _brandResolver.ServiceTypeFromUrl(request.Url));

            if (manualDriverId.Length > 0)
            {
                View.DriverId = manualDriverId;
            }
            else
            {
                var hit = await _lookup.FindExistingDriverAsync(draft.Phone, ct);
                if (hit is not null) View.FillFromDriver(hit.Driver);
            }

            if (!string.IsNullOrWhiteSpace(View.DriverId))
            {
                var clients = await _betterwayClientSearch.SearchAllProfilesAsync(View.DriverId, ct);
                if (clients.AllHits.Count >= 1)
                    _notifications.Info($"נמצא לקוח קיים ב: {string.Join(", ", clients.ProfilesWithMatch)}.");
            }

            await _lookup.FillCompanyAddressAsync(View, ct);
            await _lookup.ApplySourceAsync(View, ct, planDownloads: true);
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

    private async void SendData_Click(object sender, RoutedEventArgs e)
    {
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
            if (!await _lookup.DownloadFlexFilesAsync(View, () => Loading.BeginScope(UiText.DownloadingFlexFiles, UiText.MayTakeSeconds)))
                return;
            DriverSubmissionResult result;
            using (Loading.BeginScope(UiText.CreatingDriver, UiText.MayTakeSeconds))
            {
                var brand = View.BrandForSubmit(() => _brandResolver.ServiceTypeFromUrl(View.Url));
                result = await _driverSubmissionService.SubmitAsync(View.ToSubmission(brand), View.ToReservation(brand));
            }

            if (!DriverResultMessages.IsSuccess(result))
            {
                // Betterway refused: keep everything as it is so the user can fix and send again.
                await _notifications.AlertAsync(UiText.DriverNotCreatedTitle, DriverResultMessages.RejectionMessage(result));
                return;
            }

            DriverResultMessages.Report(_notifications, result, UiText.DriverCreated);
            View.ClearFields();
            GoTo(DriverFormViewModel.UrlStep);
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
