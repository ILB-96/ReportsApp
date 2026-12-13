using Reports.Utilities;
using Reports.Services.BetterwayExternal;
using Reports.Services.Crm;
using Reports.Services.Email;
using Reports.Services.FlexOffice;
using Reports.Services.Runs;
using Reports.Services.Transfer;
using Reports.Services.UI;
using Reports.Tabs.CreateIncident;

namespace Reports.Services.Incident;

public enum AutoCaseStatus { Created, Exists, Skipped, NeedsReview }

/// <summary>What <see cref="AutoCaseService"/> did with a fine.</summary>
public sealed record AutoCaseResult(
    AutoCaseStatus Status,
    string Outcome,
    string Message,
    string Customer = "",
    string CustomerUrl = "",
    string Case = "",
    string CaseUrl = "",
    string Email = "");

/// <summary>
/// The case step of the transfer queue without the case page: finds the customer in FlexOffice, skips fines
/// that already have a case, opens the case (no report reason) and emails the customer from the shared inbox.
/// </summary>
public sealed class AutoCaseService(
    FlexCustomerFinder finder,
    IIncidentDraftService drafts,
    ICrmBrandResolver brands,
    CrmEmailSender emails)
{
    public async Task<AutoCaseResult> RunAsync(ExternalReport report, bool skipUnclear, CancellationToken ct = default)
    {
        // 1. The customer: the FlexOffice subscription that had the car at the fine's time.
        var plate = new string((report.PlateNumber ?? "").Where(char.IsDigit).ToArray());
        var lookup = await finder.LookupAsync(plate, report.DateTaken, ct);
        if (!lookup.Found)
        {
            var several = lookup.Candidates.Count > 1;
            var message = several
                ? $"נמצאו {lookup.Candidates.Count} מנויים: {string.Join(", ", lookup.Candidates.Select(CaseSource.ShortId))}"
                : lookup.Problem ?? Resources.UiText.NoFlexSubscriptionForFine;
            return skipUnclear
                ? new AutoCaseResult(AutoCaseStatus.Skipped, several ? RunOutcome.SkippedSeveral : RunOutcome.SkippedNoCustomer, message)
                : new AutoCaseResult(AutoCaseStatus.NeedsReview, RunOutcome.NeedsReview, message);
        }

        var subscription = lookup.Subscription!;
        var link = lookup.CrmLink!;
        var customer = $"מנוי {CaseSource.ShortId(subscription)}";
        var brand = brands.ServiceTypeFromUrl(link);
        using var crm = emails.Connect(brand);

        // 2. A case for this fine number already exists: nothing more to do for this fine.
        var existing = await crm.FindIncidentsByReportNumberAsync(report.ReportNumber ?? "", ct);
        if (existing.Count > 0)
        {
            var (id, ticket) = existing[0];
            return new AutoCaseResult(AutoCaseStatus.Exists, RunOutcome.CaseExists,
                existing.Count > 1 ? $"{existing.Count} קייסים עם מספר הדוח" : "",
                customer, link, ticket, crm.RecordUrl("incident", id.ToString()));
        }

        // 3. The case: the same payload as the case page, with no report reason.
        var draft = await drafts.LoadDraftAsync(
            new CreateIncidentView.IncidentRequestData { Url = link, Data = TransferSession.FineText(report) }, ct);
        if (draft is null || string.IsNullOrWhiteSpace(draft.AccountId))
            return new AutoCaseResult(AutoCaseStatus.NeedsReview, RunOutcome.NeedsReview,
                draft is null ? "הרכב לא נמצא ב-CRM" : "לא נמצא לקוח ב-CRM", customer, link);

        var serviceType = subscription.IsColmobil is bool colmobil ? (colmobil ? "colmobil" : "lease") : brand;
        var payload = draft with
        {
            ReportReason = null,
            ReservationNumber = "",
            Description = subscription.SubscriptionId,
            CityId = CasePayloadRules.CityId(draft.Municipality),
            Store = CasePayloadRules.Store(serviceType),
            ServiceType = serviceType,
        };
        var incidentId = await crm.CreateParkingFineIncidentAsync(payload, ct)
                         ?? throw new InvalidOperationException("CRM did not return the new case's id.");
        var caseUrl = crm.RecordUrl("incident", incidentId.ToString());
        AppLog.Info($"Auto case created for report {report.Id} ({brand}, {serviceType}).");

        // 4. The email (a failure here never undoes the case).
        var emailNote = await EmailCustomerAsync(crm, brand, draft, report, incidentId, ct);

        return new AutoCaseResult(AutoCaseStatus.Created, RunOutcome.CaseCreated, "", customer, link, "", caseUrl, emailNote);
    }

    private async Task<string> EmailCustomerAsync(CrmApi crm, string brand, Crm.ParkingFinePayload draft,
        ExternalReport report, Guid incidentId, CancellationToken ct)
    {
        try
        {
            var account = await crm.GetAccountAsync(draft.AccountId!, ct);
            var address = account.GetFirstNonEmpty("emailaddress1", "emailaddress2");
            if (string.IsNullOrWhiteSpace(address)) return "לא נשלח: אין מייל ללקוח ב-CRM";

            var email = FineEmailTemplates.Build(new FineEmailData(
                FullName: account.GetFirstNonEmpty("name", "fullname"),
                Fine: report.ReportNumber ?? "",
                Car: draft.VehiclePlateNumber,
                When: report.DateTaken,
                Reservation: "ליסינג",
                Address: report.Address ?? "",
                Municipality: report.Municipality ?? "",
                Reason: report.Cause ?? "",
                Amount: report.OriginalAmount), brand, leasing: true);

            await emails.SendToCustomerAsync(crm, brand, "accounts", draft.AccountId!, incidentId, email, ct);
            return $"נשלח: {email.Title}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, $"Emailing the customer for report {report.Id}");
            return "לא נשלח: " + (ex is UserFacingException ? ex.Message : "שגיאה בשליחה (פרטים ביומן)");
        }
    }
}
