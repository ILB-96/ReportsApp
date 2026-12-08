using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using Reports.Resources;
using Reports.Services.UI;

namespace Reports.Services.BetterwayApi;

public interface IBetterwayVehicleSearch
{
    Task<VehicleLookupResult?> FindByPlateAsync(BetterwayProfile profileId, string plate, CancellationToken ct = default);
}

public sealed class BetterwayVehicleSearch(
    HttpClient http,
    IBetterwayTokenProvider tokenProvider) : IBetterwayVehicleSearch
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = null,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<VehicleLookupResult?> FindByPlateAsync(BetterwayProfile profile, string plate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(plate))
            throw new ArgumentException("Plate must not be empty.", nameof(plate));

        Debug.WriteLine($"[Betterway] Vehicle search start. Plate={plate}");

        var token = await tokenProvider.GetBearerTokenAsync(ct).ConfigureAwait(false);
        var body = new VehicleSearchRequest(plate);

        // GET with a body (matches the captured request). If the server rejects it, switch to HttpMethod.Post.
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/Vehicles/Mine");
        request.Content = JsonContent.Create(body, options: JsonOptions);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Profile-Id", ((int)profile).ToString(CultureInfo.InvariantCulture));

        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                Debug.WriteLine($"[Betterway] Vehicle search HTTP {(int)response.StatusCode} for plate {plate}: {err}");
                throw new InvalidOperationException($"Betterway vehicle search failed ({(int)response.StatusCode}).");
            }

            var parsed = await response.Content.ReadFromJsonAsync<VehicleSearchResponse>(JsonOptions, ct).ConfigureAwait(false);
            var item = parsed?.Items is { Count: > 0 } items ? items[0] : null;
            if (item is null)
            {
                Debug.WriteLine("[Betterway] Vehicle search: no hits.");
                return null;
            }

            return await ReadRangesAsync(profile, token, item.Id, item.PlateNumber ?? plate, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UserFacingException)
        {
            Debug.WriteLine($"[Betterway] Vehicle search threw: {ex.Message}");
            throw new InvalidOperationException($"Betterway vehicle search failed ({ex.Message}).");
        }
    }

    /// <summary>
    /// The car's allowed dates, as its Betterway page shows them: its ownership contracts ("חוזי בעלות") when it
    /// has any, otherwise its ownership periods, current ("בעלות נוכחית") and past ("היסטורית בעלויות"), since a
    /// fine can fall in an earlier period. Each is kept apart: a driver contract must fit inside one of them.
    /// The search result's own dates are the latest driver contract, not the car's range, so they are not used.
    /// </summary>
    private async Task<VehicleLookupResult> ReadRangesAsync(BetterwayProfile profile, string token, int id, string plate, CancellationToken ct)
    {
        var (status, details) = await GetAsync<VehicleDetails>(profile, token, $"api/Vehicles/Mine/{id}", ct).ConfigureAwait(false);
        if (details is null)
            throw new UserFacingException(UiText.CarRangeUnavailable(plate, status));

        var contracts = Ranges(details.OwnerContracts);
        if (contracts.Count > 0)
            return new VehicleLookupResult(id, plate, CarRangeKind.OwnershipContract, contracts);

        var (historyStatus, history) = await GetAsync<List<VehicleRangeEntry>>(profile, token, $"api/Vehicles/Mine/{id}/Owners", ct).ConfigureAwait(false);
        if (historyStatus != 200)
            throw new UserFacingException(UiText.CarRangeUnavailable(plate, historyStatus));

        var current = details.Ownership is { } o ? [o] : new List<VehicleRangeEntry>();
        AppLog.Info($"Betterway car {plate}: current ownership {Ranges(current).FirstOrDefault()}, {history?.Count ?? 0} past ownership(s)");
        return new VehicleLookupResult(id, plate, CarRangeKind.Ownership, [.. Ranges(current), .. Ranges(history)]);
    }

    private async Task<(int Status, T? Body)> GetAsync<T>(BetterwayProfile profile, string token, string path, CancellationToken ct) where T : class
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("Profile-Id", ((int)profile).ToString(CultureInfo.InvariantCulture));

        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var body = response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct).ConfigureAwait(false)
            : null;
        return ((int)response.StatusCode, body);
    }

    private static List<CarRange> Ranges(IEnumerable<VehicleRangeEntry>? entries) =>
        (entries ?? [])
            .Select(e => new CarRange(Norm(e.StartDate), Norm(e.EndDate)))
            .Where(r => r.Start is not null || r.End is not null)
            .ToList();

    private static DateTime? Norm(DateTime? d) =>
        d is null || d.Value == DateTime.MinValue ? null : d;
}