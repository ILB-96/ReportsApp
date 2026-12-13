namespace Reports.Services.BetterwayExternal;

/// <summary>Where a fine was listed: the external API (transferred to a customer) or the website (a driver is created).</summary>
public enum ReportSource
{
    Api,
    Web,
}

/// <summary>A fine from <c>AwaitingReports</c> (or the website's search), tagged with the account that listed it.</summary>
public sealed class ExternalReport
{
    public ReportSource Source { get; set; } = ReportSource.Api;

    /// <summary>Website fines only: the profile whose list held it.</summary>
    public Reports.Services.BetterwayApi.BetterwayProfile? WebProfile { get; set; }

    /// <summary>Website fines only: "מזהה עיריה", the offender's ID or company number as the municipality has it.</summary>
    public string? MunicipalityId { get; set; }

    /// <summary>Website fines: who Betterway says the car belonged to at the fine ("לקוח", its TransferredTo).</summary>
    public string? CustomerName { get; set; }

    /// <summary>Website fines: the Betterway driver the fine is assigned to, if any.</summary>
    public string? DriverName { get; set; }

    public bool WasRejected { get; set; }
    public long Id { get; set; }
    public string? Status { get; set; }
    public decimal CurrentAmount { get; set; }
    public bool IsPaid { get; set; }
    public string? Municipality { get; set; }
    public string? PlateNumber { get; set; }
    public string? ReportNumber { get; set; }

    /// <summary>The fine time, as Betterway sends it (no time zone; Israel time).</summary>
    public DateTime DateTaken { get; set; }

    public decimal OriginalAmount { get; set; }
    public string? Address { get; set; }
    public string? Cause { get; set; }

    /// <summary>Not from Betterway: the account whose list held the fine (the transfer goes through it).</summary>
    public BetterwayAccount Account { get; set; }

    public string AccountName => BetterwayKeyStore.AccountName(Account);
    /// <summary>The service (Betterway profile) the fine came from: the driver is created there.</summary>
    public string ServiceType => Account switch
    {
        BetterwayAccount.Autotel => "autotel",
        BetterwayAccount.Colmobil => "colmobil",
        BetterwayAccount.GotoLease => "lease",
        _ => "goto",
    };

    public string DateText => DateTaken.ToString("dd/MM/yyyy HH:mm");
    public string AmountText => $"₪{OriginalAmount:0.##}";
    public string RejectedText => WasRejected ? "נדחה" : "";

    /// <summary>The reason on one line (some municipalities send a whole paragraph).</summary>
    public string CauseText => string.Join(" ", (Cause ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

internal sealed class AwaitingReportsResponse
{
    public List<ExternalReport>? Reports { get; set; }
    public bool Success { get; set; }
    public int ResultCode { get; set; }
    public string? Message { get; set; }
}

public sealed class TransferredReport
{
    public long Id { get; set; }
    public string? Municipality { get; set; }
    public string? Status { get; set; }
    public string? TransferStatus { get; set; }
    public string? PlateNumber { get; set; }
    public string? ReportNumber { get; set; }
    public DateTime DateTaken { get; set; }
    public DateTime? TransferredDate { get; set; }
}

internal sealed class TransferredReportsResponse
{
    public List<TransferredReport>? Reports { get; set; }
    public bool Success { get; set; }
    public string? Message { get; set; }
}

/// <summary>The body of <c>SetTransferData/{reportId}</c>. Documents are base64 (PDF or image); null = not sent.</summary>
public sealed class TransferData
{
    public string CarNumber { get; set; } = "";
    public string DriverFirstName { get; set; } = "";
    public string DriverLastName { get; set; } = "";
    public string? DriverIDNumber { get; set; }
    public string? DriverPassportNumber { get; set; }
    public string DriverCity { get; set; } = "";
    public string? DriverStreet { get; set; }
    public string? DriverBuilding { get; set; }
    public string? DriverApartment { get; set; }
    public string? DriverEntry { get; set; }
    public string? DriverFloor { get; set; }
    public string DriverPostalCode { get; set; } = "";
    public string? DriverPOBox { get; set; }
    public string? DriverLicenseNumber { get; set; }
    public DateTime? DriverLicenseExpiration { get; set; }
    public string? DriverPhoneNumber { get; set; }
    public string? DriverMobilePhoneNumber { get; set; }
    public string? DriverEmail { get; set; }
    public string? DriverCountry { get; set; }
    public bool DriverIsFromAbroad { get; set; }
    public DateTime RentalContractStart { get; set; }
    public DateTime RentalContractEnd { get; set; }
    public int? VehicleManufactureYear { get; set; }
    public string? CarColor { get; set; }
    public string? CarManufacturer { get; set; }
    public string? CarModel { get; set; }
    public string? CustomerContractFirstPage { get; set; }
    public string? ContractTransferSignDoc { get; set; }
    public string? ContractPickUpForm { get; set; }
    public string? ContractReturnForm { get; set; }
    public string? ContractDriversLicense { get; set; }
}

/// <summary>Betterway's answer to a write call: success, or its reason in Hebrew.</summary>
public sealed record ExternalApiResult(bool Success, int Status, string Message, string RawBody);
