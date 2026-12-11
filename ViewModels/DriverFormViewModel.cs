using System.Globalization;
using System.Windows;
using Reports.Resources;
using Reports.Services.FlexOffice;
using Reports.Services.BetterwayApi;
using Reports.Services.Drivers;
using Reports.Services.Reservation;

namespace Reports.ViewModels;

/// <summary>
/// Fields and mapping shared by the Driver, Reservation and Deposition pages
/// (URL → driver details → reservation details).
/// </summary>
public abstract class DriverFormViewModel : FormViewModelBase
{
    public const int UrlStep = 0;
    public const int DriverStep = 1;
    public const int ReservationStep = 2;
    public const int DocumentsStep = 3;

    private string _url = string.Empty;
    private string _serviceType = string.Empty;
    private string _reportStartDate = string.Empty;
    private string _reportEndDate = string.Empty;
    private string _carLicense = string.Empty;
    private string _reservationNumber = string.Empty;
    private string _reportNumber = string.Empty;
    private string _accountFullName = string.Empty;
    private string _driverId = string.Empty;
    private string _driverLicense = string.Empty;
    private string _email = string.Empty;
    private string _phone = string.Empty;
    private string _address = string.Empty;
    private string _house = string.Empty;
    private string _city = string.Empty;
    private string _postalCode = string.Empty;
    private string _createdOn = string.Empty;
    private string _licenseLink = string.Empty;
    private string _passportLink = string.Empty;
    private string _contractLink = string.Empty;
    private string _customerLink = string.Empty;
    private string _pickupLink = string.Empty;
    private string _returnLink = string.Empty;
    private string _reservationEndDate = string.Empty;
    private string _originType = string.Empty;
    private string _carType = string.Empty;
    private string _originAddress = string.Empty;
    private string _distanceKm = string.Empty;
    private string _reservationCost = string.Empty;

    protected DriverFormViewModel(int stepCount = 3) : base(stepCount)
    {
        Rule(UrlStep, nameof(Url), () => CheckUrl(Url));
    }

    // ---- Source: FlexOffice or back office (decided once per fetch) ----
    private CaseSource _source = CaseSource.None;

    public CaseSource Source
    {
        get => _source;
        set
        {
            if (!SetField(ref _source, value ?? CaseSource.None)) return;
            OnPropertyChanged(nameof(SourceText));
            OnPropertyChanged(nameof(SourceVisibility));
            OnPropertyChanged(nameof(FlexDealUrl));
            OnPropertyChanged(nameof(FlexDealVisibility));
        }
    }

    public string SourceText => Source switch
    {
        { Kind: CaseSourceKind.FlexOffice, Subscription: { } s } => UiText.SourceFlexOffice(CaseSource.ShortId(s), s.IsColmobil),
        { Kind: CaseSourceKind.BackOffice, ReservationNumber: { } r } => UiText.SourceBackOffice(r),
        _ => string.Empty,
    };

    public Visibility SourceVisibility => Source.Kind == CaseSourceKind.None ? Visibility.Collapsed : Visibility.Visible;

    private string _crmCustomerUrl = string.Empty;

    /// <summary>The customer's record in the CRM (for the "CRM" button).</summary>
    public string CrmCustomerUrl
    {
        get => _crmCustomerUrl;
        set
        {
            if (!SetField(ref _crmCustomerUrl, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(CrmCustomerVisibility));
        }
    }

    public Visibility CrmCustomerVisibility => CrmCustomerUrl.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>The FlexOffice deal (subscription) the details came from, for the "FlexOffice" button.</summary>
    public string FlexDealUrl => Source.Subscription?.Url ?? string.Empty;

    public Visibility FlexDealVisibility => FlexDealUrl.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>FlexOffice files to download when the driver is created (Create Driver page only).</summary>
    public FlexDownloadPlan? PendingFlexDownload { get; set; }

    public string Url { get => _url; set => SetField(ref _url, value ?? string.Empty); }
    public string ServiceType { get => _serviceType; set => SetField(ref _serviceType, value ?? string.Empty); }
    public string ReportStartDate { get => _reportStartDate; set => SetField(ref _reportStartDate, value ?? string.Empty); }
    public string ReportEndDate { get => _reportEndDate; set => SetField(ref _reportEndDate, value ?? string.Empty); }
    public string CarLicense { get => _carLicense; set => SetField(ref _carLicense, value ?? string.Empty); }
    public string ReservationNumber { get => _reservationNumber; set => SetField(ref _reservationNumber, value ?? string.Empty); }
    public string ReportNumber { get => _reportNumber; set => SetField(ref _reportNumber, value ?? string.Empty); }
    public string AccountFullName { get => _accountFullName; set => SetField(ref _accountFullName, value ?? string.Empty); }
    public string DriverId { get => _driverId; set => SetField(ref _driverId, value ?? string.Empty); }
    public string DriverLicense { get => _driverLicense; set => SetField(ref _driverLicense, value ?? string.Empty); }
    public string Email { get => _email; set => SetField(ref _email, value ?? string.Empty); }
    public string Phone { get => _phone; set => SetField(ref _phone, value ?? string.Empty); }
    public string Address { get => _address; set => SetField(ref _address, value ?? string.Empty); }
    public string House { get => _house; set => SetField(ref _house, value ?? string.Empty); }
    public string City { get => _city; set => SetField(ref _city, value ?? string.Empty); }
    public string PostalCode { get => _postalCode; set => SetField(ref _postalCode, value ?? string.Empty); }
    public string CreatedOn { get => _createdOn; set => SetField(ref _createdOn, value ?? string.Empty); }
    public string LicenseLink { get => _licenseLink; set => SetField(ref _licenseLink, value ?? string.Empty); }
    public string PassportLink { get => _passportLink; set => SetField(ref _passportLink, value ?? string.Empty); }
    public string ContractLink { get => _contractLink; set => SetField(ref _contractLink, value ?? string.Empty); }
    public string CustomerLink { get => _customerLink; set => SetField(ref _customerLink, value ?? string.Empty); }
    public string PickupLink { get => _pickupLink; set => SetField(ref _pickupLink, value ?? string.Empty); }
    public string ReturnLink { get => _returnLink; set => SetField(ref _returnLink, value ?? string.Empty); }
    public string ReservationEndDate { get => _reservationEndDate; set => SetField(ref _reservationEndDate, value ?? string.Empty); }
    public string OriginType { get => _originType; set => SetField(ref _originType, value ?? string.Empty); }
    public string CarType { get => _carType; set => SetField(ref _carType, value ?? string.Empty); }
    public string OriginAddress { get => _originAddress; set => SetField(ref _originAddress, value ?? string.Empty); }
    public string DistanceKm { get => _distanceKm; set => SetField(ref _distanceKm, value ?? string.Empty); }

    /// <summary>Text so any input can be typed; parsed (with a clear error) on submit.</summary>
    public string ReservationCost { get => _reservationCost; set => SetField(ref _reservationCost, value ?? string.Empty); }

    /// <summary>The fields DriverSubmissionService refuses to work without.</summary>
    protected void RequireDriverSubmissionFields()
    {
        foreach (var (name, getter) in new (string, Func<string>)[]
                 {
                     (nameof(CarLicense), () => CarLicense), (nameof(AccountFullName), () => AccountFullName),
                     (nameof(DriverId), () => DriverId), (nameof(Phone), () => Phone),
                     (nameof(DriverLicense), () => DriverLicense), (nameof(Address), () => Address),
                     (nameof(House), () => House), (nameof(City), () => City),
                     (nameof(PostalCode), () => PostalCode), (nameof(ServiceType), () => ServiceType),
                     (nameof(CreatedOn), () => CreatedOn),
                 })
        {
            Rule(DriverStep, name, () => Required(getter()));
        }

        Rule(DriverStep, nameof(Email), () => Required(Email) ?? CheckEmail(Email));
        Rule(DriverStep, nameof(ReportStartDate), () => Required(ReportStartDate) ?? CheckDate(ReportStartDate));
        Rule(DriverStep, nameof(ReportEndDate), () => Required(ReportEndDate) ?? CheckDate(ReportEndDate));
    }

    protected void RequireReservationFields()
    {
        Rule(ReservationStep, nameof(ReportStartDate), () => Required(ReportStartDate) ?? CheckDate(ReportStartDate));
        Rule(ReservationStep, nameof(ReservationEndDate), () => Required(ReservationEndDate) ?? CheckDate(ReservationEndDate));
        Rule(ReservationStep, nameof(ReservationCost), () => CheckAmount(ReservationCost));
    }

    // ---- Fill ----

    public void FillFromDriver(BetterwayDriver driver)
    {
        AccountFullName = driver.Name;
        DriverId = driver.IdNumber?.Trim() ?? DriverId;
        DriverLicense = driver.LicenseNumber ?? DriverLicense;
        Email = driver.Email ?? Email;
        Phone = driver.PhoneNumber?.Trim() ?? Phone;
        Address = driver.Street ?? Address;
        House = driver.HouseNumber ?? House;
        City = driver.City ?? City;
        PostalCode = driver.ZipCode ?? PostalCode;
    }

    public void FillFromReservation(ReservationReceipt? reservation)
    {
        if (reservation is null) return;
        ReportStartDate = reservation.ReservationStartTime ?? ReportStartDate;
        ReservationEndDate = reservation.ReservationEndTime ?? ReservationEndDate;
        OriginAddress = reservation.OriginAddress ?? OriginAddress;
        ReservationCost = reservation.ReservationCost.ToString("0.##", CultureInfo.InvariantCulture);
        DistanceKm = reservation.DistanceKm ?? DistanceKm;
        CarType = reservation.CarType ?? CarType;
    }

    public virtual void FillFromDraft(CreateDriverDraft draft)
    {
        CrmCustomerUrl = draft.CrmCustomerUrl;
        ServiceType = draft.ServiceType;
        ReportStartDate = string.IsNullOrWhiteSpace(ReportStartDate) ? draft.ReportStartDate : ReportStartDate;
        ReportEndDate = draft.ReportEndDate;
        CarLicense = draft.CarLicense;
        ReservationNumber = draft.ReservationNumber;
        ReportNumber = draft.ReportNumber;
        AccountFullName = draft.AccountFullName;
        DriverId = draft.DriverId?.Trim() ?? string.Empty;
        DriverLicense = draft.DriverLicense;
        Email = draft.Email;
        Phone = draft.Phone?.Trim() ?? string.Empty;
        Address = draft.Address;
        House = draft.House;
        City = draft.City;
        PostalCode = draft.PostalCode;
        CreatedOn = draft.CreatedOn;
        LicenseLink = draft.LicenseLink;
        PassportLink = draft.PassportLink;
        ContractLink = draft.ContractLink;
        CustomerLink = draft.CustomerLink;
        PickupLink = draft.PickupLink;
        ReturnLink = draft.ReturnLink;
    }

    // ---- Map out ----

    public CreateDriverRequest ToDraftRequest() => new() { Url = Url.Trim() };

    public CreateDriverRequest ToDraftRequest(string url) => new() { Url = url.Trim() };

    public DriverSubmission ToSubmission(string brand) => new()
    {
        Brand = brand,
        ServiceType = ServiceType.Trim(),
        CarLicense = CarLicense.Trim(),
        AccountFullName = AccountFullName.Trim(),
        DriverId = DriverId.Trim(),
        Phone = Phone.Trim(),
        ReportStartDate = ReportStartDate.Trim(),
        ReportEndDate = ReportEndDate.Trim(),
        DriverLicense = DriverLicense.Trim(),
        Address = Address.Trim(),
        House = House.Trim(),
        City = City.Trim(),
        Email = Email.Trim(),
        PostalCode = PostalCode.Trim(),
        ReservationNumber = ReservationNumber.Trim(),
        CreatedOn = CreatedOn.Trim(),
        LicenseLink = LicenseLink,
        PassportLink = PassportLink,
        ContractLink = ContractLink,
        CustomerLink = CustomerLink,
        PickupLink = PickupLink,
        ReturnLink = ReturnLink,
    };

    public ReservationReceipt ToReservation(string brand) => new()
    {
        DriverName = AccountFullName.Trim(),
        DriverId = DriverId.Trim(),
        CarLicense = CarLicense.Trim(),
        CarType = CarType,
        OriginAddress = OriginAddress,
        ReservationStartTime = ReportStartDate.Trim(),
        ReservationEndTime = ReservationEndDate.Trim(),
        ReservationCost = TryParseAmount(ReservationCost, out var cost) ? cost : 0m,
        ReservationId = ReservationNumber.Trim(),
        DistanceKm = DistanceKm,
        Brand = brand,
    };

    /// <summary>
    /// Takes every shared field from another form (switching between Create Driver and Create Customer),
    /// including where the data came from, and goes to the same step (as far as this form has it).
    /// </summary>
    public void CopyFrom(DriverFormViewModel other)
    {
        Url = other.Url; ServiceType = other.ServiceType; ReportStartDate = other.ReportStartDate;
        ReportEndDate = other.ReportEndDate; CarLicense = other.CarLicense; ReservationNumber = other.ReservationNumber;
        ReportNumber = other.ReportNumber; AccountFullName = other.AccountFullName; DriverId = other.DriverId;
        DriverLicense = other.DriverLicense; Email = other.Email; Phone = other.Phone; Address = other.Address;
        House = other.House; City = other.City; PostalCode = other.PostalCode; CreatedOn = other.CreatedOn;
        LicenseLink = other.LicenseLink; PassportLink = other.PassportLink; ContractLink = other.ContractLink;
        CustomerLink = other.CustomerLink; PickupLink = other.PickupLink; ReturnLink = other.ReturnLink;
        ReservationEndDate = other.ReservationEndDate; OriginType = other.OriginType; CarType = other.CarType;
        OriginAddress = other.OriginAddress; DistanceKm = other.DistanceKm; ReservationCost = other.ReservationCost;
        Source = other.Source;
        CrmCustomerUrl = other.CrmCustomerUrl;
        PendingFlexDownload = other.PendingFlexDownload;
        if (other.FetchedUrl.Length > 0) RememberFetch(other.FetchedUrl, other.FetchedBrand);
        else ForgetFetch();
        ClearErrors();
        GoToStep(Math.Min(other.CurrentStep, ReservationStep));
    }

    /// <summary>Clears every field (to "", never null) and any validation errors.</summary>
    public virtual void ClearFields(bool keepUrl = false)
    {
        if (!keepUrl) Url = string.Empty;

        ServiceType = ReportStartDate = ReportEndDate = CarLicense = ReservationNumber = ReportNumber =
            AccountFullName = DriverId = DriverLicense = Email = Phone = Address = House = City = PostalCode =
                CreatedOn = LicenseLink = PassportLink = ContractLink = CustomerLink = PickupLink = ReturnLink =
                    ReservationEndDate = OriginType = CarType = OriginAddress = DistanceKm = ReservationCost =
                        string.Empty;

        Source = CaseSource.None;
        CrmCustomerUrl = string.Empty;
        PendingFlexDownload = null;
        ClearErrors();
        ForgetFetch();
    }
}
