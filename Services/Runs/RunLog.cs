using System.IO;
using System.Text.Json;
using Reports.Services.UI;

namespace Reports.Services.Runs;

/// <summary>What happened to a fine in a transfer queue run.</summary>
public static class RunOutcome
{
    public const string CaseCreated = "נוצר קייס";
    public const string CaseExists = "קייס קיים";
    public const string SkippedNoCustomer = "דולג: לקוח לא נמצא";
    public const string SkippedSeveral = "דולג: נמצא יותר מלקוח אחד";
    public const string NeedsReview = "לבדיקה";
    public const string Error = "שגיאה";
    public const string NoCase = "ללא קייס";

    public static readonly string[] All = [CaseCreated, CaseExists, SkippedNoCustomer, SkippedSeveral, NeedsReview, Error, NoCase];
}

/// <summary>One fine in one run. Kept on this computer only (no customer names).</summary>
public sealed class RunLogEntry
{
    public long Id { get; set; }
    public string RunId { get; set; } = "";
    public DateTime Time { get; set; }
    public string Profile { get; set; } = "";
    public long ReportId { get; set; }
    public string Fine { get; set; } = "";
    public string Car { get; set; } = "";
    public string Outcome { get; set; } = "";
    public string Customer { get; set; } = "";
    public string Case { get; set; } = "";
    public string Email { get; set; } = "";
    public string Driver { get; set; } = "";
    public string Message { get; set; } = "";
    public string CaseUrl { get; set; } = "";
    public string CustomerUrl { get; set; } = "";

    public string TimeText => Time.ToString("dd/MM/yyyy HH:mm");

    /// <summary>Anything that needs a person: review, skips, errors, an email that wasn't sent.</summary>
    public bool HasIssue => Outcome is not (RunOutcome.CaseCreated or RunOutcome.CaseExists or RunOutcome.NoCase)
                            || Email.StartsWith("לא נשלח", StringComparison.Ordinal)
                            || Driver.StartsWith("שגיאה", StringComparison.Ordinal)
                            || Driver.StartsWith("דולג:", StringComparison.Ordinal)
                            || Driver.Contains("לא נשלח", StringComparison.Ordinal);
}

/// <summary>
/// The transfer queue log behind the "מעקב" tab: a JSON file in %LOCALAPPDATA%\FinesDesk (the last 180 days).
/// </summary>
public sealed class RunLog
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinesDesk", "runlog.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly object _lock = new();
    private List<RunLogEntry>? _entries;

    /// <summary>Raised (on any thread) after an entry was added or changed.</summary>
    public event EventHandler? Changed;

    public static string NewRunId() => DateTime.Now.ToString("yyyyMMdd-HHmmss");

    public RunLogEntry Add(RunLogEntry entry)
    {
        lock (_lock)
        {
            var all = Load();
            entry.Id = all.Count == 0 ? 1 : all.Max(e => e.Id) + 1;
            if (entry.Time == default) entry.Time = DateTime.Now;
            all.Add(entry);
            Save(all);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return entry;
    }

    /// <summary>Saves changes made to an entry returned by <see cref="Add"/>.</summary>
    public void Update(RunLogEntry entry)
    {
        lock (_lock) Save(Load());
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<RunLogEntry> Query(DateTime from, DateTime to)
    {
        lock (_lock)
            return Load().Where(e => e.Time >= from && e.Time < to).OrderByDescending(e => e.Id).ToList();
    }

    private List<RunLogEntry> Load()
    {
        if (_entries is not null) return _entries;
        try
        {
            _entries = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<List<RunLogEntry>>(File.ReadAllText(FilePath)) ?? []
                : [];
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Reading the run log");
            _entries = [];
        }
        return _entries;
    }

    private void Save(List<RunLogEntry> all)
    {
        all.RemoveAll(e => e.Time < DateTime.Now.AddDays(-180));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(all, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "Writing the run log");
        }
    }
}
