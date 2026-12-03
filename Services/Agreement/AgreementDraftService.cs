using Reports.Services.Crm;
using Reports.Services.Drivers;
using Reports.Tabs.CreateAgreement;

using Reports.Resources;
using Reports.Services.UI;

namespace Reports.Services.Agreement;

public interface IAgreementDraftService
{
    Task<DriverAgreementData> LoadDraftAsync(CreateAgreementView.AgreementRequestData request, CancellationToken ct = default);
}

public sealed class AgreementDraftService(
    ICrmBrandResolver brandResolver,
    ICrmCookieProvider cookieProvider)
    : IAgreementDraftService
{
    public async Task<DriverAgreementData> LoadDraftAsync(CreateAgreementView.AgreementRequestData request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Url))
            throw new UserFacingException("יש להזין קישור ל-CRM.");

        var brand = brandResolver.ServiceTypeFromUrl(request.Url);
        if (string.IsNullOrWhiteSpace(brand))
            throw new UserFacingException("לא ניתן לזהות את המותג מהקישור. ודא שזה קישור CRM תקין.");

        var cookies = cookieProvider.GetCookiesForUrl(request.Url);
        
        if (cookies.Count == 0)
            throw new UserFacingException(UiText.NoCrmCookies);

        var baseUri = brandResolver.BaseUri(brand);

        using var crm = new CrmApi(CrmClientFactory.Create(baseUri, cookies));
        var accountId = await crm.ExtractCrmAccountId(request.Url);
        var contactId = await crm.ExtractCrmContactId(request.Url);

        if (string.IsNullOrWhiteSpace(accountId) && string.IsNullOrWhiteSpace(contactId))
            throw new UserFacingException("לקייס אין לקוח או איש קשר משויך ב-CRM — אי אפשר ליצור הסכם.");

        var account = string.IsNullOrWhiteSpace(contactId)
            ? await crm.GetAccountAsync(accountId)
            : await crm.GetContactAsync(contactId);

        return CrmParsers.ParseAgreement(account);
    }
}