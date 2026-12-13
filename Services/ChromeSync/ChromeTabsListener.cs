using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Extensions.Hosting;

namespace Reports.Services.ChromeSync;

public sealed class ChromeTabsListener(ChromeSyncStore store) : BackgroundService
{
    private HttpListener? _listener;

    private const string Token = "NGse31A9RyAaFQ4k9MiHXO7BknmNiG40RvvsjmpLx8k";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _listener = await StartListenerAsync(stoppingToken);
        if (_listener is null)
        {
            // Another FinesDesk copy with an open window holds the port: keep this one usable
            // and explain it in the Chrome status chip.
            store.ListenerUnavailable = true;
            return;
        }
        store.ListenerUnavailable = false;

        while (!stoppingToken.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync();
            }
            catch
            {
                break;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    // Lets a new FinesDesk find out which process holds the port (only the app name and process id).
                    if (ctx.Request.HttpMethod == "GET" && ctx.Request.Url?.AbsolutePath == AppInstances.PingPath)
                    {
                        var ping = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { app = AppInstances.AppId, pid = Environment.ProcessId }));
                        ctx.Response.ContentType = "application/json";
                        ctx.Response.StatusCode = 200;
                        await ctx.Response.OutputStream.WriteAsync(ping, stoppingToken);
                        ctx.Response.Close();
                        return;
                    }

                    if (ctx.Request.HttpMethod != "POST" || ctx.Request.Url?.AbsolutePath != "/chrome-sync")
                    {
                        ctx.Response.StatusCode = 404;
                        ctx.Response.Close();
                        return;
                    }

                    if (!string.Equals(ctx.Request.Headers["X-TabToken"], Token, StringComparison.Ordinal))
                    {
                        ctx.Response.StatusCode = 401;
                        ctx.Response.Close();
                        return;
                    }

                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    var body = await reader.ReadToEndAsync(stoppingToken);

                    var payload = JsonSerializer.Deserialize<ChromeSyncPayload>(body, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    var urls = payload?.Urls ?? new List<string>();
                    var cookiesByOrigin = payload?.CookiesByOrigin
                                          ?? new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                    var sessionStorageByOrigin = payload?.SessionStorageByOrigin
                                                 ?? new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        store.ReplaceAll(urls, cookiesByOrigin, payload?.BetterwayRefreshToken, sessionStorageByOrigin,
                            payload?.FlexSubscriptions, payload?.FlexOfficeCookies);
                    });

                    ctx.Response.StatusCode = 200;
                    ctx.Response.Close();
                }
                catch
                {
                    try
                    {
                        ctx.Response.StatusCode = 500;
                        ctx.Response.Close();
                    }
                    catch
                    {
                    }
                }
            }, stoppingToken);
        }
    }

    /// <summary>
    /// Starts listening; when the port is taken by a FinesDesk copy that has no window (a leftover that never
    /// exited), closes that copy and tries again. Returns null when a real, open copy holds the port.
    /// </summary>
    private static async Task<HttpListener?> StartListenerAsync(CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var listener = new HttpListener();
            listener.Prefixes.Add(AppInstances.ListenerPrefix);
            try
            {
                listener.Start();
                if (attempt > 1) Reports.Services.UI.AppLog.Info($"Chrome listener started (attempt {attempt}).");
                return listener;
            }
            catch (HttpListenerException ex)
            {
                listener.Close();
                Reports.Services.UI.AppLog.Error(ex, $"Chrome listener start (attempt {attempt})");
                if (attempt >= 3 || !await AppInstances.FreeListenerPortAsync()) return null;
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            _listener?.Stop();
            _listener?.Close();
        }
        catch
        {
            // ignored
        }

        return base.StopAsync(cancellationToken);
    }
}

public sealed class ChromeSyncPayload
{
    public string? UpdatedAt { get; init; }
    public List<string>? Urls { get; init; }
    public Dictionary<string, Dictionary<string, string>>? CookiesByOrigin { get; init; }
    public string? BetterwayRefreshToken { get; init; }
    public Dictionary<string, Dictionary<string, string>>? SessionStorageByOrigin { get; init; }
    public List<FlexSubscriptionTab>? FlexSubscriptions { get; init; }
    public Dictionary<string, string>? FlexOfficeCookies { get; init; }
}