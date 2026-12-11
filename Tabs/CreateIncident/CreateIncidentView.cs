using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.FlexOffice;
using Reports.ViewModels;

namespace Reports.Tabs.CreateIncident;

public sealed class CreateIncidentView : FormViewModelBase
{
    private string _url = string.Empty;
    private string _data = string.Empty;
    private string _reportAddress = string.Empty;
    private string _reportNumber = string.Empty;
    private string _reportReason = string.Empty;
    private string _reportCost = string.Empty;
    private string _municipality = string.Empty;
    private string _description = string.Empty;
    private string _carLicense = string.Empty;
    private string _vehicleId = string.Empty;
    private string _reservationNumber = string.Empty;
    private string _executionDate = string.Empty;
    private string _accountId = string.Empty;
    private string _serviceType = string.Empty;
    private string _customerName = string.Empty;

    public CreateIncidentView() : base(2)
    {
        // The CRM link may be left empty: FinesDesk then finds the customer in FlexOffice by the car and the fine's time.
        Rule(0, nameof(Url), () => string.IsNullOrWhiteSpace(Url) ? null : CheckUrl(Url));
        Rule(0, nameof(Data), () => Required(Data));
        Rule(1, nameof(AccountId), () => Required(AccountId));
        Rule(1, nameof(ReportNumber), () => Required(ReportNumber));
        Rule(1, nameof(CarLicense), () => Required(CarLicense));
        Rule(1, nameof(ReportCost), () => CheckWholeNumber(ReportCost));
    }

    public string Url { get => _url; set => SetField(ref _url, value ?? string.Empty); }
    public string Data { get => _data; set => SetField(ref _data, value ?? string.Empty); }
    public string CarLicense { get => _carLicense; set => SetField(ref _carLicense, value ?? string.Empty); }
    public string VehicleId { get => _vehicleId; set => SetField(ref _vehicleId, value ?? string.Empty); }
    public string ReservationNumber
    {
        get => _reservationNumber;
        set
        {
            if (SetField(ref _reservationNumber, value ?? string.Empty))
                OnReservationNumberChanged();
        }
    }
    public string ReportAddress { get => _reportAddress; set => SetField(ref _reportAddress, value ?? string.Empty); }
    public string ReportNumber { get => _reportNumber; set => SetField(ref _reportNumber, value ?? string.Empty); }
    /// <summary>The fine's cause as received (for the email only: the case is opened without a CRM report reason).</summary>
    public string ReportReason
    {
        get => _reportReason;
        set { if (SetField(ref _reportReason, value ?? string.Empty)) OnPropertyChanged(nameof(EmailKindText)); }
    }

    private bool _sendEmail = true;

    /// <summary>Email the customer from the brand's shared inbox once the case is open.</summary>
    public bool SendEmail { get => _sendEmail; set => SetField(ref _sendEmail, value); }

    public Reports.Services.Email.FineEmailKind EmailKind =>
        Reports.Services.Email.FineEmailTemplates.Choose(Municipality, ReportReason, CostValue);

    public string EmailKindText => $"שלח מייל ללקוח ({Reports.Services.Email.FineEmailTemplates.Title(EmailKind)})";

    public int CostValue =>
        int.TryParse(ReportCost.Trim().Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cost) ? cost : 0;

    /// <summary>Text so bad input gets a message instead of a silent red border; whole shekels.</summary>
    public string ReportCost
    {
        get => _reportCost;
        set { if (SetField(ref _reportCost, value ?? string.Empty)) OnPropertyChanged(nameof(EmailKindText)); }
    }

    public string Description { get => _description; set => SetField(ref _description, value ?? string.Empty); }
    public string ExecutionDate { get => _executionDate; set => SetField(ref _executionDate, value ?? string.Empty); }
    public string AccountId { get => _accountId; set => SetField(ref _accountId, value ?? string.Empty); }
    public string ServiceType { get => _serviceType; set => SetField(ref _serviceType, value ?? string.Empty); }

    /// <summary>The chosen CRM account's name: shown for review only, never sent.</summary>
    public string CustomerName
    {
        get => _customerName;
        set
        {
            if (!SetField(ref _customerName, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(CustomerText));
            OnPropertyChanged(nameof(CustomerVisibility));
        }
    }

    private string _transferText = string.Empty;

    /// <summary>Set while this case is part of a Betterway transfer: which fine, and its place in the queue.</summary>
    public string TransferText
    {
        get => _transferText;
        set
        {
            if (!SetField(ref _transferText, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(TransferVisibility));
        }
    }

    public Visibility TransferVisibility => TransferText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string CustomerText => $"לקוח: {CustomerName}";
    public Visibility CustomerVisibility => CustomerName.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string Municipality
    {
        get => _municipality;
        set
        {
            if (SetField(ref _municipality, value ?? string.Empty))
                OnPropertyChanged(nameof(EmailKindText));
        }
    }

    public sealed class IncidentRequestData
    {
        public required string Url { get; init; }
        public required string Data { get; init; }
    }

    public IncidentRequestData ToDraftRequest() => new() { Url = Url.Trim(), Data = Data.Trim() };

    /// <summary>For the final send: the link the data was fetched from, not the current link field.</summary>
    public IncidentRequestData ToSubmitRequest() => new() { Url = UrlForSubmit(Url), Data = Data.Trim() };

    // ---- Source: FlexOffice or back office ----
    private CaseSource _source = CaseSource.None;
    private string? _flexDescription;   // what FlexOffice put in, so it can be taken back out
    private string? _flexServiceType;

    public CaseSource Source
    {
        get => _source;
        private set
        {
            if (!SetField(ref _source, value)) return;
            OnPropertyChanged(nameof(SourceText));
            OnPropertyChanged(nameof(SourceVisibility));
            OnPropertyChanged(nameof(DismissFlexVisibility));
        }
    }

    public string SourceText => Source switch
    {
        { Kind: CaseSourceKind.FlexOffice, Subscription: { } s } => UiText.SourceFlexOffice(CaseSource.ShortId(s), s.IsColmobil),
        { Kind: CaseSourceKind.BackOffice, ReservationNumber: { } r } => UiText.SourceBackOffice(r),
        _ => string.Empty,
    };

    public Visibility SourceVisibility => Source.Kind == CaseSourceKind.None ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DismissFlexVisibility => Source.Kind == CaseSourceKind.FlexOffice ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Fills the description (subscription id) and leasing type from the subscription — only empty fields.</summary>
    /// <returns>The Hebrew names of the fields that were filled.</returns>
    public IReadOnlyList<string> ApplyFlexOffice(FlexSubscriptionTab subscription)
    {
        Source = CaseSource.FlexOffice(subscription);
        var filled = new List<string>();

        if (string.IsNullOrWhiteSpace(Description))
        {
            Description = _flexDescription = subscription.SubscriptionId;
            filled.Add("תיאור");
        }

        if (string.IsNullOrWhiteSpace(ServiceType) && subscription.IsColmobil is bool colmobil)
        {
            ServiceType = _flexServiceType = colmobil ? "colmobil" : "lease";
            filled.Add("ליסינג");
        }

        return filled;
    }

    /// <summary>Takes back what FlexOffice filled (unless the user changed it since) and switches the source.</summary>
    public void DropFlexOffice(CaseSource? replaceWith = null)
    {
        if (_flexDescription is not null && Description == _flexDescription) Description = string.Empty;
        if (_flexServiceType is not null && ServiceType == _flexServiceType) ServiceType = string.Empty;
        _flexDescription = _flexServiceType = null;
        Source = replaceWith ?? CaseSource.None;
    }

    // A reservation number means a back-office case: FlexOffice data must not stay on it.
    private void OnReservationNumberChanged()
    {
        var reservation = _reservationNumber.Trim();
        if (reservation.Length > 0)
        {
            if (Source.Kind == CaseSourceKind.FlexOffice) DropFlexOffice(CaseSource.BackOffice(reservation));
            else Source = CaseSource.BackOffice(reservation);
        }
        else if (Source.Kind == CaseSourceKind.BackOffice)
        {
            Source = CaseSource.None;
        }
    }

    public void FillFromDraft(ParkingFinePayload draft)
    {
        AccountId = draft.AccountId ?? string.Empty;
        ExecutionDate = draft.ExecutionDate;
        CarLicense = draft.VehiclePlateNumber;
        VehicleId = draft.VehicleId ?? string.Empty;
        ReportNumber = draft.ReportNumber;
        ReportAddress = draft.ReportAddress;
        Municipality = draft.Municipality;
        ReportReason = draft.ReportReason ?? string.Empty;
        ReportCost = draft.ReportCost == 0 ? string.Empty : draft.ReportCost.ToString(CultureInfo.InvariantCulture);
        Description = draft.Description ?? string.Empty;
    }

    /// <summary>The case as sent to the CRM: never with a report reason.</summary>
    public ParkingFinePayload ToSubmission()
    {
        var cityId = Reports.Services.Incident.CasePayloadRules.CityId(Municipality);
        var store = Reports.Services.Incident.CasePayloadRules.Store(ServiceType);

        return new ParkingFinePayload
        (
            ExecutionDate: ExecutionDate,
            VehiclePlateNumber: CarLicense.Trim(),
            ReservationNumber: ReservationNumber.Trim(),
            VehicleId: VehicleId.Trim(),
            ReportNumber: ReportNumber.Trim(),
            ReportAddress: ReportAddress,
            Municipality: Municipality,
            ReportReason: null,
            ReportCost: CostValue,
            AccountId: AccountId.Trim(),
            Description: Description,
            CityId: cityId,
            Store: store,
            ServiceType: ServiceType
        );
    }

    /// <summary>Clears every field to "" (never null) and returns to step 1.</summary>
    public void Clear()
    {
        Url = Data = ReportAddress = ReportNumber = ReportReason = ReportCost = Municipality = Description =
            CarLicense = VehicleId = ReservationNumber = ExecutionDate = AccountId = ServiceType = CustomerName = string.Empty;
        _flexDescription = _flexServiceType = null;
        Source = CaseSource.None;
        ClearErrors();
        ForgetFetch();
        ShowInput();
    }
}
