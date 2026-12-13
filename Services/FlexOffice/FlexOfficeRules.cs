using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Reports.Services.FlexOffice;

/// <summary>A document attached to a FlexOffice subscription.</summary>
/// <param name="TypeName">"customerContract", "inspection", "document", …</param>
/// <param name="NiceName">The name FlexOffice shows and downloads as, e.g. "inspection - 24-12-2025 - מסירה 418-72-604 Hebrew".</param>
/// <param name="StoragePath">The storage id passed to <c>api/storage</c>.</param>
/// <param name="Description">e.g. "מסירה 418-72-604 Hebrew".</param>
public sealed record FlexDocument(string TypeName, string NiceName, string StoragePath, string Description, DateTime AddedDate)
{
    /// <summary>The file name in Downloads, as Chrome saves it.</summary>
    public string FileName
    {
        get
        {
            var extension = Path.GetExtension(StoragePath);
            if (string.IsNullOrEmpty(extension)) extension = ".pdf";
            var name = NiceName.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? NiceName : NiceName + extension;
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }
    }
}

/// <param name="CrmAccountLink">The customer's CRM account link (the same one pasted into a case by hand).</param>
/// <param name="Store">"B2B", "B2C" or "GotoLease-B2B".</param>
public sealed record FlexSubscription(
    string Id,
    string OrderType,
    DateTime? StartDate,
    DateTime? ExpectedEndDate,
    IReadOnlyList<FlexDocument> Documents,
    string CrmAccountLink = "",
    string Store = "",
    string CustomerName = "")
{
    /// <summary>"FlexLease Colmobil by GoTo" → Colmobil; "Basic Lease" → business lease.</summary>
    public bool? IsColmobil => FlexOfficeRules.IsColmobilOrder(OrderType);
}

/// <summary>One line of a car's subscription history (<c>api/vehicles/get</c> → <c>subscriptionList</c>).</summary>
public sealed record FlexVehicleSubscription(
    string Id,
    string Store,
    string OrderType,
    string Status,
    DateTime? Start,
    DateTime? End,
    DateTime? Delivery,
    string CustomerName)
{
    public bool IsBusiness => !Store.Equals("B2C", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A subscription in which this car was with the customer at the fine's time.</summary>
public sealed record SubscriptionMatch(FlexVehicleSubscription Subscription, VehiclePeriod Period);

/// <summary>One line of the subscription's audit (history).</summary>
public sealed record FlexAuditEntry(DateTime Time, string Label);

/// <summary>When a car was with the customer: from its handover (pickup inspection) to its return
/// (delivery inspection). <see cref="End"/> is null while the car is still with the customer.</summary>
public sealed record VehiclePeriod(string Plate, DateTime Start, DateTime? End)
{
    public bool Contains(DateTime time) => time >= Start && (End is null || time <= End);
}

/// <summary>The handover/return forms for one car (the contract is chosen by its content, see <see cref="FlexOfficeRules.ChooseContract"/>).</summary>
public sealed record FlexDocumentChoice(FlexDocument? Pickup, FlexDocument? Return);

/// <summary>A contract downloaded for checking, with the plates found in its text.</summary>
public sealed record ScannedContract(FlexDocument Document, string LocalPath, IReadOnlyList<string> Plates);

public enum ContractMatch
{
    /// <summary>The contract names this car.</summary>
    ByPlate,

    /// <summary>No contract names this car; this one names no car at all and is the closest to the handover.</summary>
    NoPlateClosestToHandover,

    /// <summary>Nothing suitable: every contract names a different car (or there are none).</summary>
    NotFound,
}

/// <summary>What the Create Driver page will download when the driver is created.</summary>
public sealed record FlexDownloadPlan(
    string SubscriptionId,
    string Plate,
    VehiclePeriod Period,
    DateTime? FineTime,
    FlexDocument? Pickup,
    FlexDocument? Return,
    IReadOnlyList<FlexDocument> Contracts);

/// <summary>
/// Pure rules over FlexOffice data (no I/O), so they can be tested on captured examples.
/// FlexOffice's naming is from the office's point of view: a "pickup" inspection is the car going
/// out to the customer (מסירה); a "delivery" inspection is the car coming back (החזרה).
/// </summary>
public static partial class FlexOfficeRules
{
    /// <summary>
    /// The period the car with <paramref name="plate"/> was with the customer. When the car was handed
    /// over more than once, the period containing <paramref name="fineTime"/> wins, else the latest.
    /// </summary>
    public static VehiclePeriod? PeriodFor(string plate, IEnumerable<FlexAuditEntry> audit, DateTime? fineTime = null)
    {
        var plateDigits = Digits(plate);
        if (plateDigits.Length == 0) return null;

        var periods = new List<VehiclePeriod>();
        VehiclePeriod? open = null;

        foreach (var entry in audit.OrderBy(e => e.Time))
        {
            var match = InspectionRegex().Match(entry.Label);
            if (!match.Success || Digits(match.Groups["plate"].Value) != plateDigits) continue;

            if (match.Groups["kind"].Value.Equals("pickup", StringComparison.OrdinalIgnoreCase))
            {
                if (open is not null) periods.Add(open);   // handed over again without a recorded return
                open = new VehiclePeriod(FormatPlate(match.Groups["plate"].Value), entry.Time, null);
            }
            else if (open is not null)
            {
                periods.Add(open with { End = entry.Time });
                open = null;
            }
        }

        if (open is not null) periods.Add(open);
        if (periods.Count == 0) return null;

        return (fineTime is { } t ? periods.LastOrDefault(p => p.Contains(t)) : null) ?? periods[^1];
    }

    /// <summary>
    /// Pickup/return forms: the plate's מסירה/החזרה inspections closest to the handover/return, Hebrew
    /// version preferred. No return form while the car is still with the customer.
    /// </summary>
    public static FlexDocumentChoice ChooseDocuments(VehiclePeriod period, IReadOnlyList<FlexDocument> documents)
    {
        var pickup = ClosestInspection(documents, PickupWords, period.Plate, period.Start);
        var ret = period.End is { } end ? ClosestInspection(documents, ReturnWords, period.Plate, end) : null;
        return new FlexDocumentChoice(pickup, ret);
    }

    /// <summary>All the subscription's contracts, newest first.</summary>
    public static IReadOnlyList<FlexDocument> Contracts(IReadOnlyList<FlexDocument> documents) =>
        documents
            .Where(d => d.TypeName.Equals("customerContract", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d => d.AddedDate)
            .ToList();

    /// <summary>
    /// The contract for this car, decided by what the contracts say (FlexOffice doesn't link contracts to cars):
    /// <list type="number">
    /// <item>Contracts that name this plate: the newest one created up to the fine (the one in force then);
    /// if all were created later, the earliest of them.</item>
    /// <item>Otherwise, among contracts that name <b>no</b> plate: the one created closest to the handover.
    /// A contract that names a different car is never used.</item>
    /// </list>
    /// </summary>
    public static (ScannedContract? Contract, ContractMatch Match) ChooseContract(
        string plate, VehiclePeriod period, DateTime? fineTime, IReadOnlyList<ScannedContract> scanned)
    {
        var withPlate = scanned.Where(s => s.Plates.Any(p => SamePlate(p, plate))).ToList();
        if (withPlate.Count > 0)
        {
            // The contract in force at the fine: created no later than the fine (or the car's return).
            var cutoff = fineTime ?? period.End;
            var chosen = withPlate.Where(s => cutoff is null || s.Document.AddedDate <= cutoff).MaxBy(s => s.Document.AddedDate)
                         ?? withPlate.MinBy(s => s.Document.AddedDate);
            return (chosen, ContractMatch.ByPlate);
        }

        // A contract created after the fine can't be the one the customer had then.
        var latestAllowed = fineTime ?? period.End;
        var withoutPlate = scanned
            .Where(s => s.Plates.Count == 0)
            .Where(s => latestAllowed is null || s.Document.AddedDate <= latestAllowed)
            .MinBy(s => Math.Abs((s.Document.AddedDate - period.Start).TotalMinutes));
        return withoutPlate is null ? (null, ContractMatch.NotFound) : (withoutPlate, ContractMatch.NoPlateClosestToHandover);
    }

    /// <summary>The car's subscriptions worth checking for a fine: the ones that started by the fine's day.</summary>
    public static IReadOnlyList<FlexVehicleSubscription> SubscriptionCandidates(
        IEnumerable<FlexVehicleSubscription> history, DateTime fineTime) =>
        history
            .Where(s => (s.Delivery ?? s.Start) is not { } from || from <= fineTime.AddDays(1))
            .DistinctBy(s => s.Id)
            .ToList();

    /// <summary>
    /// The subscriptions whose audit shows this car with the customer at <paramref name="fineTime"/>
    /// (handover before the fine, no return before it). The audit decides, because the car's history
    /// often has no return date even for ended subscriptions.
    /// </summary>
    public static IReadOnlyList<SubscriptionMatch> MatchSubscriptions(
        string plate, DateTime fineTime,
        IEnumerable<(FlexVehicleSubscription Subscription, IReadOnlyList<FlexAuditEntry> Audit)> checkedSubscriptions) =>
        checkedSubscriptions
            .Select(c => (c.Subscription, Period: PeriodFor(plate, c.Audit, fineTime)))
            .Where(c => c.Period is not null && c.Period.Contains(fineTime))
            .Select(c => new SubscriptionMatch(c.Subscription, c.Period!))
            .ToList();

    public static bool? IsColmobilOrder(string? orderType) =>
        string.IsNullOrWhiteSpace(orderType) ? null : orderType.Contains("Colmobil", StringComparison.OrdinalIgnoreCase);

    /// <summary>Plates written like "358-43-004" or "35843004" in a PDF's text.</summary>
    public static IReadOnlyList<string> FindPlates(string text) =>
        PlateInTextRegex().Matches(text).Select(m => m.Value).Distinct().ToList();

    /// <summary>Same plate by digits; also accepts the dash-groups in reverse order (right-to-left PDF text).</summary>
    public static bool SamePlate(string a, string b)
    {
        var target = Digits(b);
        if (target.Length == 0) return false;
        if (Digits(a) == target) return true;
        var groups = a.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return groups.Length > 1 && Digits(string.Concat(groups.Reverse())) == target;
    }

    /// <summary>Audit times are Israel local time; CRM gives UTC.</summary>
    public static DateTime UtcToIsrael(DateTime utc)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Israel Standard Time");
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        }
        catch (TimeZoneNotFoundException)
        {
            return utc.ToLocalTime();
        }
    }

    /// <summary>The form's date format.</summary>
    public static string FormatForForm(DateTime time) => time.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    // Forms are named in Hebrew ("מסירה 870-23-703") or English ("Pickup 870-23-703 English").
    private static readonly string[] PickupWords = ["מסירה", "pickup", "pick up", "pick-up"];
    private static readonly string[] ReturnWords = ["החזרה", "return", "delivery"];

    private static FlexDocument? ClosestInspection(IReadOnlyList<FlexDocument> documents, string[] kindWords, string plate, DateTime near)
    {
        var plateDigits = Digits(plate);
        return documents
            .Where(d => d.TypeName.Equals("inspection", StringComparison.OrdinalIgnoreCase)
                        && kindWords.Any(w => d.Description.Contains(w, StringComparison.OrdinalIgnoreCase))
                        && HasPlate(d.Description, plateDigits))
            .OrderBy(d => Math.Abs((d.AddedDate - near).TotalMinutes) > 24 * 60)   // same day first
            .ThenByDescending(d => d.Description.Contains("Hebrew", StringComparison.OrdinalIgnoreCase))
            .ThenBy(d => d.Description.Contains("English", StringComparison.OrdinalIgnoreCase))   // the Hebrew copy first
            .ThenBy(d => Math.Abs((d.AddedDate - near).TotalMinutes))
            .FirstOrDefault();
    }

    private static string FormatPlate(string plate) => plate.Trim();

    /// <summary>The text names this plate (other numbers in it, like a date, don't matter).</summary>
    private static bool HasPlate(string text, string plateDigits) =>
        plateDigits.Length > 0 &&
        (Digits(text) == plateDigits || PlateInTextRegex().Matches(text).Any(m => Digits(m.Value) == plateDigits));

    private static string Digits(string? s) => new((s ?? string.Empty).Where(char.IsDigit).ToArray());

    [GeneratedRegex(@"(?<![\d-])\d{2,3}-\d{2,3}-\d{2,3}(?![\d-])")]
    private static partial Regex PlateInTextRegex();

    // "Create pickup Inspection: 318-27-204" / "Create delivery Inspection: 318-27-204"
    [GeneratedRegex(@"^\s*Create\s+(?<kind>pickup|delivery)\s+Inspection\s*:\s*(?<plate>[\d-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex InspectionRegex();
}
