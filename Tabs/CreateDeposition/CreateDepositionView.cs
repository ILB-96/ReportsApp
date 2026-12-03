using System.Globalization;
using Reports.Services.Deposition;
using Reports.Services.Drivers;
using Reports.Utilities;
using Reports.ViewModels;

namespace Reports.Tabs.CreateDeposition;

public sealed class CreateDepositionView : DriverFormViewModel
{
    private static readonly string[] KnownServiceTypes = ["goto", "autotel", "colmobil", "lease"];

    private string _municipality = string.Empty;

    public CreateDepositionView()
    {
        // Only what the deposition document actually uses.
        Rule(DriverStep, nameof(AccountFullName), () => Required(AccountFullName));
        Rule(DriverStep, nameof(DriverId), () => Required(DriverId));
        Rule(DriverStep, nameof(CarLicense), () => Required(CarLicense));
        Rule(DriverStep, nameof(ReportNumber), () => Required(ReportNumber));
        Rule(DriverStep, nameof(Municipality), () => Required(Municipality));
        Rule(DriverStep, nameof(ServiceType), () => Required(ServiceType));
        Rule(DriverStep, nameof(ReportEndDate), () => CheckDate(ReportEndDate));

        Rule(ReservationStep, nameof(ReportStartDate), () => Required(ReportStartDate) ?? CheckDate(ReportStartDate));
        Rule(ReservationStep, nameof(ReservationEndDate), () => Required(ReservationEndDate) ?? CheckDate(ReservationEndDate));
    }

    public string Municipality { get => _municipality; set => SetField(ref _municipality, value ?? string.Empty); }

    /// <summary>False when the company name / ID would come out empty in the document.</summary>
    public bool HasKnownServiceType =>
        KnownServiceTypes.Contains(ServiceType.Trim().ToLowerInvariant());

    public override void FillFromDraft(CreateDriverDraft draft)
    {
        base.FillFromDraft(draft);
        Municipality = draft.ReportCity;
    }

    public override void ClearFields(bool keepUrl = false)
    {
        Municipality = string.Empty;
        base.ClearFields(keepUrl);
    }

    public DepositionData ToDeposition(string brand)
    {
        string companyName = ResolveCompanyName(ServiceType);
        string companyId =  ResolveCompanyId(ServiceType);
        
        return new DepositionData
        {
            Brand                = brand,
            Municipality         = FormatMunicipality(Municipality),
            ReportNumber         = ReportNumber,
            ReportDate           = ReportEndDate,
            CompanyName          = companyName,
            CompanyId            = companyId,
            ReservationNumber    = ReservationNumber,
            ReservationStartDate = FormatDateTime(ReportStartDate),
            ReservationEndDate   = FormatDateTime(ReservationEndDate),
            CarLicense           = CarLicense,
            AccountFullName      = AccountFullName,
            DriverId             = DriverId,
            Address              = BuildFullAddress()
        };
        
    }

    private static readonly string[] MunicipalityPrefixes =
    [
        "עיריית", "עירייה", "עיריה",
        "מועצה",
        "משטרת", "משטרה",
        "רשות"
    ];

    private static string FormatMunicipality(string? municipality)
    {
        var value = municipality?.Trim();

        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return MunicipalityPrefixes.Any(value.Contains)
            ? value
            : $"עיריית {value}";
    }
    private static string FormatDateTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        // DateInputParser understands dd/MM/yyyy (invariant TryParse would read it as MM/dd).
        return DateInputParser.TryParse(value, out var dt)
            ? dt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
            : value;
    }
    private string BuildFullAddress()
    {
        var street = $"{Address?.Trim()} {House?.Trim()}".Trim();

        var parts = new[] { street, City?.Trim() }
            .Where(p => !string.IsNullOrWhiteSpace(p));

        return string.Join(", ", parts);
    }
    private static string ResolveCompanyName(string serviceType) =>
        serviceType.Trim().ToLowerInvariant() switch
        {
            "goto"     => "גוטו גלובל מוביליטי בע\"מ",
            "autotel"  => "גוטו שיתוף רכבים טי.אל.וי",
            "colmobil" => "גוטו ביי כלמוביל שותפות מוגבלת",
            "lease"    => "גוטו ליס שותפות מוגבלת",
            _          => string.Empty
        };

    private static string ResolveCompanyId(string serviceType) =>
        serviceType.Trim().ToLowerInvariant() switch
        {
            "goto"     => "514145036",
            "autotel"  => "550268536",
            "colmobil" => "540341237",
            "lease"    => "540343647",
            _          => string.Empty
        };
}
