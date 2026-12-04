using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Reports.Services.Registry;

/// <summary>Registered address of an Israeli company.</summary>
public sealed record CompanyAddress(string Street, string HouseNumber, string City, string PostalCode, string CompanyName);

public interface ICompanyRegistryLookup
{
    /// <summary>True for a 9-digit company number (ח.פ.), e.g. 51xxxxxxx.</summary>
    bool IsCompanyNumber(string? id);

    /// <summary>The registered address, or null when the company isn't in the registry.</summary>
    Task<CompanyAddress?> FindAsync(string companyNumber, CancellationToken ct = default);
}

/// <summary>
/// Looks up a company's registered address in the Companies Registrar open data (רשם החברות) on
/// data.gov.il. Only the company number — a public registration number — is sent.
/// </summary>
public sealed partial class CompanyRegistryLookup(HttpClient http) : ICompanyRegistryLookup
{
    private const string ResourceId = "f004176c-b85f-4542-8901-7b3176f9a054";

    public bool IsCompanyNumber(string? id) => id is not null && CompanyNumberRegex().IsMatch(id.Trim());

    public async Task<CompanyAddress?> FindAsync(string companyNumber, CancellationToken ct = default)
    {
        var number = companyNumber.Trim();
        if (!IsCompanyNumber(number)) return null;

        var filters = JsonSerializer.Serialize(new Dictionary<string, long> { ["מספר חברה"] = long.Parse(number) });
        var url = $"api/3/action/datastore_search?resource_id={ResourceId}&filters={Uri.EscapeDataString(filters)}&limit=1";

        using var response = await http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        var records = json.RootElement.GetProperty("result").GetProperty("records");
        if (records.GetArrayLength() == 0) return null;

        var r = records[0];
        return new CompanyAddress(
            Street: Text(r, "שם רחוב"),
            HouseNumber: Text(r, "מספר בית"),
            City: Text(r, "שם עיר"),
            PostalCode: Text(r, "מיקוד"),
            CompanyName: Text(r, "שם חברה").Replace('~', '"'));
    }

    private static string Text(JsonElement record, string field) =>
        record.TryGetProperty(field, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString()?.Trim() ?? string.Empty,
                JsonValueKind.Number => value.GetRawText(),
                _ => string.Empty,
            }
            : string.Empty;

    // Israeli company numbers: 9 digits starting with 5 (51 private, 52 public, 58 non-profit, …).
    [GeneratedRegex(@"^5\d{8}$")]
    private static partial Regex CompanyNumberRegex();
}
