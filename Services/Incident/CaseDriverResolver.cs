using System.Text.Json;
using Reports.Services.Crm;
using Reports.Services.Email;
using Reports.Services.GotoTech;
using Reports.Services.UI;
using Reports.Utilities;

namespace Reports.Services.Incident;

/// <summary>A driver (CRM contact) of the customer's account.</summary>
public sealed record CaseDriver(Guid Id, string Name, string Email, string IdNumber, string DriverNumber, string License)
{
    public string Label => Email.Length == 0 ? Name : $"{Name}  ·  {Email}";
}

/// <summary>The account's drivers and the one chosen for the case (null when none, or when several and none matched).</summary>
public sealed record CaseDriverChoice(IReadOnlyList<CaseDriver> Drivers, CaseDriver? Chosen, string How);

/// <summary>
/// Picks the responsible driver for a car-sharing case: the account's only driver, or the one whose
/// ID / driver / license number appears in the back-office reservation.
/// </summary>
public sealed class CaseDriverResolver(ICrmBrandResolver brands, CrmEmailSender emails, GotoTechApiClient backOffice)
{
    private static bool _shapeLogged;

    public async Task<CaseDriverChoice> ResolveAsync(string crmUrl, string accountId, string? reservationNumber,
        CancellationToken ct = default)
    {
        var brand = brands.ServiceTypeFromUrl(crmUrl);
        IReadOnlyList<CaseDriver> drivers;
        using (var crm = emails.Connect(brand))
            drivers = await crm.GetAccountDriversAsync(accountId.Trim(), ct);

        if (drivers.Count == 0) return Log(new CaseDriverChoice(drivers, null, "none"));
        if (drivers.Count == 1) return Log(new CaseDriverChoice(drivers, drivers[0], "only driver"));

        var keys = await ReservationDriverKeysAsync(brand, reservationNumber, ct);
        var matches = drivers.Where(d => new[] { d.IdNumber, d.DriverNumber, d.License }
            .Any(v => v.Length >= 5 && (keys.Contains(v) || keys.Contains(v.TrimStart('0'))))).ToList();
        return Log(matches.Count == 1
            ? new CaseDriverChoice(drivers, matches[0], "reservation")
            : new CaseDriverChoice(drivers, null, keys.Count == 0 ? "several, no reservation data" : $"several, {matches.Count} matched"));
    }

    private static CaseDriverChoice Log(CaseDriverChoice c)
    {
        AppLog.Info($"Case driver: {c.Drivers.Count} driver(s) on the account, chosen: {(c.Chosen is null ? "none" : "yes")} ({c.How})");
        return c;
    }

    /// <summary>The digit values of the reservation's user/driver/customer fields (top level and one level down).</summary>
    private async Task<HashSet<string>> ReservationDriverKeysAsync(string brand, string? reservationNumber, CancellationToken ct)
    {
        var keys = new HashSet<string>();
        var number = (reservationNumber ?? "").Trim();
        if (number.Length == 0) return keys;
        BoRegion? region = brand.Contains("autotel", StringComparison.OrdinalIgnoreCase) ? BoRegion.Autotel
            : brand.Contains("goto", StringComparison.OrdinalIgnoreCase) ? BoRegion.Car2Go : null;
        if (region is null) return keys;

        try
        {
            var resp = await backOffice.GetReservationAsync(region.Value, number, ct);
            if (!resp.IsSuccess) return keys;
            var root = resp.DeserializeData<JsonElement>();
            if (root.ValueKind != JsonValueKind.Object) return keys;

            var used = new List<string>();
            Collect(root, "", keys, used, depth: 0);
            if (!_shapeLogged)
            {
                _shapeLogged = true;
                AppLog.Info($"Reservation driver fields: {(used.Count == 0 ? "none" : string.Join(", ", used))}");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, "Reading the reservation's driver");
        }
        return keys;
    }

    private static readonly string[] Hints = ["user", "driver", "customer", "member", "client", "identity", "idnumber", "tz", "license"];

    private static void Collect(JsonElement obj, string prefix, HashSet<string> keys, List<string> used, int depth)
    {
        foreach (var p in obj.EnumerateObject())
        {
            var name = p.Name.ToLowerInvariant();
            var hinted = Hints.Any(name.Contains) && !name.Contains("car") && !name.Contains("phone");
            if (p.Value.ValueKind == JsonValueKind.Object && depth == 0 && (hinted || name is "user" or "driver"))
            {
                Collect(p.Value, p.Name + ".", keys, used, depth + 1);
                continue;
            }
            if (!hinted && depth == 0) continue;
            var raw = p.Value.ValueKind switch
            {
                JsonValueKind.Number => p.Value.GetRawText(),
                JsonValueKind.String => p.Value.GetString() ?? "",
                _ => "",
            };
            var digits = raw.DigitsOnly();
            if (digits.Length < 5 || digits.Length != raw.Trim().Length) continue;
            keys.Add(digits.TrimStart('0'));
            keys.Add(digits);
            used.Add(prefix + p.Name);
        }
    }
}
