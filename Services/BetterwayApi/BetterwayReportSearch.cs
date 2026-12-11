using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using Reports.Services.BetterwayExternal;
using Reports.Services.UI;

namespace Reports.Services.BetterwayApi;

public interface IBetterwayReportSearch
{
    /// <summary>
    /// The fines in Betterway's "מסמכים חסרים להסבה" tab (missing documents for transfer), in all four profiles,
    /// through the website API with the user's session. Rejected fines are kept only when asked.
    /// </summary>
    Task<(IReadOnlyList<ExternalReport> Reports, IReadOnlyList<string> Problems)> GetMissingDocumentReportsAsync(
        bool includeRejected, CancellationToken ct = default);
}

/// <summary>
/// <c>POST api/Reports/Search</c> with the filters the website's own tab sends
/// (CanBeTransferred, IgnoreDoubleFineForTransfer, IgnoreExceptionsForTransfer, IsNotMine, IsPaid=false).
/// Items are read loosely (by property name), since the website API has no published contract.
/// Only property names and counts are logged — never values.
/// </summary>
public sealed class BetterwayReportSearch(HttpClient http, IBetterwayTokenProvider tokenProvider) : IBetterwayReportSearch
{
    private const int PageSize = 100;
    private const int MaxPages = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static bool _shapeLogged;
    private Dictionary<int, string>? _statusNames;

    public async Task<(IReadOnlyList<ExternalReport> Reports, IReadOnlyList<string> Problems)> GetMissingDocumentReportsAsync(
        bool includeRejected, CancellationToken ct = default)
    {
        var token = await tokenProvider.GetBearerTokenAsync(ct).ConfigureAwait(false);
        _statusNames ??= await LoadStatusNamesAsync(token, ct).ConfigureAwait(false);

        var profiles = Enum.GetValues<BetterwayProfile>();
        var results = await Task.WhenAll(profiles.Select(p => LoadProfileAsync(p, token, ct))).ConfigureAwait(false);

        var problems = results.Where(r => r.Problem is not null).Select(r => r.Problem!).ToList();
        var all = results.SelectMany(r => r.Reports).ToList();
        var shown = all.Where(r => includeRejected || !r.WasRejected)
            .OrderByDescending(r => r.DateTaken)
            .ToList();

        AppLog.Info($"Betterway web fines: {all.Count} loaded ({all.Count(r => r.WasRejected)} rejected), {shown.Count} shown, " +
                    string.Join(", ", results.Select(r => $"{r.Profile}={r.Reports.Count}{(r.Problem is null ? "" : " (failed)")}")));
        return (shown, problems);
    }

    private async Task<(BetterwayProfile Profile, List<ExternalReport> Reports, string? Problem)> LoadProfileAsync(
        BetterwayProfile profile, string token, CancellationToken ct)
    {
        var reports = new List<ExternalReport>();
        var seen = new HashSet<long>();
        try
        {
            for (var page = 1; page <= MaxPages; page++)
            {
                var body = new
                {
                    PageSize,
                    PageNumber = page,
                    SortedBy = "DateTaken",
                    IsAscending = false,
                    ResultType = 1,
                    CanBeTransferred = true,
                    IgnoreDoubleFineForTransfer = true,
                    IgnoreExceptionsForTransfer = true,
                    IsNotMine = true,
                    IsPaid = false,
                };

                using var request = new HttpRequestMessage(HttpMethod.Post, "api/Reports/Search");
                request.Content = JsonContent.Create(body, options: JsonOptions);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                request.Headers.Add("Profile-Id", ((int)profile).ToString(CultureInfo.InvariantCulture));

                using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    AppLog.Info($"Betterway web fines ({profile}, page {page}): HTTP {(int)response.StatusCode}");
                    return (profile, reports, $"{ProfileName(profile)}: טעינת הדוחות נכשלה (HTTP {(int)response.StatusCode}).");
                }

                using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
                var root = doc.RootElement;
                var items = root.ValueKind == JsonValueKind.Array ? root
                    : root.TryGetProperty("Items", out var it) && it.ValueKind == JsonValueKind.Array ? it
                    : default;
                if (items.ValueKind != JsonValueKind.Array) break;

                // TotalResults isn't the whole list (it came back as one page), so page until a page is empty,
                // short, or brings nothing new.
                var count = 0;
                var added = 0;
                foreach (var item in items.EnumerateArray())
                {
                    LogShapeOnce(item, profile);
                    var report = ToReport(item, profile);
                    count++;
                    if (report.Id != 0 && !seen.Add(report.Id)) continue;
                    reports.Add(report);
                    added++;
                }

                if (count < PageSize || added == 0) break;
            }
            return (profile, reports, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Info($"Betterway web fines ({profile}) failed: {ex.GetType().Name}");
            return (profile, reports, $"{ProfileName(profile)}: טעינת הדוחות נכשלה ({ex.Message}).");
        }
    }

    /// <summary>The transfer status names (an enum list, no customer data): value → name.</summary>
    private async Task<Dictionary<int, string>> LoadStatusNamesAsync(string token, CancellationToken ct)
    {
        var names = new Dictionary<int, string>();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/TransferStatuses?manualStatusOnly=false");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("Profile-Id", ((int)BetterwayProfile.Goto).ToString(CultureInfo.InvariantCulture));
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                AppLog.Info($"Betterway TransferStatuses: HTTP {(int)response.StatusCode}");
                return names;
            }
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return names;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.TryGetProperty("Value", out var v) && v.TryGetInt32(out var value))
                    names[value] = Str(e, "Text", "Name", "Description") ?? value.ToString(CultureInfo.InvariantCulture);
            }
            AppLog.Info("Betterway TransferStatuses: " + string.Join(", ", names.Select(kv => $"{kv.Key}={kv.Value}")));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Info($"Betterway TransferStatuses failed: {ex.GetType().Name}");
        }
        return names;
    }

    private ExternalReport ToReport(JsonElement e, BetterwayProfile profile)
    {
        var statusValue = Int(e, "TransferStatus");
        var statusText = Str(e, "TransferDisplayStatus")
                         ?? (statusValue is { } sv && _statusNames?.TryGetValue(sv, out var name) == true ? name : Str(e, "TransferStatus"));
        // Rejected: the customer or the driver transfer was refused (a reference/reason, or a "נדחה" status).
        var driverStatus = Str(e, "DriverTransferStatus");
        var rejected = (statusText?.Contains("נדח") ?? false) || (driverStatus?.Contains("נדח") ?? false) ||
                       !string.IsNullOrWhiteSpace(Str(e, "TransferReference")) ||
                       !string.IsNullOrWhiteSpace(Str(e, "DriverTransferReference"));

        var original = Dec(e, "OriginalAmount") ?? Dec(e, "CurrentAmount") ?? 0;
        return new ExternalReport
        {
            Source = ReportSource.Web,
            WebProfile = profile,
            Account = AccountFor(profile),
            Id = Long(e, "Id") ?? 0,
            ReportNumber = Str(e, "ReportNumber"),
            MunicipalityId = Str(e, "MuniIdNumber"),
            CustomerName = Str(e, "TransferredTo"),
            DriverName = Str(e, "Driver"),
            PlateNumber = Str(e, "PlateNumber", "VehicleNumber"),
            DateTaken = Date(e, "DateTaken") ?? default,
            Municipality = Str(e, "Municipality", "MunicipalityName"),
            Address = Str(e, "Address"),
            Cause = Str(e, "Reason", "ReportCause", "Cause"),
            OriginalAmount = original,
            CurrentAmount = Dec(e, "CurrentAmount") ?? original,
            Status = driverStatus ?? statusText,
            WasRejected = rejected,
        };
    }

    public static BetterwayAccount AccountFor(BetterwayProfile profile) => profile switch
    {
        BetterwayProfile.Goto => BetterwayAccount.GotoMobility,
        BetterwayProfile.Autotel => BetterwayAccount.Autotel,
        BetterwayProfile.Colmobil => BetterwayAccount.Colmobil,
        BetterwayProfile.Lease => BetterwayAccount.GotoLease,
        _ => BetterwayAccount.GotoMobility,
    };

    private static string ProfileName(BetterwayProfile p) => BetterwayKeyStore.AccountName(AccountFor(p));

    /// <summary>Once per run: the property names and JSON kinds of one fine (no values), to check the mapping.</summary>
    private static void LogShapeOnce(JsonElement item, BetterwayProfile profile)
    {
        if (_shapeLogged || item.ValueKind != JsonValueKind.Object) return;
        _shapeLogged = true;
        AppLog.Info($"Betterway web fine fields ({profile}): " +
                    string.Join(", ", item.EnumerateObject().Select(p => $"{p.Name}:{p.Value.ValueKind}")));
    }

    // ---- loose readers: a value may be a string, a number, or an object with Name/Text/Value ----

    private static JsonElement? Prop(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v : null;

    private static string? Str(JsonElement e, params string[] names)
    {
        foreach (var name in names)
        {
            if (Prop(e, name) is not { } v) continue;
            var s = v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                JsonValueKind.Object => Str(v, "Name", "Text", "Display", "Value"),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(s)) return s.Trim();
        }
        return null;
    }

    private static int? Int(JsonElement e, string name) => Prop(e, name) switch
    {
        { ValueKind: JsonValueKind.Number } v when v.TryGetInt32(out var i) => i,
        { ValueKind: JsonValueKind.Object } v => Int(v, "Value"),
        _ => null,
    };

    private static long? Long(JsonElement e, string name) => Prop(e, name) switch
    {
        { ValueKind: JsonValueKind.Number } v when v.TryGetInt64(out var i) => i,
        { ValueKind: JsonValueKind.String } v when long.TryParse(v.GetString(), out var i) => i,
        _ => null,
    };

    private static decimal? Dec(JsonElement e, string name) => Prop(e, name) switch
    {
        { ValueKind: JsonValueKind.Number } v when v.TryGetDecimal(out var d) => d,
        { ValueKind: JsonValueKind.String } v when decimal.TryParse(v.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };

    private static DateTime? Date(JsonElement e, string name) => Prop(e, name) switch
    {
        { ValueKind: JsonValueKind.String } v when DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
        _ => null,
    };
}
