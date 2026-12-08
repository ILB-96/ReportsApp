using Reports.Services.BetterwayExternal;
using Reports.Services.Drivers;
using Reports.Services.Reservation;

namespace Reports.Services.Transfer;

/// <summary>Decides which document goes into the license slot and how the ID is sent.</summary>
public enum CustomerKind
{
    /// <summary>Israeli private customer: the Israeli license; ID number.</summary>
    Israeli,
    /// <summary>From abroad: license + passport + email page; passport number.</summary>
    Tourist,
    /// <summary>A company: a pasted screenshot of its profile; company number (ח.פ.).</summary>
    Business,
}

public static class CustomerKinds
{
    public static readonly IReadOnlyList<string> Names = ["פרטי ישראלי", "תייר", "עסקי"];

    public static string Name(CustomerKind kind) => Names[(int)kind];

    /// <summary>
    /// A first guess from the customer's ID: a company number (ח.פ. starts with 5) is business; an ID that
    /// isn't 9 digits or a passport link is a tourist; otherwise Israeli. The user can change it.
    /// </summary>
    public static CustomerKind Guess(string? id, string? passportLink)
    {
        var digits = new string((id ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 9 && digits[0] == '5') return CustomerKind.Business;
        if (!string.IsNullOrWhiteSpace(passportLink)) return CustomerKind.Tourist;
        var idText = (id ?? "").Trim();
        if (idText.Length > 0 && (digits.Length != idText.Length || digits.Length is < 5 or > 9)) return CustomerKind.Tourist;
        return CustomerKind.Israeli;
    }

    /// <summary>"First Last…" → first word, the rest; a company keeps its whole name as the first name.</summary>
    public static (string First, string Last) SplitName(string fullName, CustomerKind kind)
    {
        var name = string.Join(' ', (fullName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (kind == CustomerKind.Business) return (name, "-");
        var space = name.IndexOf(' ');
        return space < 0 ? (name, "-") : (name[..space], name[(space + 1)..]);
    }
}

/// <summary>Everything the transfer needs: the fine, the reviewed customer form, and how to treat the customer.</summary>
public sealed record TransferSubmission(
    ExternalReport Report,
    DriverSubmission Customer,
    ReservationReceipt Reservation,
    CustomerKind Kind,
    string FirstName,
    string LastName,
    DateTime RentalStart,
    DateTime RentalEnd)
{
    /// <summary>Goto/Autotel back-office customers have a reservation; Goto Lease/Colmobil come from FlexOffice.</summary>
    public bool IsBackOffice => !string.IsNullOrWhiteSpace(Customer.ReservationNumber);
}

/// <summary>One document sent to Betterway: which field, the local file, its size.</summary>
public sealed record TransferDocument(string Field, string Label, string Path, long Bytes);

public sealed record TransferResult(
    ExternalApiResult Api,
    string AccountFolder,
    IReadOnlyList<TransferDocument> Documents,
    IReadOnlyList<string> Missing);
