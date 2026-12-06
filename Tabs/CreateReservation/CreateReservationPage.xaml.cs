using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Drivers;
using Reports.Services.UI;
using Reports.ViewModels;

namespace Reports.Tabs.CreateReservation;

public partial class CreateReservationPage : Page
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly DriverLookupFlow _lookup;
    private readonly IDriverSubmissionService _driverSubmissionService;
    private readonly INotificationService _notifications;

    public ChromeSyncStore SyncStore { get; }
    public IReadOnlyList<string> ServiceTypes { get; }
    public CreateReservationView View { get; } = new();

    public CreateReservationPage(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        DriverLookupFlow lookup,
        IDriverSubmissionService driverSubmissionService,
        INotificationService notifications)
    {
        InitializeComponent();

        _brandResolver = brandResolver;
        _lookup = lookup;
        _driverSubmissionService = driverSubmissionService;
        _notifications = notifications;

        ServiceTypes = _brandResolver.ServiceTypes;
        SyncStore = syncStore;

        DataContext = this;
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.UrlStep)) return;

        try
        {
            using var scope = Loading.BeginScope(UiText.FetchingDriver, UiText.MayTakeSeconds, cancelable: true);
            var ct = scope.Token;

            var request = View.ToDraftRequest();
            var (draft, reservation) = await _lookup.LoadDraftAsync(request, ct);
            View.ClearFields(keepUrl: true);
            View.FillFromReservation(reservation);
            View.FillFromDraft(draft);
            View.RememberFetch(request.Url, _brandResolver.ServiceTypeFromUrl(request.Url));

            var hit = await _lookup.FindExistingDriverAsync(draft.Phone, ct);
            if (hit is not null) View.FillFromDriver(hit.Driver);

            await _lookup.FillCompanyAddressAsync(View, ct);
            await _lookup.ApplySourceAsync(View, ct);
            ct.ThrowIfCancellationRequested();
            GoTo(DriverFormViewModel.DriverStep);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.FetchFailed);
        }
    }

    private async void SendData_Click(object sender, RoutedEventArgs e)
    {
        if (!ValidateBeforeSubmit()) return;

        try
        {
            using var scope = Loading.BeginScope(UiText.CreatingDriver, UiText.MayTakeSeconds);

            var brand = View.BrandForSubmit(() => _brandResolver.ServiceTypeFromUrl(View.Url));
            var result = await _driverSubmissionService.SubmitAsync(
                View.ToSubmission(brand), View.ToReservation(brand), createDriver: false);

            DriverResultMessages.Report(_notifications, result, "קבלת ההזמנה נוצרה בהצלחה.");

            if (DriverResultMessages.IsSuccess(result))
            {
                View.ClearFields();
                GoTo(DriverFormViewModel.UrlStep);
            }
        }
        catch (Exception ex)
        {
            // Stay on this step with the data intact so the user can fix and resend.
            _notifications.Error(ex, UiText.SubmitFailed);
        }
    }

    private bool ValidateBeforeSubmit()
    {
        if (!View.ValidateStep(DriverFormViewModel.DriverStep))
        {
            View.GoToStep(DriverFormViewModel.DriverStep);
            FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.DriverStep);
            _notifications.Warning(UiText.FixFieldsFirst);
            return false;
        }

        return FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.ReservationStep);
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
