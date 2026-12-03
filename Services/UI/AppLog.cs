using System.IO;
using System.Text;

namespace Reports.Services.UI;

/// <summary>
/// Minimal file logger for things the user should never see verbatim (stack traces, raw responses).
/// Writes to %LOCALAPPDATA%\FinesDesk\logs\yyyy-MM-dd.log.
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FinesDesk", "logs");

    public static void Error(Exception ex, string? context = null) =>
        Write("ERROR", context is null ? ex.ToString() : $"{context}{Environment.NewLine}{ex}");

    public static void Info(string message) => Write("INFO", message);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                var path = Path.Combine(LogDirectory, $"{DateTime.Now:yyyy-MM-dd}.log");
                File.AppendAllText(path,
                    $"[{DateTime.Now:HH:mm:ss}] {level} {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
