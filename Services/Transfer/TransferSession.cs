using System.Globalization;
using System.Text;
using Reports.Services.BetterwayExternal;

namespace Reports.Services.Transfer;

/// <summary>
/// The fines being transferred, one at a time: the queue, the fine being worked on, whether a CRM case is
/// opened for each, and what was done so far.
/// </summary>
public sealed class TransferSession
{
    private readonly Queue<ExternalReport> _queue = new();
    private int _total;

    public ExternalReport? Current { get; private set; }
    public bool CreateCase { get; private set; }

    /// <summary>Fines whose customer isn't found (or is ambiguous) are skipped instead of stopping on the case page.</summary>
    public bool SkipUnclear { get; private set; }

    public int Done { get; private set; }
    public int Skipped { get; private set; }

    /// <summary>Fines that already had a case (not continued to the driver / customer step).</summary>
    public int Existing { get; private set; }
    public int CasesCreated { get; private set; }
    public int Review { get; private set; }

    /// <summary>The run's id in the run log, and the current fine's log line.</summary>
    public string RunId { get; private set; } = "";
    public Runs.RunLogEntry? Entry { get; set; }

    /// <summary>"2/5" while a queue is running.</summary>
    public string Position => Current is null ? "" : $"{Done + Skipped + Existing + 1}/{_total}";

    public bool IsActive => Current is not null;

    public void Start(IEnumerable<ExternalReport> reports, bool createCase, bool skipUnclear = false)
    {
        _queue.Clear();
        foreach (var r in reports) _queue.Enqueue(r);
        _total = _queue.Count;
        Done = Skipped = Existing = CasesCreated = Review = 0;
        CreateCase = createCase;
        SkipUnclear = skipUnclear;
        RunId = Runs.RunLog.NewRunId();
        Entry = null;
        Current = null;
    }

    /// <summary>The next fine (null when the queue is finished).</summary>
    public ExternalReport? MoveNext()
    {
        Current = _queue.Count > 0 ? _queue.Dequeue() : null;
        return Current;
    }

    public void MarkDone() => Done++;
    public void MarkSkipped() => Skipped++;
    public void MarkExisting() => Existing++;
    public void MarkCaseCreated() => CasesCreated++;
    public void MarkReview() => Review++;

    /// <summary>"הוסבו 3, קייסים חדשים 4, קיימים 1, דולגו 2, לבדיקה 1".</summary>
    public string Summary =>
        $"הוסבו {Done}, קייסים חדשים {CasesCreated}, קיימים {Existing}, דולגו {Skipped}, לבדיקה {Review}";

    public void Stop()
    {
        _queue.Clear();
        Current = null;
        Entry = null;
    }

    /// <summary>
    /// The fine as the text the case page reads (the same labels as a fine pasted from the municipality site),
    /// so a case from Betterway goes through exactly the same parsing.
    /// </summary>
    public static string FineText(ExternalReport r)
    {
        var text = new StringBuilder();
        text.AppendLine($"מספר דוח: {r.ReportNumber}");
        text.AppendLine($"מספר רכב: {r.PlateNumber}");
        text.AppendLine($"עיריה: {r.Municipality}");
        text.AppendLine($"זמן קבלת הדוח: {r.DateTaken.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}");
        text.AppendLine($"סכום מקורי: {decimal.Round(r.OriginalAmount).ToString(CultureInfo.InvariantCulture)}");
        text.AppendLine($"כתובת: {OneLine(r.Address)}");
        text.AppendLine($"תיאור המקרה: {OneLine(r.Cause)}");
        if (!string.IsNullOrWhiteSpace(r.MunicipalityId)) text.AppendLine($"מזהה עיריה: {r.MunicipalityId}");
        return text.ToString();
    }

    /// <summary>Short description for headers: "דוח 905… · 44129103 · 20/11/2025 03:26 · גוטו מוביליטי".</summary>
    public static string Describe(ExternalReport r) =>
        $"דוח {r.ReportNumber} · {r.PlateNumber} · {r.DateText} · {r.AccountName}{(r.WasRejected ? " · נדחה" : "")}";

    private static string OneLine(string? s) => string.Join(' ', (s ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
}
