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
            Documents: documents);
    }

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
