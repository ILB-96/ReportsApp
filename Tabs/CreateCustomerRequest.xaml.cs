using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Reports.Resources;
using Reports.Services.Email;
using Reports.Services.Email.CustomerRequests;
using Reports.Services.UI;
using Reports.ViewModels;

namespace Reports.Tabs;

public sealed class CustomerRequestView : FormViewModelBase
{
    private const string CompanyKey = "CustomerRequest.Company";
    private readonly UserSettingsService _settings;

    private string _company;
    private string _car = string.Empty, _startTime = string.Empty, _endTime = string.Empty,
        _name = string.Empty, _id = string.Empty, _email = string.Empty, _address = string.Empty;

    public CustomerRequestView(UserSettingsService settings) : base(1)
    {
        _settings = settings;
        _company = settings.GetSticky(CompanyKey) ?? "כולמוביל";

        Rule(0, nameof(Car), () => Required(Car));
        Rule(0, nameof(StartTime), () => Required(StartTime));
        Rule(0, nameof(EndTime), () => Required(EndTime));
        Rule(0, nameof(Name), () => Required(Name));
        Rule(0, nameof(Id), () => Required(Id));
        Rule(0, nameof(Email), () => Required(Email) ?? CheckEmail(Email));
    }

    /// <summary>Remembered between runs and app restarts.</summary>
    public string Company
    {
        get => _company;
        set
        {
            if (!SetField(ref _company, value)) return;
            OnPropertyChanged(nameof(IsShutuf));
            OnPropertyChanged(nameof(IsMobility));
            OnPropertyChanged(nameof(IsColmobil));
            _settings.SetSticky(CompanyKey, value);
        }
    }

    public bool IsShutuf { get => Company == "שיתוף"; set { if (value) Company = "שיתוף"; } }
    public bool IsMobility { get => Company == "מוביליטי"; set { if (value) Company = "מוביליטי"; } }
    public bool IsColmobil { get => Company == "כולמוביל"; set { if (value) Company = "כולמוביל"; } }

    public string Car { get => _car; set => SetField(ref _car, value ?? ""); }
    public string StartTime { get => _startTime; set => SetField(ref _startTime, value ?? ""); }
    public string EndTime { get => _endTime; set => SetField(ref _endTime, value ?? ""); }
    public string Name { get => _name; set => SetField(ref _name, value ?? ""); }
    public string Id { get => _id; set => SetField(ref _id, value ?? ""); }
    public string Email { get => _email; set => SetField(ref _email, value ?? ""); }
    public string Address { get => _address; set => SetField(ref _address, value ?? ""); }

    public void Clear()
    {
        Car = StartTime = EndTime = Name = Id = Email = Address = string.Empty;
        ClearErrors();
    }
}

public partial class CreateCustomerRequest : Page
{
    private readonly IAddressParser _addressParser;
    private readonly IEmailDraftBuilder<CustomerRequestEmailModel> _draftBuilder;
    private readonly IEmailComposerService _emailComposer;
    private readonly INotificationService _notifications;

    public CustomerRequestView View { get; }

    public CreateCustomerRequest(
        IAddressParser addressParser,
        IEmailDraftBuilder<CustomerRequestEmailModel> draftBuilder,
        IEmailComposerService emailComposer,
        INotificationService notifications,
        UserSettingsService settings)
    {
        InitializeComponent();
        _addressParser = addressParser;
        _draftBuilder = draftBuilder;
        _emailComposer = emailComposer;
        _notifications = notifications;
        View = new CustomerRequestView(settings);
        DataContext = this;
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, 0)) return;

        try
        {
            using (Loading.BeginScope(UiText.CreatingEmail))
            {
                // Let the overlay render; Outlook interop itself must stay on the UI (STA) thread.
                await Dispatcher.Yield(DispatcherPriority.Background);

                var model = new CustomerRequestEmailModel(
                    Company: View.Company,
                    FullName: View.Name.Trim(),
                    IdNumber: View.Id.Trim(),
                    Email: View.Email.Trim(),
                    Address: _addressParser.Parse(View.Address.Trim()),
                    CarNumber: View.Car.Trim().Replace("-", ""),
                    StartTime: View.StartTime.Trim(),
                    EndTime: View.EndTime.Trim());

                _emailComposer.OpenDraft(_draftBuilder.Build(model));
            }

            View.Clear();
            FocusHelper.FocusFirstInputLater(this);
            _notifications.Success(UiText.EmailDraftOpened);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "פתיחת טיוטת המייל נכשלה. ודא ש-Outlook מותקן ופתוח.");
        }
    }
}
