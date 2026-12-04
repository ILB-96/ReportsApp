using System.IO;
using System.Text.RegularExpressions;

namespace Reports.Utilities;

/// <summary>
/// Picks the newest file in Downloads whose name matches a role's keywords
/// (contract, pickup form, return form, customer document…).
/// </summary>
public static class FileFinder
{
    public static string DownloadsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <param name="keywords">A file matches when it contains every word of any one keyword (e.g. "81243904 מסירה").
    /// Numbers (plates) are compared by digits only, so "81243904" matches "812-43-904".</param>
    /// <param name="excludeWords">Skip files whose name contains any of these (e.g. "contract" for the customer document).</param>
    /// <param name="excludePaths">Skip files already chosen for another role.</param>
    /// <param name="folder">Defaults to the user's Downloads folder.</param>
    public static string GetFullPath(
        string[] keywords,
        IEnumerable<string>? excludeWords = null,
        IEnumerable<string>? excludePaths = null,
        string? folder = null)
    {
        folder ??= DownloadsPath;
        if (keywords is null || keywords.Length == 0 || !Directory.Exists(folder))
            return string.Empty;

        var normalizedKeywords = keywords
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (normalizedKeywords.Length == 0) return string.Empty;

        var excludedWords = (excludeWords ?? []).Where(w => !string.IsNullOrWhiteSpace(w)).ToArray();
        var excludedPaths = new HashSet<string>(
            (excludePaths ?? []).Where(p => !string.IsNullOrWhiteSpace(p)),
            StringComparer.OrdinalIgnoreCase);

        try
        {
            return Directory
                .EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Select(path => new FileInfo(path))
                .Where(file => !excludedPaths.Contains(file.FullName))
                .Where(file => !excludedWords.Any(w => file.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
                .Where(file => normalizedKeywords.Any(k => MatchesKeyword(file.Name, k)))
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .FirstOrDefault()?.FullName ?? string.Empty;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return string.Empty;
        }
    }

    private static bool MatchesKeyword(string fileName, string keyword)
    {
        var digitsOnlyName = new string(fileName.Where(char.IsDigit).ToArray());

        return keyword
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(part => IsNumber(part)
                ? digitsOnlyName.Contains(Digits(part), StringComparison.Ordinal)
                : fileName.Contains(part, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Plates and IDs: digits, optionally with dashes ("81243904", "812-43-904").</summary>
    private static bool IsNumber(string part) => Regex.IsMatch(part, @"^[\d-]+$") && part.Any(char.IsDigit);

    private static string Digits(string part) => new(part.Where(char.IsDigit).ToArray());
}
