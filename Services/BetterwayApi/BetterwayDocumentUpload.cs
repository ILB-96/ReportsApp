using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Reports.Services.UI;
using Reports.Utilities;

namespace Reports.Services.BetterwayApi;

public enum BetterwayUploadStatus
{
    /// <summary>Uploaded now.</summary>
    Uploaded,

    /// <summary>Betterway already had a file there; left as is.</summary>
    AlreadyThere,

    /// <summary>No local file to upload.</summary>
    NoFile,

    /// <summary>The driver or the car's contract wasn't found in Betterway.</summary>
    NotFound,

    Failed,
}

/// <summary>What happened to the license (+ passport) and the contract.</summary>
public sealed record BetterwayUploadResult(
    BetterwayUploadStatus License,
    int LicensePages,
    BetterwayUploadStatus Contract,
    int ContractPages)
{
    public bool HasProblem => License is BetterwayUploadStatus.Failed or BetterwayUploadStatus.NotFound
                              || Contract is BetterwayUploadStatus.Failed or BetterwayUploadStatus.NotFound;
}

/// <summary>The local files to upload for one driver.</summary>
/// <param name="LicensePdfs">License, then passport — they share Betterway's license slot.</param>
/// <param name="ContractPdf">The merged contract.pdf.</param>
public sealed record BetterwayUploadRequest(
    BetterwayProfile Profile,
    string IdNumber,
    string Plate,
    DateTime ContractStart,
    IReadOnlyList<string> LicensePdfs,
    string? ContractPdf);

public interface IBetterwayDocumentUpload
{
    /// <summary>
    /// After a driver is created: uploads the license (+ passport) only when the driver has no license file,
    /// and the merged contract to the driver's contract for this car. Never throws for Betterway problems —
    /// the driver already exists, so problems are reported in the result and the log.
    /// </summary>
    Task<BetterwayUploadResult> UploadAsync(BetterwayUploadRequest request, CancellationToken ct = default);
}

public sealed class BetterwayDocumentUpload(HttpClient http, IBetterwayTokenProvider tokenProvider) : IBetterwayDocumentUpload
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = null, PropertyNameCaseInsensitive = true };

    public async Task<BetterwayUploadResult> UploadAsync(BetterwayUploadRequest request, CancellationToken ct = default)
    {
        var log = new StringBuilder($"Betterway upload ({request.Profile}, plate {request.Plate}):");
        var license = BetterwayUploadStatus.NoFile;
        var contract = BetterwayUploadStatus.NoFile;
        int licensePages = 0, contractPages = 0;

        try
        {
            var token = await tokenProvider.GetBearerTokenAsync(ct);

            var driverId = await FindDriverIdAsync(request, token, ct);
            if (driverId is null)
            {
                log.Append(" driver not found by ID number.");
                return new BetterwayUploadResult(BetterwayUploadStatus.NotFound, 0, BetterwayUploadStatus.NotFound, 0);
            }

            var driver = await GetAsync<DriverDetails>($"api/Drivers/{driverId}", request.Profile, token, ct);
            if (driver is null)
            {
                log.Append($" driver {driverId} could not be read.");
                return new BetterwayUploadResult(BetterwayUploadStatus.Failed, 0, BetterwayUploadStatus.Failed, 0);
            }
            log.Append($" driver {driverId};");

            // License + passport: only into an empty slot.
            if (driver.HasDriversLicenseHtml)
            {
                license = BetterwayUploadStatus.AlreadyThere;
                log.Append(" license slot already filled;");
            }
            else if (await BetterwayDocumentHtml.BuildAsync(request.LicensePdfs, ct) is { } licenseHtml)
            {
                licensePages = licenseHtml.Pages;
                var ok = await SendHtmlAsync(HttpMethod.Put, $"api/Drivers/{driverId}/TransferFields/DriversLicenseHtml",
                    licenseHtml.Html, request.Profile, token, log, ct);
                license = ok ? BetterwayUploadStatus.Uploaded : BetterwayUploadStatus.Failed;
            }
            else log.Append(" no license/passport file;");

            // Contract: the driver's contract for this car, nearest to the contract start we just sent.
            if (string.IsNullOrWhiteSpace(request.ContractPdf) || !File.Exists(request.ContractPdf))
            {
                log.Append(" no contract.pdf;");
            }
            else if (ChooseContract(driver, request) is not { } vehicleContract)
            {
                contract = BetterwayUploadStatus.NotFound;
                log.Append($" no contract for the plate among {driver.VehicleContracts?.Count ?? 0};");
            }
            else if (vehicleContract.HasTransferHtml)
            {
                contract = BetterwayUploadStatus.AlreadyThere;
                log.Append($" contract {vehicleContract.Id} already has a file;");
            }
            else if (await BetterwayDocumentHtml.BuildAsync([request.ContractPdf], ct) is { } contractHtml)
            {
                contractPages = contractHtml.Pages;
                var path = $"api/Drivers/Contracts/{vehicleContract.Id}/TransferHtml";
                var ok = await SendHtmlAsync(HttpMethod.Put, path, contractHtml.Html, request.Profile, token, log, ct, tryPostOnMethodError: true);
                contract = ok ? BetterwayUploadStatus.Uploaded : BetterwayUploadStatus.Failed;
            }

            return new BetterwayUploadResult(license, licensePages, contract, contractPages);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, "Betterway upload");
            return new BetterwayUploadResult(
                license == BetterwayUploadStatus.NoFile ? BetterwayUploadStatus.Failed : license, licensePages,
                contract == BetterwayUploadStatus.NoFile ? BetterwayUploadStatus.Failed : contract, contractPages);
        }
        finally
        {
            AppLog.Info(log.ToString());
        }
    }

    private static VehicleContractInfo? ChooseContract(DriverDetails driver, BetterwayUploadRequest request)
    {
        var plate = Digits(request.Plate);
        return (driver.VehicleContracts ?? [])
            .Where(c => Digits(c.PlateNumber) == plate)
            .OrderBy(c => ParseDate(c.StartDate) is { } start ? Math.Abs((start - request.ContractStart).TotalMinutes) : double.MaxValue)
            .ThenByDescending(c => c.Id)
            .FirstOrDefault();
    }

    private async Task<int?> FindDriverIdAsync(BetterwayUploadRequest request, string token, CancellationToken ct)
    {
        using var message = NewRequest(HttpMethod.Post, "api/Drivers/search", request.Profile, token);
        message.Content = JsonContent.Create(new DriverSearchRequest(request.IdNumber.Trim()), options: JsonOptions);
        using var response = await http.SendAsync(message, ct);
        if (!response.IsSuccessStatusCode) return null;

        var parsed = await response.Content.ReadFromJsonAsync<DriverSearchResponse>(JsonOptions, ct);
        var id = Digits(request.IdNumber).TrimStart('0');
        return parsed?.Items?.FirstOrDefault(d => Digits(d.IdNumber).TrimStart('0') == id)?.Id;
    }

    private async Task<T?> GetAsync<T>(string path, BetterwayProfile profile, string token, CancellationToken ct) where T : class
    {
        using var message = NewRequest(HttpMethod.Get, path, profile, token);
        using var response = await http.SendAsync(message, ct);
        if (!response.IsSuccessStatusCode) return null;
        var body = await response.Content.ReadAsStringAsync(ct);
        return string.IsNullOrWhiteSpace(body) || body.Trim() == "null" ? null : JsonSerializer.Deserialize<T>(body, JsonOptions);
    }

    private async Task<bool> SendHtmlAsync(HttpMethod method, string path, string html, BetterwayProfile profile, string token,
        StringBuilder log, CancellationToken ct, bool tryPostOnMethodError = false)
    {
        using var message = NewRequest(method, path, profile, token);
        message.Content = JsonContent.Create(new { Html = html }, options: JsonOptions);
        using var response = await http.SendAsync(message, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        log.Append($" {method} {path} ({html.Length / 1024} KB): HTTP {(int)response.StatusCode}{ErrorText(body)};");

        if (!response.IsSuccessStatusCode && tryPostOnMethodError && method != HttpMethod.Post
            && response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound)
            return await SendHtmlAsync(HttpMethod.Post, path, html, profile, token, log, ct);

        return response.IsSuccessStatusCode;
    }

    private static HttpRequestMessage NewRequest(HttpMethod method, string path, BetterwayProfile profile, string token)
    {
        var message = new HttpRequestMessage(method, path);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        message.Headers.Add("Profile-Id", ((int)profile).ToString(CultureInfo.InvariantCulture));
        return message;
    }

    /// <summary>Betterway's own error message (no customer data).</summary>
    private static string ErrorText(string body)
    {
        try
        {
            using var j = JsonDocument.Parse(body);
            if (j.RootElement.ValueKind != JsonValueKind.Object) return "";
            foreach (var name in new[] { "ErrorMessage", "Message" })
                if (j.RootElement.TryGetProperty(name, out var m)) return $" {m}";
            return "";
        }
        catch (JsonException) { return ""; }
    }

    private static DateTime? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)) return iso;
        return DateInputParser.TryParse(value, out var local) ? local : null;
    }

    private static string Digits(string? s) => new((s ?? string.Empty).Where(char.IsDigit).ToArray());

    private sealed record DriverDetails(int Id, bool HasDriversLicenseHtml, List<VehicleContractInfo>? VehicleContracts);

    private sealed record VehicleContractInfo(int Id, string? StartDate, string? EndDate, bool HasTransferHtml, string? PlateNumber);
}
