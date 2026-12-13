using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Reports.Services.UI;

namespace Reports.Services.BetterwayExternal;

public interface IBetterwayExternalClient
{
    /// <summary>Fines waiting for transfer in one account (with the municipality-rejected ones when asked).</summary>
    Task<IReadOnlyList<ExternalReport>> GetAwaitingReportsAsync(BetterwayAccount account, bool includeRejected, CancellationToken ct = default);

    /// <summary>
    /// Waiting fines of every account that has keys, newest first. Accounts that fail are skipped and named
    /// in <c>Problems</c> (Hebrew), so one bad key doesn't hide the others.
    /// </summary>
    Task<(IReadOnlyList<ExternalReport> Reports, IReadOnlyList<string> Problems)> GetAllAwaitingReportsAsync(bool includeRejected, CancellationToken ct = default);

    /// <summary>A fine by Betterway's report ID or by its report number, in any account (rejected included).</summary>
    Task<ExternalReport?> FindReportAsync(string idOrNumber, CancellationToken ct = default);

    Task<ExternalApiResult> SetTransferDataAsync(BetterwayAccount account, long reportId, TransferData data, CancellationToken ct = default);

    Task<IReadOnlyList<TransferredReport>> GetTransferredReportsAsync(BetterwayAccount account, DateTime from, DateTime to, CancellationToken ct = default);
}

/// <summary>
/// Betterway's external API for leasing companies (V3): ApiKey/ApiSecret headers per account, sandbox or
/// production by the user's choice (<see cref="BetterwayKeyStore"/>).
/// </summary>
public sealed class BetterwayExternalClient(HttpClient http, BetterwayKeyStore keys) : IBetterwayExternalClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<IReadOnlyList<ExternalReport>> GetAwaitingReportsAsync(BetterwayAccount account, bool includeRejected, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Get, account,
            $"api/ExternalUser/V3/AwaitingReports?includerejected={(includeRejected ? "true" : "false")}");
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new UserFacingException(Problem(account, (int)response.StatusCode, body));

        var parsed = JsonSerializer.Deserialize<AwaitingReportsResponse>(body, JsonOptions);
        if (parsed is null || !parsed.Success)
            throw new UserFacingException($"{BetterwayKeyStore.AccountName(account)}: {parsed?.Message ?? "תשובה לא צפויה מ-Betterway"}");

        var reports = parsed.Reports ?? [];
        foreach (var r in reports) r.Account = account;
        return reports;
    }

    public async Task<(IReadOnlyList<ExternalReport> Reports, IReadOnlyList<string> Problems)> GetAllAwaitingReportsAsync(bool includeRejected, CancellationToken ct = default)
    {
        var accounts = keys.ConfiguredAccounts();
        if (accounts.Count == 0)
            throw new UserFacingException("אין מפתחות Betterway. הוסף אותם במסך מפתחות Betterway.");

        var tasks = accounts.Select(async a =>
        {
            try { return (Reports: await GetAwaitingReportsAsync(a, includeRejected, ct), Problem: (string?)null); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppLog.Error(ex, $"Betterway AwaitingReports ({a})");
                return (Reports: (IReadOnlyList<ExternalReport>)[], Problem: ex is UserFacingException ? ex.Message : $"{BetterwayKeyStore.AccountName(a)}: {ex.Message}");
            }
        });
        var results = await Task.WhenAll(tasks);
        var reports = results.SelectMany(r => r.Reports).OrderByDescending(r => r.DateTaken).ToList();
        var problems = results.Where(r => r.Problem is not null).Select(r => r.Problem!).ToList();
        AppLog.Info($"Betterway awaiting reports ({keys.Environment}, rejected {includeRejected}): {reports.Count} from {accounts.Count - problems.Count}/{accounts.Count} account(s)");
        return (reports, problems);
    }

    public async Task<ExternalReport?> FindReportAsync(string idOrNumber, CancellationToken ct = default)
    {
        var wanted = new string(idOrNumber.Where(char.IsDigit).ToArray());
        if (wanted.Length == 0) return null;

        var (reports, problems) = await GetAllAwaitingReportsAsync(includeRejected: true, ct);
        var hit = reports.FirstOrDefault(r => r.Id.ToString() == wanted)
                  ?? reports.FirstOrDefault(r => Digits(r.ReportNumber) == wanted);
        if (hit is null && problems.Count > 0)
            throw new UserFacingException($"הדוח לא נמצא, וחלק מהחשבונות לא נבדקו: {string.Join("; ", problems)}");
        return hit;
    }

    public async Task<ExternalApiResult> SetTransferDataAsync(BetterwayAccount account, long reportId, TransferData data, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Post, account, $"api/ExternalUser/V3/SetTransferData/{reportId}");
        request.Content = JsonContent.Create(data, options: JsonOptions);
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        var (success, message) = ReadResult(body);
        var ok = response.IsSuccessStatusCode && success != false;
        AppLog.Info($"Betterway SetTransferData ({keys.Environment}, {account}, report {reportId}): HTTP {(int)response.StatusCode}, " +
                    $"success {ok}{(string.IsNullOrEmpty(message) ? "" : $", message: {message}")}");
        return new ExternalApiResult(ok, (int)response.StatusCode,
            ok ? message ?? "" : message ?? Problem(account, (int)response.StatusCode, body), body);
    }

    public async Task<IReadOnlyList<TransferredReport>> GetTransferredReportsAsync(BetterwayAccount account, DateTime from, DateTime to, CancellationToken ct = default)
    {
        using var request = NewRequest(HttpMethod.Post, account, "api/ExternalUser/V3/TransferredReports");
        request.Content = JsonContent.Create(new { FromDate = from, ToDate = to }, options: JsonOptions);
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new UserFacingException(Problem(account, (int)response.StatusCode, body));
        return JsonSerializer.Deserialize<TransferredReportsResponse>(body, JsonOptions)?.Reports ?? [];
    }

    private HttpRequestMessage NewRequest(HttpMethod method, BetterwayAccount account, string path)
    {
        var key = keys.Get(account)
                  ?? throw new UserFacingException($"אין מפתח Betterway לפרופיל {BetterwayKeyStore.AccountName(account)} ({keys.Environment}).");
        var request = new HttpRequestMessage(method, new Uri(keys.BaseAddress, path));
        request.Headers.Add("ApiKey", key.Key);
        request.Headers.Add("ApiSecret", key.Secret);
        return request;
    }

    /// <summary>Reads Success + Message, or the two error shapes (ErrorMessage; Message + ModelState).</summary>
    internal static (bool? Success, string? Message) ReadResult(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return (null, null);
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return (null, null);

            bool? success = null;
            string? message = null;
            var details = new StringBuilder();
            foreach (var p in root.EnumerateObject())
            {
                if (p.NameEquals("Success") && p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    success = p.Value.GetBoolean();
                else if ((p.NameEquals("Message") || p.NameEquals("ErrorMessage")) && p.Value.ValueKind == JsonValueKind.String)
                    message ??= p.Value.GetString();
                else if (p.NameEquals("ModelState") && p.Value.ValueKind == JsonValueKind.Object)
                    foreach (var field in p.Value.EnumerateObject())
                    foreach (var e in field.Value.EnumerateArray())
                        details.Append(' ').Append(e.GetString());
            }

            if (details.Length > 0) message = $"{message}{details}".Trim();
            return (success, message);
        }
        catch (JsonException)
        {
            return (null, body.Length > 200 ? body[..200] : body);
        }
    }

    private static string Problem(BetterwayAccount account, int status, string body)
    {
        var name = BetterwayKeyStore.AccountName(account);
        if (status == 401)
            return $"{name}: Betterway דחה את המפתח (401). בדוק את המפתח והסיסמא, ושכתובת ה-IP מאושרת.";
        var (_, message) = ReadResult(body);
        return $"{name}: Betterway החזיר שגיאה {status}{(string.IsNullOrWhiteSpace(message) ? "" : $": {message}")}";
    }

    private static string Digits(string? s) => new((s ?? "").Where(char.IsDigit).ToArray());
}
