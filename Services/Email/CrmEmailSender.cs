using Reports.Services.Crm;
using Reports.Services.UI;

namespace Reports.Services.Email;

/// <summary>A CRM queue with an email address (a shared inbox).</summary>
public sealed record CrmInbox(Guid Id, string Name, string Email)
{
    public string Label => $"{Name} <{Email}>";
}

/// <summary>
/// Sends the fine emails through the CRM, from the brand's shared inbox (a CRM queue), and remembers which
/// inbox each brand uses. Only "goto" and "autotel" have their own CRM.
/// </summary>
public sealed class CrmEmailSender(ICrmBrandResolver brands, ICrmCookieProvider cookies, UserSettingsService settings)
{
    public static readonly string[] Brands = ["goto", "autotel"];

    public static string BrandName(string brand) => brand == "autotel" ? "אוטותל" : "גוטו";

    public CrmInbox? InboxFor(string brand)
    {
        var parts = (settings.GetSticky($"Email.Inbox.{brand}") ?? "").Split('|');
        return parts.Length == 3 && Guid.TryParse(parts[0], out var id) ? new CrmInbox(id, parts[1], parts[2]) : null;
    }

    public void SetInbox(string brand, CrmInbox inbox)
    {
        settings.SetSticky($"Email.Inbox.{brand}", $"{inbox.Id}|{inbox.Name.Replace("|", " ")}|{inbox.Email}");
    }

    /// <summary>A CRM client for the brand's org, with the cookies from Chrome.</summary>
    public CrmApi Connect(string brand)
    {
        var baseUri = brands.BaseUri(brand);
        var jar = cookies.GetCookiesForUrl(baseUri.ToString());
        if (jar.Count == 0) throw new UserFacingException(Resources.UiText.NoCrmCookies);
        return new CrmApi(CrmClientFactory.Create(baseUri, jar));
    }

    public async Task<IReadOnlyList<CrmInbox>> ListInboxesAsync(string brand, CancellationToken ct = default)
    {
        using var crm = Connect(brand);
        return (await crm.GetEmailQueuesAsync(ct)).Select(q => new CrmInbox(q.Id, q.Name, q.Email)).ToList();
    }

    /// <summary>Sends a fine email to the customer, regarding the case. Throws when the brand has no inbox set.</summary>
    public Task SendToCustomerAsync(CrmApi crm, string brand, string customerEntitySet, string customerId, Guid incidentId,
        FineEmail email, CancellationToken ct = default, IReadOnlyList<(string EntitySet, string Id)>? alsoTo = null)
    {
        var inbox = InboxFor(brand) ?? throw new UserFacingException($"לא נבחרה תיבת מייל משותפת ל{BrandName(brand)} (בלשונית מעקב).");
        return crm.SendEmailAsync(inbox.Id, customerEntitySet, customerId, incidentId, email.Subject, email.Html, email.Images, ct, alsoTo);
    }

    /// <summary>Sends every template, filled with a made-up fine, from the brand's inbox to the signed-in CRM user.</summary>
    public async Task<int> SendSamplesAsync(string brand, CancellationToken ct = default)
    {
        var inbox = InboxFor(brand) ?? throw new UserFacingException($"קודם יש לבחור תיבת מייל ל{BrandName(brand)}.");
        using var crm = Connect(brand);
        var me = await crm.WhoAmIAsync(ct);
        var sent = 0;
        foreach (var kind in Enum.GetValues<FineEmailKind>())
        {
            var email = FineEmailTemplates.Build(FineEmailTemplates.Sample(kind), brand, leasing: false, kind);
            await crm.SendEmailAsync(inbox.Id, "systemusers", me.ToString(), null, "[בדיקה] " + email.Subject, email.Html, email.Images, ct);
            sent++;
        }
        AppLog.Info($"Sample emails sent from the {brand} inbox: {sent}");
        return sent;
    }
}
