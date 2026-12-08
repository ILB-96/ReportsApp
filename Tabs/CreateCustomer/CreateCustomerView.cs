using System.Windows;
using Reports.Services.BetterwayExternal;
using Reports.Services.Transfer;
using Reports.Utilities;
using Reports.ViewModels;

namespace Reports.Tabs.CreateCustomer;

/// <summary>
/// Create Customer (Betterway transfer): CRM link → customer details and documents → rental period.
/// The fine itself comes from Betterway; the rental must hold the fine's time.
/// </summary>
public sealed class CreateCustomerView : DriverFormViewModel
{
    private int _kindIndex;
    private string _firstName = string.Empty;
    private string _lastName = string.Empty;
    private string _transferText = string.Empty;

    public CreateCustomerView()
    {
        foreach (var (name, getter) in new (string, Func<string>)[]
                 {
                     (nameof(CarLicense), () => CarLicense), (nameof(AccountFullName), () => AccountFullName),
                     (nameof(FirstName), () => FirstName), (nameof(LastName), () => LastName),
                     (nameof(DriverId), () => DriverId), (nameof(Address), () => Address),
                     (nameof(House), () => House), (nameof(City), () => City),
                     (nameof(PostalCode), () => PostalCode),
                 })
        {
            Rule(DriverStep, name, () => Required(getter()));
        }

        Rule(DriverStep, nameof(DriverLicense), () => Kind == CustomerKind.Business ? null : Required(DriverLicense));
        Rule(DriverStep, nameof(Email), () => Kind == CustomerKind.Tourist ? Required(Email) ?? CheckEmail(Email) : CheckEmail(Email));
        Rule(DriverStep, nameof(LicenseLink), () => Kind == CustomerKind.Business ? null : Required(LicenseLink));
        Rule(DriverStep, nameof(PassportLink), () => Kind == CustomerKind.Tourist ? Required(PassportLink) : null);
        Rule(DriverStep, nameof(CustomerLink), () => Kind == CustomerKind.Business ? Required(CustomerLink) : null);

        Rule(ReservationStep, nameof(ReportStartDate), () => Required(ReportStartDate) ?? CheckDate(ReportStartDate));
        Rule(ReservationStep, nameof(ReservationEndDate), () => Required(ReservationEndDate) ?? CheckDate(ReservationEndDate));
        Rule(ReservationStep, nameof(ReservationCost), () => CheckAmount(ReservationCost));
    }

    public IReadOnlyList<string> KindNames => CustomerKinds.Names;

    public int KindIndex
    {
        get => _kindIndex;
        set
        {
            if (!SetField(ref _kindIndex, Math.Clamp(value, 0, CustomerKinds.Names.Count - 1))) return;
            OnPropertyChanged(nameof(Kind));
            OnPropertyChanged(nameof(LicenseSlotText));
        }
    }

    public CustomerKind Kind
    {
        get => (CustomerKind)KindIndex;
        set => KindIndex = (int)value;
    }

    /// <summary>What goes into Betterway's license slot for this kind of customer.</summary>
    public string LicenseSlotText => Kind switch
    {
        CustomerKind.Business => "למסמך הרשיון יישלח צילום פרופיל העסק (קישור לקוח / Ctrl+V).",
        CustomerKind.Tourist => "למסמך הרשיון יישלחו רשיון + דרכון + עמוד אימייל.",
        _ => "למסמך הרשיון יישלח רשיון הנהיגה.",
    };

    public string FirstName { get => _firstName; set => SetField(ref _firstName, value ?? string.Empty); }
    public string LastName { get => _lastName; set => SetField(ref _lastName, value ?? string.Empty); }

    /// <summary>Which fine is being transferred, and its place in the queue.</summary>
    public string TransferText
    {
        get => _transferText;
        set
        {
            if (!SetField(ref _transferText, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(TransferVisibility));
            OnPropertyChanged(nameof(NoReportVisibility));
        }
    }

    public Visibility NoReportVisibility => TransferText.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility TransferVisibility => TransferText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Guesses the customer kind and splits the name, after the details were loaded.</summary>
    public void GuessCustomer()
    {
        Kind = CustomerKinds.Guess(DriverId, PassportLink);
        (FirstName, LastName) = CustomerKinds.SplitName(AccountFullName, Kind);
    }

    /// <summary>
    /// The rental Betterway gets: from the contract/reservation start to its end, extended to just after the fine
    /// when the fine is later (as Create Driver does).
    /// </summary>
    public (DateTime Start, DateTime End) RentalFor(DateTime fineTime)
    {
        var start = DateInputParser.Parse(ReportStartDate);
        var end = DateInputParser.Parse(ReservationEndDate);
        return (start, fineTime <= end ? end : DateInputParser.UpperRound(fineTime));
    }

    public TransferSubmission ToTransfer(ExternalReport report, string brand)
    {
        var (start, end) = RentalFor(report.DateTaken);
        return new TransferSubmission(report, ToSubmission(brand), ToReservation(brand), Kind,
            FirstName.Trim(), LastName.Trim(), start, end);
    }

    public override void ClearFields(bool keepUrl = false)
    {
        base.ClearFields(keepUrl);
        FirstName = LastName = string.Empty;
        KindIndex = 0;
    }
}
