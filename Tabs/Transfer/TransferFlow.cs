using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Reports.Services.BetterwayExternal;
using Reports.Services.Incident;
using Reports.Services.Runs;
using Reports.Services.Transfer;
using Reports.Services.UI;
using Reports.Tabs.CreateDriver;

namespace Reports.Tabs.Transfer;

/// <summary>
/// Moves a fine through the transfer: (automatic case + email →) Create Customer (API fines) or Create Driver
/// (website fines) → next fine. Each fine gets a line in the run log ("מעקב"). Pages are resolved when
/// needed (they also call back into the flow, so they can't be constructor dependencies).
/// </summary>
public sealed class TransferFlow(
    IServiceProvider services,
    TransferSession session,
    AutoCaseService autoCase,
    Services.Runs.RunLog log,
    INotificationService notifications)
{
    /// <summary>Starts a queue (from the list, or a single fine found by its ID) and opens the first fine.</summary>
    public Task StartAsync(IReadOnlyList<ExternalReport> reports, bool createCase, bool skipUnclear = false)
    {
        session.Start(reports, createCase, skipUnclear);
        AppLog.Info($"Transfer queue started: {reports.Count} fine(s), create case: {createCase}, skip unclear: {skipUnclear}");
        return OpenNextAsync();
    }

    /// <summary>
    /// The case for the current fine was opened on the case page (a fine that needed review): Create Customer /
    /// Create Driver is filled from the customer's CRM record.
    /// </summary>
    /// <param name="fromReservation">
    /// The case has a back-office reservation number: the driver step opens with the case link, so the
    /// reservation (dates, address, cost) and the case's responsible driver are read.
    /// </param>
    public Task CaseCreatedAsync(string customerUrl, string caseUrl, bool fromReservation = false)
    {
        if (session.Current is not { } report) return Task.CompletedTask;
        session.MarkCaseCreated();
        UpdateEntry(e =>
        {
            e.Outcome = RunOutcome.CaseCreated;
            e.CaseUrl = caseUrl;
            e.CustomerUrl = customerUrl;
            e.Message = "נפתח ידנית בדף הקייס";
        });
        return OpenTransferPageAsync(report, fromReservation ? caseUrl : customerUrl);
    }

    /// <summary>The case page found that the current fine already has a case: logged, and on to the next fine.</summary>
    public Task CaseExistsAsync(string caseUrl)
    {
        if (session.Current is null) return Task.CompletedTask;
        UpdateEntry(e => { e.Outcome = RunOutcome.CaseExists; e.CaseUrl = caseUrl; });
        session.MarkExisting();
        return OpenNextAsync();
    }

    /// <summary>The current fine was transferred; <paramref name="driver"/> says how (for the run log).</summary>
    public Task TransferredAsync(string driver = "הוסב")
    {
        UpdateEntry(e => e.Driver = driver);
        session.MarkDone();
        return OpenNextAsync();
    }

    /// <summary>The driver step can't be done for the current fine (another driver's contract): logged, next fine.</summary>
    public Task DriverSkippedAsync(string driver, string note)
    {
        if (session.Current is { } r) AppLog.Info($"Transfer skipped by the driver step: report {r.Id}");
        UpdateEntry(e =>
        {
            e.Driver = driver;
            e.Message = string.IsNullOrEmpty(e.Message) ? note : $"{e.Message}; {note}";
        });
        session.MarkSkipped();
        return OpenNextAsync();
    }

    public Task SkipAsync()
    {
        if (session.Current is { } r) AppLog.Info($"Transfer skipped: report {r.Id}");
        UpdateEntry(e => e.Driver = string.IsNullOrEmpty(e.Driver) ? "דולג ידנית" : e.Driver);
        session.MarkSkipped();
        return OpenNextAsync();
    }

    public void Stop()
    {
        UpdateEntry(e => e.Driver = string.IsNullOrEmpty(e.Driver) ? "התור נעצר" : e.Driver);
        var summary = session.Summary;
        session.Stop();
        Show<TransferPage>();
        notifications.Info($"ההסבה נעצרה. {summary}.");
    }

    private async Task OpenNextAsync()
    {
        while (true)
        {
            var report = session.MoveNext();
            if (report is null)
            {
                var page = Show<TransferPage>();
                notifications.Success($"התור הסתיים: {session.Summary}. הפרטים בלשונית מעקב.");
                await page.RefreshAsync();
                return;
            }

            session.Entry = log.Add(new RunLogEntry
            {
                RunId = session.RunId,
                Profile = report.AccountName,
                ReportId = report.Id,
                Fine = report.ReportNumber ?? "",
                Car = report.PlateNumber ?? "",
            });

            if (!session.CreateCase)
            {
                UpdateEntry(e => e.Outcome = RunOutcome.NoCase);
                await OpenTransferPageAsync(report, crmLink: null);
                return;
            }

            AutoCaseResult result;
            try
            {
                var page = Show<TransferPage>();
                using var scope = page.Loading.BeginScope(
                    $"קייס {session.Position}: {TransferSession.Describe(report)}",
                    "מחפש לקוח, בודק אם יש קייס, פותח קייס ושולח מייל…", cancelable: true);
                result = await autoCase.RunAsync(report, session.SkipUnclear, scope.Token);
            }
            catch (OperationCanceledException)
            {
                UpdateEntry(e => { e.Outcome = RunOutcome.Error; e.Message = "בוטל"; });
                Stop();
                return;
            }
            catch (Exception ex)
            {
                AppLog.Error(ex, $"Automatic case for report {report.Id}");
                UpdateEntry(e =>
                {
                    e.Outcome = RunOutcome.Error;
                    e.Message = ex is UserFacingException ? ex.Message : "שגיאה (פרטים ביומן)";
                });
                session.MarkReview();
                Show<CreateIncident.CreateIncident>().ShowReport(report);
                notifications.Error(ex, "פתיחת הקייס האוטומטית נכשלה. אפשר להשלים כאן ידנית.");
                return;
            }

            UpdateEntry(e =>
            {
                e.Outcome = result.Outcome;
                e.Message = result.Message;
                e.Customer = result.Customer;
                e.CustomerUrl = result.CustomerUrl;
                e.Case = result.Case;
                e.CaseUrl = result.CaseUrl;
                e.Email = result.Email;
            });

            switch (result.Status)
            {
                case AutoCaseStatus.Created:
                    session.MarkCaseCreated();
                    if (result.Email.StartsWith("לא נשלח", StringComparison.Ordinal))
                        notifications.Warning($"הקייס נפתח, אבל המייל {result.Email}");
                    await OpenTransferPageAsync(report, result.CustomerUrl);
                    return;

                case AutoCaseStatus.Exists:
                    AppLog.Info($"Report {report.Id}: a case already exists, moving on.");
                    session.MarkExisting();
                    continue;

                case AutoCaseStatus.Skipped:
                    AppLog.Info($"Report {report.Id}: skipped ({result.Outcome}).");
                    session.MarkSkipped();
                    continue;

                default:   // needs review: the case page, as before
                    session.MarkReview();
                    Show<CreateIncident.CreateIncident>().ShowReport(report);
                    notifications.Warning($"לא ניתן לפתוח קייס אוטומטית: {result.Message}");
                    return;
            }
        }
    }

    private void UpdateEntry(Action<RunLogEntry> change)
    {
        if (session.Entry is not { } entry) return;
        change(entry);
        log.Update(entry);
    }

    /// <summary>Website fines get a driver (contract covering the fine); API fines are transferred to a customer.</summary>
    private Task OpenTransferPageAsync(ExternalReport report, string? crmLink)
    {
        var page = Show<DriverCustomerPage>();
        return report.Source == ReportSource.Web
            ? page.ShowDriver().ShowReportAsync(report, crmLink)
            : page.ShowCustomer().ShowReportAsync(report, crmLink);
    }

    private T Show<T>() where T : class
    {
        (Application.Current.MainWindow as MainWindow)?.NavigateTo(typeof(T));
        return services.GetRequiredService<T>();
    }
}
