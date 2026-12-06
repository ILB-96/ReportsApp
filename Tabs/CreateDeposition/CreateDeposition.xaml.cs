using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Deposition;
using Reports.Services.Drivers;
using Reports.Services.UI;
using Reports.ViewModels;

namespace Reports.Tabs.CreateDeposition;

public partial class CreateDeposition : Page
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly DriverLookupFlow _lookup;
    private readonly IDepositionSubmissionService _depositionSubmissionService;
    private readonly INotificationService _notifications;

    public ChromeSyncStore SyncStore { get; }
    public IReadOnlyList<string> ServiceTypes { get; }
    public CreateDepositionView View { get; } = new();

    public CreateDeposition(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        DriverLookupFlow lookup,
        IDepositionSubmissionService depositionSubmissionService,
        INotificationService notifications)
    {
        InitializeComponent();

        _brandResolver = brandResolver;
        _lookup = lookup;
        _depositionSubmissionService = depositionSubmissionService;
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
        if (!View.ValidateStep(DriverFormViewModel.DriverStep))
        {
            View.GoToStep(DriverFormViewModel.DriverStep);
            FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.DriverStep);
            _notifications.Warning(UiText.FixFieldsFirst);
            return;
        }
        if (!FocusHelper.ValidateAndFocus(this, View, DriverFormViewModel.ReservationStep)) return;

        if (!View.HasKnownServiceType &&
            !await _notifications.ConfirmAsync(UiText.UnknownServiceTypeTitle, UiText.UnknownServiceType, "המשך", "חזרה"))
            return;

        try
        {
            using var scope = Loading.BeginScope(UiText.CreatingDeposition, UiText.MayTakeSeconds);

            var brand = View.BrandForSubmit(() => _brandResolver.ServiceTypeFromUrl(View.Url));
            var pdfPath = await _depositionSubmissionService.SubmitAsync(View.ToDeposition(brand));

            View.ClearFields();
            GoTo(DriverFormViewModel.UrlStep);

            _notifications.Success(UiText.DepositionCreated,
                NotificationAction.OpenFile(pdfPath),
                NotificationAction.OpenFolder(pdfPath));
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.SubmitFailed);
        }
    }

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
