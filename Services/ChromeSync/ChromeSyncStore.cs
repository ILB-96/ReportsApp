using System.Collections.ObjectModel;

namespace Reports.Services.ChromeSync;

/// <summary>An open FlexOffice subscription tab, as reported by the Chrome extension.</summary>
/// <param name="IsColmobil">True when the page header says "FlexLease Colmobil"; null when the page wasn't readable yet.</param>
/// <param name="Plates">Plate numbers shown on the page, used to match the tab to a fine.</param>
/// <param name="Summary">Shown in the picker when FinesDesk found the subscription itself (customer, dates).</param>
/// <param name="Period">When FinesDesk found the subscription itself: the period the car was with the customer.</param>
public sealed record FlexSubscriptionTab(string Url, string SubscriptionId, bool? IsColmobil, IReadOnlyList<string> Plates, string? Summary = null,
    Reports.Services.FlexOffice.VehiclePeriod? Period = null);

public sealed class ChromeSyncStore
{
    private readonly object _gate = new();

    public ObservableCollection<string> TabUrls { get; } = new();

    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _cookiesByOrigin =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _sessionStorageByOrigin =
        new(StringComparer.OrdinalIgnoreCase);

    private string? _betterwayRefreshToken;

    private IReadOnlyList<FlexSubscriptionTab> _flexSubscriptions = [];
    private const string FlexOfficeHost = "flexoffice.gotoglobal.com";
    private IReadOnlyDictionary<string, string> _flexOfficeCookies = new Dictionary<string, string>();

    private static readonly HashSet<string> BoHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "car2gobo.gototech.co",
        "prodautotelbo.gototech.co",
    };

    /// <summary>The extension posts every ~5 s; older than this means it is not connected.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(20);

    private long _lastSyncTicksUtc;

    /// <summary>When the Chrome extension last posted, or null if it never did.</summary>
    public DateTime? LastSyncUtc
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastSyncTicksUtc);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        }
    }

    /// <summary>Set when the local listener could not start (usually another FinesDesk copy holds the port).</summary>
    public bool ListenerUnavailable { get; set; }

    public bool IsConnected => LastSyncUtc is { } t && DateTime.UtcNow - t < StaleAfter;

    public void ReplaceAll(
        IEnumerable<string> urls,
        IDictionary<string, Dictionary<string, string>> cookiesByOrigin,
        string? payloadBetterwayRefreshToken,
        IDictionary<string, Dictionary<string, string>>? sessionStorageByOrigin = null,
        IEnumerable<FlexSubscriptionTab>? flexSubscriptions = null,
        IDictionary<string, string>? flexOfficeCookies = null)
    {
        Interlocked.Exchange(ref _lastSyncTicksUtc, DateTime.UtcNow.Ticks);

        var filteredUrls = urls
            .Where(IsRelevantCrmUrl)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (int i = TabUrls.Count - 1; i >= 0; i--)
        {
            if (!filteredUrls.Contains(TabUrls[i], StringComparer.OrdinalIgnoreCase))
                TabUrls.RemoveAt(i);
        }

        foreach (var url in filteredUrls)
        {
            if (!TabUrls.Contains(url))
                TabUrls.Add(url);
        }

        lock (_gate)
        {
            foreach (var kvp in cookiesByOrigin)
            {
                if (!Uri.TryCreate(kvp.Key, UriKind.Absolute, out var uri))
                    continue;

                if (!IsRelevantCrmUrl(uri.ToString()))
                    continue;

                var filteredCookies = kvp.Value
                    .Where(x => !string.IsNullOrWhiteSpace(x.Key) && !string.IsNullOrWhiteSpace(x.Value))
                    .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);

                if (filteredCookies.Count == 0)
                    continue;

                _cookiesByOrigin[uri.GetLeftPart(UriPartial.Authority)] = filteredCookies;
            }
            
            if (sessionStorageByOrigin is not null)
            {
                foreach (var kvp in sessionStorageByOrigin)
                {
                    if (!Uri.TryCreate(kvp.Key, UriKind.Absolute, out var uri))
                        continue;

                    if (!IsRelevantBoUrl(uri.ToString()))
                        continue;

                    var filtered = kvp.Value
                        .Where(x => !string.IsNullOrWhiteSpace(x.Key) && !string.IsNullOrWhiteSpace(x.Value))
                        .ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);

                    if (filtered.Count == 0)
                        continue;

                    _sessionStorageByOrigin[uri.GetLeftPart(UriPartial.Authority)] = filtered;
                }
            }

            if (!string.IsNullOrWhiteSpace(payloadBetterwayRefreshToken))
                _betterwayRefreshToken = payloadBetterwayRefreshToken;

            // Replaced on every post: a closed tab must disappear.
            _flexSubscriptions = (flexSubscriptions ?? [])
                .Where(t => t is not null
                            && Uri.TryCreate(t.Url, UriKind.Absolute, out var u)
                            && u.Host.Equals(FlexOfficeHost, StringComparison.OrdinalIgnoreCase)
                            && Guid.TryParse(t.SubscriptionId, out _))
                .Select(t => t with { SubscriptionId = t.SubscriptionId.ToLowerInvariant(), Plates = t.Plates ?? [] })
                .ToList();

            // Kept until a newer login arrives (the cookies don't change on every post).
            if (flexOfficeCookies is { Count: > 0 })
                _flexOfficeCookies = flexOfficeCookies
                    .Where(x => !string.IsNullOrWhiteSpace(x.Key) && !string.IsNullOrWhiteSpace(x.Value))
                    .ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        }
    }

    /// <summary>The FlexOffice sign-in cookies from Chrome (empty until FlexOffice is opened there).</summary>
    public IReadOnlyDictionary<string, string> GetFlexOfficeCookies()
    {
        lock (_gate)
            return _flexOfficeCookies;
    }

    /// <summary>FlexOffice subscription tabs open in Chrome right now.</summary>
    public IReadOnlyList<FlexSubscriptionTab> GetFlexSubscriptions()
    {
        lock (_gate)
            return _flexSubscriptions;
    }

    public string? GetBetterwayRefreshToken()
    {
        lock (_gate)
            return _betterwayRefreshToken;
    }

    public IReadOnlyDictionary<string, string> GetCookiesForOrigin(string origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        lock (_gate)
        {
            return _cookiesByOrigin.TryGetValue(origin, out var cookies)
                ? new Dictionary<string, string>(cookies, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public bool HasCookiesForUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        var origin = uri.GetLeftPart(UriPartial.Authority);

        lock (_gate)
        {
            return _cookiesByOrigin.TryGetValue(origin, out var cookies) && cookies.Count > 0;
        }
    }

    public string? GetSessionStorageValue(string origin, string key)
    {
        if (string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(key))
            return null;

        lock (_gate)
        {
            return _sessionStorageByOrigin.TryGetValue(origin, out var values)
                   && values.TryGetValue(key, out var value)
                ? value
                : null;
        }
    }

    public IReadOnlyDictionary<string, string> GetSessionStorageForOrigin(string origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        lock (_gate)
        {
            return _sessionStorageByOrigin.TryGetValue(origin, out var values)
                ? new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static bool IsRelevantCrmUrl(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && uri.Host.Contains(".crm4.dynamics.com", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRelevantBoUrl(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && BoHosts.Contains(uri.Host);
    }
}