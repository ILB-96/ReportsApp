using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Reports.Services.BetterwayExternal;
using Reports.Services.Transfer;
using Reports.Services.UI;
using Reports.Tabs.CreateCustomer;
using Reports.Tabs.CreateDriver;

namespace Reports.Tabs.Transfer;

/// <summary>
/// Moves a fine through the transfer: (case page →) Create Customer (API fines) or Create Driver (website
/// fines) → next fine. Pages are resolved when
/// needed (they also call back into the flow, so they can't be constructor dependencies).
/// </summary>
public sealed class TransferFlow(IServiceProvider services, TransferSession session, INotificationService notifications)
{
    /// <summary>Starts a queue (from the list, or a single fine found by its ID) and opens the first fine.</summary>
    public Task StartAsync(IReadOnlyList<ExternalReport> reports, bool createCase)
    {
        session.Start(reports, createCase);
        AppLog.Info($"Transfer queue started: {reports.Count} fine(s), create case: {createCase}");
        return OpenNextAsync();
    }

    /// <summary>The case for the current fine exists: Create Customer / Create Driver is filled from it.</summary>
    public Task CaseCreatedAsync(string caseUrl)
    {
        if (session.Current is not { } report) return Task.CompletedTask;
        return OpenTransferPageAsync(report, caseUrl);
    }

    /// <summary>The current fine was transferred.</summary>
    public Task TransferredAsync()
    {
        session.MarkDone();
        return OpenNextAsync();
    }

    public Task SkipAsync()
    {
        if (session.Current is { } r) AppLog.Info($"Transfer skipped: report {r.Id}");
        session.MarkSkipped();
        return OpenNextAsync();
    }

    public void Stop()
    {
        var (done, skipped) = (session.Done, session.Skipped);
        session.Stop();
        Show<TransferPage>();
        notifications.Info($"ההסבה נעצרה. הוסבו {done}, דולגו {skipped}.");
    }

    private async Task OpenNextAsync()
    {
        var report = session.MoveNext();
        if (report is null)
        {
            var page = Show<TransferPage>();
            notifications.Success($"התור הסתיים: הוסבו {session.Done}, דולגו {session.Skipped}.");
            await page.RefreshAsync();
            return;
        }

        if (session.CreateCase)
            Show<CreateIncident.CreateIncident>().ShowReport(report);
        else
            await OpenTransferPageAsync(report, crmLink: null);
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
