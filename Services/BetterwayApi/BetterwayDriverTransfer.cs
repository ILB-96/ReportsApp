using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Reports.Services.BetterwayExternal;
using Reports.Services.UI;

namespace Reports.Services.BetterwayApi;

public enum FineContractState
{
    /// <summary>No driver contract covers the fine yet: a driver (contract) is created as usual.</summary>
    None,
    /// <summary>A contract of this same driver already covers the fine: only the transfer is sent.</summary>
    SameDriver,
    /// <summary>Another driver's contract covers the fine: creating a contract would fail.</summary>
    OtherDriver,
    /// <summary>Betterway couldn't be read, or the contract's driver couldn't be identified.</summary>
    Unknown,
}

public sealed record FineContract(FineContractState State, string DriverName = "", string Note = "");

public interface IBetterwayDriverTransfer
{
    /// <summary>The driver contract that covers this website fine, compared with the driver about to be created.</summary>
    Task<FineContract> CheckContractAsync(ExternalReport report, string driverIdNumber, CancellationToken ct = default);

    /// <summary>
    /// Sends the fine's transfer <b>to its driver</b> (the website's "הפקת מסמכי הסבה" for drivers,
    /// <c>api/Drivers/TransferReports/ByIds</c>; not the customer transfer). Waits briefly for Betterway to link
    /// a new contract to the fine first. Returns whether it was sent and a short Hebrew note for the log.
    /// </summary>
    Task<(bool Sent, string Note)> SendToDriverAsync(ExternalReport report, CancellationToken ct = default);
}

/// <summary>
/// The driver side of a website fine: <c>GET api/Reports/{id}/DriverContract</c> (the contract covering the
/// fine) and the driver transfer. Read loosely, by property name; only names and status codes are logged.
/// </summary>
public sealed class BetterwayDriverTransfer(HttpClient http, IBetterwayTokenProvider tokenProvider) : IBetterwayDriverTransfer
{
    private static int _shapeLogged;

    public async Task<FineContract> CheckContractAsync(ExternalReport report, string driverIdNumber, CancellationToken ct = default)
    {
        if (report.WebProfile is not { } profile) return new FineContract(FineContractState.Unknown, Note: "לא דוח מאתר Betterway");
        try
        {
            var token = await tokenProvider.GetBearerTokenAsync(ct);
            using var contract = await GetContractAsync(report.Id, profile, token, ct);
            if (contract is null) return new FineContract(FineContractState.None);

            var (idNumber, name, driverId) = DriverOf(contract.RootElement);
            if (idNumber.Length == 0 && driverId is { } id)
                (idNumber, name) = await DriverByIdAsync(id, profile, token, name, ct);

            if (idNumber.Length == 0 || Digits(driverIdNumber).Length == 0)
            {
                AppLog.Info($"Fine {report.Id}: a driver contract exists but its driver couldn't be compared.");
                return new FineContract(FineContractState.Unknown, name, "קיים חוזה נהג לדוח, אבל לא ניתן לזהות את הנהג שלו");
            }

            var same = Digits(idNumber).TrimStart('0') == Digits(driverIdNumber).TrimStart('0');
            AppLog.Info($"Fine {report.Id}: a driver contract exists ({(same ? "same driver" : "another driver")}).");
            return new FineContract(same ? FineContractState.SameDriver : FineContractState.OtherDriver, name);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, $"Reading the driver contract of fine {report.Id}");
            return new FineContract(FineContractState.Unknown, Note: "בדיקת חוזה הנהג ב-Betterway נכשלה");
        }
    }

    public async Task<(bool Sent, string Note)> SendToDriverAsync(ExternalReport report, CancellationToken ct = default)
    {
        if (report.WebProfile is not { } profile) return (false, "לא נשלח: לא דוח מאתר Betterway");
        try
        {
            var token = await tokenProvider.GetBearerTokenAsync(ct);

            // A contract created a moment ago may take Betterway a few seconds to link to the fine.
            var linked = false;
            for (var attempt = 0; attempt < 4 && !linked; attempt++)
            {
                if (attempt > 0) await Task.Delay(TimeSpan.FromSeconds(3), ct);
                using var contract = await GetContractAsync(report.Id, profile, token, ct);
                linked = contract is not null;
            }
            if (!linked)
            {
                AppLog.Info($"Driver transfer for fine {report.Id}: no driver contract linked yet, not sent.");
                return (false, "לא נשלח: הדוח עוד לא משויך לחוזה נהג");
            }

            using var request = NewRequest(HttpMethod.Post, "api/Drivers/TransferReports/ByIds", profile, token);
            request.Content = JsonContent.Create(new[] { report.Id });
            using var response = await http.SendAsync(request, ct);
            AppLog.Info($"Driver transfer for fine {report.Id}: HTTP {(int)response.StatusCode}");
            return response.IsSuccessStatusCode
                ? (true, "נשלחה הסבה לנהג")
                : (false, $"לא נשלח: Betterway החזיר שגיאה ({(int)response.StatusCode})");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, $"Driver transfer for fine {report.Id}");
            return (false, "לא נשלח: שגיאה בשליחה (פרטים ביומן)");
        }
    }

    /// <summary>The contract covering the fine, or null when there is none.</summary>
    private async Task<JsonDocument?> GetContractAsync(long reportId, BetterwayProfile profile, string token, CancellationToken ct)
    {
        using var request = NewRequest(HttpMethod.Get, $"api/Reports/{reportId}/DriverContract", profile, token);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent) return null;
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"DriverContract: HTTP {(int)response.StatusCode}");

        var text = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(text) || text.Trim() == "null") return null;
        var doc = JsonDocument.Parse(text);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) { doc.Dispose(); return null; }
        LogShapeOnce(doc.RootElement);
        return doc;
    }

    private async Task<(string IdNumber, string Name)> DriverByIdAsync(long driverId, BetterwayProfile profile, string token,
        string name, CancellationToken ct)
    {
        using var request = NewRequest(HttpMethod.Get, $"api/Drivers/{driverId}", profile, token);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return ("", name);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var (idNumber, driverName, _) = DriverOf(doc.RootElement);
        return (idNumber, driverName.Length > 0 ? driverName : name);
    }

    /// <summary>
    /// The driver in a contract: the first object (the contract itself or a nested one such as Driver) that
    /// carries an ID number, its name, and the driver's Betterway id when only that is given.
    /// </summary>
    private static (string IdNumber, string Name, long? DriverId) DriverOf(JsonElement e)
    {
        string Text(JsonElement o, params string[] names)
        {
            foreach (var n in names)
                if (Prop(o, n) is { } v && v.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                    return (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText())?.Trim() ?? "";
            return "";
        }

        string NameOf(JsonElement o)
        {
            var name = Text(o, "Name", "FullName", "DriverName");
            if (name.Length > 0) return name;
            return $"{Text(o, "FirstName")} {Text(o, "LastName")}".Trim();
        }

        foreach (var key in new[] { "Driver", "Employee", "ContractOwner", "Owner" })
        {
            if (Prop(e, key) is not { ValueKind: JsonValueKind.Object } inner) continue;
            var idNumber = Text(inner, "IdNumber", "IdentityNumber", "DriverIdNumber");
            long? id = long.TryParse(Text(inner, "Id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
            if (idNumber.Length > 0 || id is not null) return (idNumber, NameOf(inner), id);
        }

        var topId = Text(e, "DriverIdNumber", "IdNumber");
        long? driverId = long.TryParse(Text(e, "DriverId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : null;
        return (topId, NameOf(e), driverId);
    }

    private static JsonElement? Prop(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        foreach (var p in e.EnumerateObject())
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind != JsonValueKind.Null)
                return p.Value;
        return null;
    }

    private static void LogShapeOnce(JsonElement e)
    {
        if (Interlocked.Exchange(ref _shapeLogged, 1) == 1) return;
        static string Kinds(JsonElement o) => string.Join(", ", o.EnumerateObject().Select(p => $"{p.Name}:{p.Value.ValueKind}"));
        var nested = e.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Object)
            .Select(p => $"{p.Name}{{{Kinds(p.Value)}}}");
        AppLog.Info($"Betterway DriverContract fields: {Kinds(e)}; nested: {string.Join("; ", nested)}");
    }

    private static HttpRequestMessage NewRequest(HttpMethod method, string path, BetterwayProfile profile, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Profile-Id", ((int)profile).ToString(CultureInfo.InvariantCulture));
        return request;
    }

    private static string Digits(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());
}
