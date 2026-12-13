using Reports.Services.Crm;
using Reports.Services.Email;
using Reports.Services.UI;
using Reports.Tabs.CreateIncident;
using Reports.Utilities;

namespace Reports.Services.Incident;

/// <summary>The opened case, the customer's CRM record, and what happened with the email ("" when none was asked for).</summary>
public sealed record CaseSubmitResult(string CaseUrl, string CustomerUrl, string EmailNote);

public interface IIncidentSubmissionService
{
    /// <summary>The link of a case that already has this fine number, or null.</summary>
    Task<string?> FindExistingCaseAsync(string crmUrl, string reportNumber, CancellationToken ct = default);

    /// <summary>
    /// Opens the case (the browser is not opened) with <paramref name="driver"/> as the responsible driver and, when
    /// <paramref name="email"/> is given, emails the customer (and the driver, when the driver's email differs).
    /// </summary>
    Task<CaseSubmitResult?> SubmitAsync(ParkingFinePayload submission, CreateIncidentView.IncidentRequestData request,
        FineEmailData? email, bool leasing, CancellationToken ct = default, CaseDriver? driver = null);
}

public sealed class IncidentSubmissionService(ICrmBrandResolver brandResolver, CrmEmailSender emails)
    : IIncidentSubmissionService
{
    public async Task<string?> FindExistingCaseAsync(string crmUrl, string reportNumber, CancellationToken ct = default)
    {
        using var crm = emails.Connect(Brand(crmUrl));
        var found = await crm.FindIncidentsByReportNumberAsync(reportNumber, ct);
        return found.Count == 0 ? null : crm.RecordUrl("incident", found[0].Id.ToString());
    }

    public async Task<CaseSubmitResult?> SubmitAsync(ParkingFinePayload submission, CreateIncidentView.IncidentRequestData request,
        FineEmailData? email, bool leasing, CancellationToken ct = default, CaseDriver? driver = null)
    {
        if (driver is not null) submission = submission with { DriverContactId = driver.Id.ToString() };
        var brand = Brand(request.Url);
        using var crm = emails.Connect(brand);

        var incidentId = await crm.CreateParkingFineIncidentAsync(submission, ct);
        if (incidentId is null) return null;   // OData-EntityId header was missing

        var caseUrl = crm.RecordUrl("incident", incidentId.Value.ToString());
        var customerUrl = string.IsNullOrWhiteSpace(submission.AccountId) ? "" : crm.RecordUrl("account", submission.AccountId);
        var note = email is null ? "" : await EmailAsync(crm, brand, submission.AccountId ?? "", incidentId.Value, email, leasing, driver, ct);
        return new CaseSubmitResult(caseUrl, customerUrl, note);
    }

    private async Task<string> EmailAsync(CrmApi crm, string brand, string accountId, Guid incidentId, FineEmailData data,
        bool leasing, CaseDriver? driver, CancellationToken ct)
    {
        try
        {
            var account = await crm.GetAccountAsync(accountId.Trim(), ct);
            var customerEmail = account.GetFirstNonEmpty("emailaddress1", "emailaddress2").Trim();
            if (customerEmail.Length == 0)
                return "לא נשלח: אין מייל ללקוח ב-CRM";

            var email = FineEmailTemplates.Build(data with { FullName = account.GetFirstNonEmpty("name", "fullname") }, brand, leasing);
            // A driver with an email of their own gets the same email.
            var toDriver = driver is not null && driver.Email.Length > 0
                && !string.Equals(driver.Email.Trim(), customerEmail, StringComparison.OrdinalIgnoreCase);
            await emails.SendToCustomerAsync(crm, brand, "accounts", accountId.Trim(), incidentId, email, ct,
                toDriver ? [("contacts", driver!.Id.ToString())] : null);
            return toDriver ? $"נשלח: {email.Title} (גם לנהג)" : $"נשלח: {email.Title}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, "Emailing the customer after the case");
            return "לא נשלח: " + (ex is UserFacingException ? ex.Message : "שגיאה בשליחה (פרטים ביומן)");
        }
    }

    private string Brand(string url)
    {
        var brand = brandResolver.ServiceTypeFromUrl(url);
        if (string.IsNullOrWhiteSpace(brand))
            throw new UserFacingException("לא ניתן לזהות את המותג מהקישור. ודא שזה קישור CRM תקין.");
        return brand;
    }
}
