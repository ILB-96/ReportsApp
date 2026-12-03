using System.Windows;
using System.Windows.Threading;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Email;
using Reports.Services.Email.OperationMail;
using Reports.Services.UI;
using Reports.ViewModels;

namespace Reports.Tabs;

public sealed class OperationMailView : FormViewModelBase
{
    private string _url = "", _reportDate = "", _carLicense = "", _reportNumber = "", _accountFullName = "",
        _reportAddress = "", _reportCity = "", _reportPrice = "", _reportReason = "";

    public OperationMailView() : base(2)
    {
        Rule(0, nameof(Url), () => CheckUrl(Url));
        Rule(1, nameof(CarLicense), () => Required(CarLicense));
        Rule(1, nameof(ReportNumber), () => Required(ReportNumber));
    }

    public string Url { get => _url; set => SetField(ref _url, value ?? ""); }
    public string ReportDate { get => _reportDate; set => SetField(ref _reportDate, value ?? ""); }
    public string CarLicense { get => _carLicense; set => SetField(ref _carLicense, value ?? ""); }
    public string ReportNumber { get => _reportNumber; set => SetField(ref _reportNumber, value ?? ""); }
    public string AccountFullName { get => _accountFullName; set => SetField(ref _accountFullName, value ?? ""); }
    public string ReportAddress { get => _reportAddress; set => SetField(ref _reportAddress, value ?? ""); }
    public string ReportCity { get => _reportCity; set => SetField(ref _reportCity, value ?? ""); }
    public string ReportPrice { get => _reportPrice; set => SetField(ref _reportPrice, value ?? ""); }
    public string ReportReason { get => _reportReason; set => SetField(ref _reportReason, value ?? ""); }

    public void Fill(DriverData d)
    {
        ReportDate = d.ReportTime;
        ReportPrice = d.ReportPrice;
        ReportAddress = d.ReportAddress;
        ReportCity = d.ReportCity;
        CarLicense = d.CarLicense;
        ReportNumber = d.ReportNumber;
        ReportReason = d.ReportReason;
        AccountFullName = (d.DriverName ?? "")
            .Replace("אוטותל", "")
            .Replace("גוטו", "")
            .Replace("תפעול", "")
            .Trim();
    }

    public OperationMailModel ToModel(string brand) => new(
        Brand: brand,
        AccountFullName: AccountFullName.Trim(),
        ReportNumber: ReportNumber.Trim(),
        ReportReason: ReportReason.Trim(),
        CarLicense: CarLicense.Trim(),
        ReportDate: ReportDate.Trim(),
        ReportAddress: ReportAddress.Trim(),
        ReportPrice: ReportPrice.Trim(),
        ReportCity: ReportCity.Trim());

    public void Clear()
    {
        Url = ReportDate = CarLicense = ReportNumber = AccountFullName =
            ReportAddress = ReportCity = ReportPrice = ReportReason = string.Empty;
        ClearErrors();
        ForgetFetch();
    }
}

public partial class CreateOperationMail
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly IEmailDraftBuilder<OperationMailModel> _draftBuilder;
    private readonly IEmailComposerService _emailComposer;
    private readonly ICrmCookieProvider _cookieProvider;
    private readonly INotificationService _notifications;

    public ChromeSyncStore SyncStore { get; }
    public OperationMailView View { get; } = new();

    public CreateOperationMail(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        IEmailDraftBuilder<OperationMailModel> draftBuilder,
        IEmailComposerService emailComposer,
        ICrmCookieProvider cookieProvider,
        INotificationService notifications)
    {
        InitializeComponent();
        SyncStore = syncStore;
        _brandResolver = brandResolver;
        _draftBuilder = draftBuilder;
        _emailComposer = emailComposer;
        _cookieProvider = cookieProvider;
        _notifications = notifications;
        DataContext = this;
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, 0)) return;

        try
        {
            using var scope = Loading.BeginScope(UiText.FetchingReport, UiText.MayTakeSeconds, cancelable: true);
            var url = View.Url.Trim();

            var brand = _brandResolver.ServiceTypeFromUrl(url);
            var baseUri = _brandResolver.BaseUri(brand);

            var cookies = _cookieProvider.GetCookiesForUrl(url);
            if (cookies.Count == 0)
                throw new UserFacingException(UiText.NoCrmCookies);

            using var crm = new CrmApi(CrmClientFactory.Create(baseUri, cookies));
            var incident = await crm.GetIncidentAsync(crm.ExtractCrmId(url));
            scope.Token.ThrowIfCancellationRequested();

            var (_, _, _, partial) = CrmParsers.ParseIncident(incident, brand);
            View.Fill(partial);
            View.RememberFetch(url, brand);
            GoTo(1);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.FetchFailed);
        }
    }

    private async void SendFinal_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, 1)) return;

        try
        {
            using (Loading.BeginScope(UiText.CreatingEmail))
            {
                // Let the overlay render; Outlook interop stays on the UI thread.
                await Dispatcher.Yield(DispatcherPriority.Background);
                var brand = View.BrandForSubmit(() => _brandResolver.ServiceTypeFromUrl(View.Url));
                _emailComposer.OpenDraft(_draftBuilder.Build(View.ToModel(brand)));
            }

            View.Clear();
            GoTo(0);
            _notifications.Success(UiText.EmailDraftOpened);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "פתיחת טיוטת המייל נכשלה. ודא ש-Outlook מותקן ופתוח.");
        }
    }

    private void PreviousPage_Click(object sender, RoutedEventArgs e) => GoTo(0);

    private void GoTo(int step)
    {
        View.GoToStep(step);
        FocusHelper.FocusFirstInputLater(this);
    }
}
