using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using Reports.Services.ChromeSync;
using Reports.Services.UI;

namespace Reports.Services.FlexOffice;

public interface IFlexOfficeClient
{
    Task<FlexSubscription> GetSubscriptionAsync(string subscriptionId, CancellationToken ct = default);
    Task<IReadOnlyList<FlexAuditEntry>> GetAuditAsync(string subscriptionId, CancellationToken ct = default);

    /// <summary>The FlexOffice car id for a plate, or null when FlexOffice has no such car.</summary>
    Task<string?> FindVehicleIdAsync(string plate, CancellationToken ct = default);

    /// <summary>Every subscription the car has been in (past and current, all stores).</summary>
    Task<IReadOnlyList<FlexVehicleSubscription>> GetVehicleSubscriptionsAsync(string vehicleId, CancellationToken ct = default);

    /// <summary>Saves the document in <paramref name="folder"/> under its FlexOffice name; an existing file is reused.</summary>
    /// <returns>The full path, and whether it was downloaded now (false = already there).</returns>
    Task<(string Path, bool Downloaded)> DownloadAsync(FlexDocument document, string folder, CancellationToken ct = default);
}

/// <summary>
/// Reads FlexOffice (subscriptions, audit, documents) with the user's own Chrome login, which the
/// extension passes on. Read-only: nothing is ever changed in FlexOffice.
/// </summary>
public sealed class FlexOfficeClient(HttpClient http, ChromeSyncStore store) : IFlexOfficeClient
{
    // The car list (~1,100 cars) changes rarely; one copy is shared for a few minutes.
    private static readonly TimeSpan VehicleListLifetime = TimeSpan.FromMinutes(10);
    private static readonly SemaphoreSlim VehicleListLock = new(1, 1);
    private static (DateTime Loaded, Dictionary<string, string> IdByPlateDigits)? _vehicleList;

    public async Task<FlexSubscription> GetSubscriptionAsync(string subscriptionId, CancellationToken ct = default)
    {
        using var json = await GetJsonAsync($"api/subscriptions/get?subscriptionId={Uri.EscapeDataString(subscriptionId)}", ct);
        var root = json.RootElement;

        var documents = new List<FlexDocument>();
        if (root.TryGetProperty("documentList", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in list.EnumerateArray())
            {
                var path = Text(d, "documentName");
                if (path.Length == 0) continue;
                documents.Add(new FlexDocument(
                    TypeName: Text(d, "typename"),
                    NiceName: Text(d, "doucmentNiceName") is { Length: > 0 } nice ? nice : Path.GetFileNameWithoutExtension(path),
                    StoragePath: path,
                    Description: Text(d, "description"),
                    AddedDate: Date(d, "addedDate") ?? DateTime.MinValue));
            }
        }

        return new FlexSubscription(
            Id: Text(root, "id"),
            OrderType: Text(root, "orderType"),
            StartDate: Date(root, "startDate"),
            ExpectedEndDate: Date(root, "endDate") ?? Date(root, "expectedEndDate"),
            Documents: documents,
            CrmAccountLink: Text(root, "crmAccountLink"),
            Store: Text(root, "store"),
            CustomerName: root.TryGetProperty("customerDetails", out var customer) ? Text(customer, "fullName") : string.Empty);
    }

    public async Task<string?> FindVehicleIdAsync(string plate, CancellationToken ct = default)
    {
        var digits = Digits(plate);
        if (digits.Length == 0) return null;

        await VehicleListLock.WaitAsync(ct);
        try
        {
            if (_vehicleList is not { } cached || DateTime.UtcNow - cached.Loaded > VehicleListLifetime)
            {
                using var json = await GetJsonAsync("api/vehicles/list", ct);
                var byPlate = new Dictionary<string, string>();
                if (json.RootElement.TryGetProperty("vehicles", out var vehicles) && vehicles.ValueKind == JsonValueKind.Array)
                {
                    foreach (var v in vehicles.EnumerateArray())
                    {
                        var id = Text(v, "id");
                        var platDigits = v.TryGetProperty("meta", out var meta) ? Digits(Text(meta, "licensePlate")) : "";
                        if (id.Length > 0 && platDigits.Length > 0) byPlate.TryAdd(platDigits, id);
                    }
                }
                _vehicleList = cached = (DateTime.UtcNow, byPlate);
            }

            return cached.IdByPlateDigits.GetValueOrDefault(digits);
        }
        finally
        {
            VehicleListLock.Release();
        }
    }

    public async Task<IReadOnlyList<FlexVehicleSubscription>> GetVehicleSubscriptionsAsync(string vehicleId, CancellationToken ct = default)
    {
        using var json = await GetJsonAsync($"api/vehicles/get?id={Uri.EscapeDataString(vehicleId)}", ct);
        if (!json.RootElement.TryGetProperty("subscriptionList", out var list) || list.ValueKind != JsonValueKind.Array) return [];

        return list.EnumerateArray()
            .Select(s => new FlexVehicleSubscription(
                Id: Text(s, "id"),
                Store: Text(s, "storeType"),
                OrderType: Text(s, "orderType"),
                Status: Text(s, "status"),
                Start: Date(s, "start"),
                End: Date(s, "end"),
                Delivery: Date(s, "vehicleDeliveryDate"),
                CustomerName: Text(s, "customerName")))
            .Where(s => s.Id.Length > 0)
            .ToList();
    }

    private static string Digits(string? s) => new((s ?? string.Empty).Where(char.IsDigit).ToArray());

    public async Task<IReadOnlyList<FlexAuditEntry>> GetAuditAsync(string subscriptionId, CancellationToken ct = default)
    {
        using var json = await GetJsonAsync($"api/subscriptions/audit?id={Uri.EscapeDataString(subscriptionId)}", ct);
        if (json.RootElement.ValueKind != JsonValueKind.Array) return [];

        return json.RootElement.EnumerateArray()
            .Select(e => (Time: Date(e, "datetime"), Label: Text(e, "label")))
            .Where(e => e.Time is not null && e.Label.Length > 0)
            .Select(e => new FlexAuditEntry(e.Time!.Value, e.Label))
            .ToList();
    }

    public async Task<(string Path, bool Downloaded)> DownloadAsync(FlexDocument document, string folder, CancellationToken ct = default)
    {
        var path = Path.Combine(folder, document.FileName);
        if (File.Exists(path)) return (path, false);

        using var json = await GetJsonAsync($"api/storage?id={Uri.EscapeDataString(document.StoragePath)}", ct);
        var base64 = Text(json.RootElement, "data");
        if (base64.Length == 0) throw new InvalidOperationException($"FlexOffice returned no content for {document.NiceName}.");

        Directory.CreateDirectory(folder);
        var temp = path + ".part";
        await File.WriteAllBytesAsync(temp, Convert.FromBase64String(base64), ct);
        File.Move(temp, path, overwrite: true);
        return (path, true);
    }

    private async Task<JsonDocument> GetJsonAsync(string relativeUrl, CancellationToken ct)
    {
        var cookies = store.GetFlexOfficeCookies();
        if (cookies.Count == 0) throw new UserFacingException(Resources.UiText.FlexOfficeNotSignedIn);

        using var request = new HttpRequestMessage(HttpMethod.Get, relativeUrl);
        request.Headers.Add("Cookie", string.Join("; ", cookies.Select(c => $"{c.Key}={c.Value}")));

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UserFacingException(Resources.UiText.FlexOfficeNotSignedIn);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static string Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()?.Trim() ?? string.Empty
            : string.Empty;

    // FlexOffice dates have no time zone ("2025-12-24T10:54:17.423") and are Israel local time.
    private static DateTime? Date(JsonElement e, string name) =>
        DateTime.TryParse(Text(e, name), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? DateTime.SpecifyKind(d, DateTimeKind.Unspecified)
            : null;
}
