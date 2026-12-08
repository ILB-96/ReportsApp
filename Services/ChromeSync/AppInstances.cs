using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Reports.Services.UI;

namespace Reports.Services.ChromeSync;

/// <summary>
/// Keeps one working FinesDesk: the Chrome extension can only talk to one copy (port 8765).
/// <list type="bullet">
/// <item>A copy with an open window is the user's: a new copy brings it to the front and closes itself.</item>
/// <item>A copy with no window is a leftover that didn't exit; it is closed so the port is free again.</item>
/// </list>
/// Only processes proven to be FinesDesk are touched: the same executable, or the one that answers
/// FinesDesk's own <c>/ping</c> on the port.
/// </summary>
public static class AppInstances
{
    public const string ListenerPrefix = "http://127.0.0.1:8765/";
    public const string PingPath = "/ping";
    public const string AppId = "FinesDesk";

    /// <summary>
    /// Run first thing at startup. Returns false when another copy with a window is already open (it was
    /// brought to the front, and this copy should exit). Leftover copies without a window are closed.
    /// </summary>
    public static bool ClaimSingleInstance()
    {
        var current = Process.GetCurrentProcess();
        foreach (var other in SameExecutable(current))
        {
            using (other)
            {
                if (HasWindow(other))
                {
                    AppLog.Info($"Another FinesDesk window is open (pid {other.Id}); switching to it.");
                    BringToFront(other);
                    return false;
                }

                // Started a moment ago and still opening its window (e.g. a double double-click): let that one be.
                if (!IsLeftover(other)) return false;

                CloseLeftover(other, "same executable, no window");
            }
        }

        return true;
    }

    /// <summary>
    /// The port is taken: asks the holder who it is and closes it if it's a FinesDesk copy without a window.
    /// Returns true when something was closed (worth retrying), false when the holder is a real open copy or unknown.
    /// </summary>
    public static async Task<bool> FreeListenerPortAsync()
    {
        var holder = await PingHolderAsync();
        var current = Process.GetCurrentProcess();

        if (holder is { } pid && pid != current.Id)
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                if (HasWindow(process) || !IsLeftover(process))
                {
                    AppLog.Info($"Chrome port held by an open FinesDesk window (pid {pid}).");
                    return false;
                }

                return CloseLeftover(process, "answers FinesDesk ping, no window");
            }
            catch (ArgumentException)
            {
                return true;   // it exited meanwhile
            }
        }

        // Older copies don't answer the ping: fall back to FinesDesk processes without a window.
        var closed = false;
        foreach (var other in AllFinesDeskProcesses(current))
        {
            using (other)
            {
                if (IsLeftover(other)) closed |= CloseLeftover(other, "FinesDesk process, no window");
            }
        }

        return closed;
    }

    private static async Task<int?> PingHolderAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            var body = await http.GetStringAsync(ListenerPrefix.TrimEnd('/') + PingPath);
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("app", out var app) && app.GetString() == AppId &&
                   json.RootElement.TryGetProperty("pid", out var pid) && pid.TryGetInt32(out var id)
                ? id
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool CloseLeftover(Process process, string why)
    {
        try
        {
            AppLog.Info($"Closing leftover FinesDesk process {process.Id} ({why}).");
            process.Kill();
            process.WaitForExit(5000);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, $"Could not close leftover FinesDesk process {process.Id}");
            return false;
        }
    }

    private static IEnumerable<Process> SameExecutable(Process current)
    {
        var path = PathOf(current);
        if (path is null) yield break;

        foreach (var p in Process.GetProcessesByName(current.ProcessName))
        {
            if (p.Id != current.Id && string.Equals(PathOf(p), path, StringComparison.OrdinalIgnoreCase))
                yield return p;
            else
                p.Dispose();
        }
    }

    /// <summary>Any build of FinesDesk (release or a development build): same process name and same file description.</summary>
    private static IEnumerable<Process> AllFinesDeskProcesses(Process current)
    {
        var ourProduct = ProductOf(PathOf(current));
        foreach (var p in Process.GetProcessesByName(current.ProcessName))
        {
            if (p.Id != current.Id && ourProduct is not null && ProductOf(PathOf(p)) == ourProduct)
                yield return p;
            else
                p.Dispose();
        }
    }

    private static string? PathOf(Process p)
    {
        try { return p.MainModule?.FileName; }
        catch { return null; }
    }

    private static string? ProductOf(string? path)
    {
        if (path is null || !File.Exists(path)) return null;
        var info = FileVersionInfo.GetVersionInfo(path);
        return $"{info.CompanyName}|{info.ProductName}|{info.FileDescription}";
    }

    /// <summary>No window, and running long enough that it isn't still starting up.</summary>
    private static bool IsLeftover(Process p)
    {
        if (HasWindow(p)) return false;
        try { return DateTime.Now - p.StartTime > TimeSpan.FromSeconds(20); }
        catch { return false; }
    }

    private static bool HasWindow(Process p)
    {
        try
        {
            p.Refresh();
            return p.MainWindowHandle != IntPtr.Zero && IsWindowVisible(p.MainWindowHandle);
        }
        catch
        {
            return false;
        }
    }

    private static void BringToFront(Process p)
    {
        var handle = p.MainWindowHandle;
        if (handle == IntPtr.Zero) return;
        if (IsIconic(handle)) ShowWindow(handle, SwRestore);
        SetForegroundWindow(handle);
    }

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);
}
