using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.UI;

namespace Reports.Tabs;

public partial class ShortcutsPage : Page, INotifyPropertyChanged
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly ICrmCookieProvider _cookieProvider;
    private readonly INotificationService _notifications;
    private string _caseUrl = string.Empty;

    /// <summary>Hebrew names shown in messages instead of the internal template keys.</summary>
    private static readonly Dictionary<string, string> TemplateTitles = new()
    {
        ["goto"] = "תבנית דוח שולם – גוטו",
        ["autotel"] = "תבנית דוח שולם – אוטותל",
        ["transport_fine"] = "תבנית הסבת תחב״צ",
        ["transport_fine_en"] = "תבנית נתיב תחב״צ באנגלית",
        ["transfer_process"] = "תבנית הסבר תהליך הסבה",
        ["transfer_process_en"] = "תבנית תהליך הסבה באנגלית",
        ["appeal_fine"] = "תבנית ערעור כחול לבן",
        ["police_fine"] = "תבנית מייל דוח משטרה",
        ["municipal_fine"] = "תבנית מייל דוח פיקוח",
    };

    public ChromeSyncStore SyncStore { get; }

    public string CaseUrl
    {
        get => _caseUrl;
        set
        {
            if (_caseUrl == (value ?? string.Empty)) return;
            _caseUrl = value ?? string.Empty;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasCaseUrl));
            OnPropertyChanged(nameof(DynamicButtonsTooltip));
        }
    }

    /// <summary>The CRM-based buttons need an absolute case URL that carries an id.</summary>
    public bool HasCaseUrl =>
        Uri.TryCreate(CaseUrl.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && CaseUrl.Contains("id=", StringComparison.OrdinalIgnoreCase);

    public string? DynamicButtonsTooltip => HasCaseUrl ? null : UiText.CaseUrlRequired;

    public ShortcutsPage(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        ICrmCookieProvider cookieProvider,
        INotificationService notifications)
    {
        InitializeComponent();
        SyncStore = syncStore;
        _brandResolver = brandResolver;
        _cookieProvider = cookieProvider;
        _notifications = notifications;
        DataContext = this;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static string KeyOf(object sender) =>
        (sender as Button)?.CommandParameter?.ToString()?.Trim().ToLowerInvariant() ?? string.Empty;

    private static string TitleOf(string key) => TemplateTitles.GetValueOrDefault(key, "התבנית");

    // ---- Buttons ----

    private async void Copy_Dynamic_Click(object sender, RoutedEventArgs e)
    {
        var key = KeyOf(sender);
        if (!HasCaseUrl)
        {
            _notifications.Warning(UiText.CaseUrlRequired);
            return;
        }

        try
        {
            using var scope = Loading.BeginScope(UiText.Loading, UiText.MayTakeSeconds, cancelable: true);
            var ct = scope.Token;

            var url = CaseUrl.Trim();
            var brand = _brandResolver.ServiceTypeFromUrl(url);
            var html = LoadTextResource($"Assets/{key}.html");

            var cookies = _cookieProvider.GetCookiesForUrl(url);
            if (cookies.Count == 0) throw new UserFacingException(UiText.NoCrmCookies);

            using var crm = new CrmApi(CrmClientFactory.Create(_brandResolver.BaseUri(brand), cookies));
            var incident = await crm.GetIncidentAsync(crm.ExtractCrmId(url));
            ct.ThrowIfCancellationRequested();

            var (accountId, isLeasing, contactId, partial) = CrmParsers.ParseIncident(incident, brand);
            if (string.IsNullOrWhiteSpace(accountId))
                throw new UserFacingException("לקייס אין לקוח משויך ב-CRM — אי אפשר למלא את התבנית.");

            html = ReplaceImgSrcWithDataUri(html, $"{brand}_header.png", "image/png", $"Assets/{brand}_header.png");
            var footerBrand = partial.IsLeasing ? "leasing" : brand;
            html = ReplaceImgSrcWithDataUri(html, $"{footerBrand}_footer.png", "image/png", $"Assets/{footerBrand}_footer.png");

            var account = !isLeasing && !string.IsNullOrWhiteSpace(contactId)
                ? await crm.GetContactAsync(contactId)
                : await crm.GetAccountAsync(accountId);
            ct.ThrowIfCancellationRequested();

            var crmData = CrmParsers.MergeAccount(partial, account);
            var (date, time) = SplitDateTime(crmData.ReportTime);
            var (cost, reducedCost) = FormatPrices(crmData.ReportPrice);

            html = FillTemplate(html, new Dictionary<string, string>
            {
                ["FullName"] = crmData.AccountFullName,
                ["Fine"] = crmData.ReportNumber,
                ["Car"] = crmData.CarLicense,
                ["Date"] = date,
                ["Time"] = time,
                ["Reservation"] = string.IsNullOrWhiteSpace(crmData.ReservationNumber) ? "ליסינג" : crmData.ReservationNumber,
                ["Address"] = crmData.ReportAddress,
                ["Cost"] = cost,
                ["ReducedCost"] = reducedCost,
                ["Municipality"] = crmData.ReportCity,
            });

            CopyHtml(html);
            _notifications.Success(UiText.CopiedToClipboard(TitleOf(key)));
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.CopyFailed);
        }
    }

    private void Copy_Template_Click(object sender, RoutedEventArgs e)
    {
        var key = KeyOf(sender);
        try
        {
            CopyHtml(LoadTextResource($"Assets/{key}.html"));
            _notifications.Success(UiText.CopiedToClipboard(TitleOf(key)));
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.CopyFailed);
        }
    }

    private void Paid_Click(object sender, RoutedEventArgs e)
    {
        var brand = KeyOf(sender);
        try
        {
            var html = LoadTextResource("Assets/paid_fine.html");
            html = ReplaceImgSrcWithDataUri(html, $"{brand}_header.png", "image/png", $"Assets/{brand}_header.png");
            CopyHtml(html);
            _notifications.Success(UiText.CopiedToClipboard(TitleOf(brand)));
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.CopyFailed);
        }
    }

    // ---- Template helpers ----

    private static string FillTemplate(string html, Dictionary<string, string> values) =>
        values.Aggregate(html, (current, pair) => current.Replace("{" + pair.Key + "}", pair.Value ?? ""));

    private static (string Date, string Time) SplitDateTime(string value)
    {
        var parts = (value ?? string.Empty).Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return (parts.ElementAtOrDefault(0) ?? string.Empty, parts.ElementAtOrDefault(1) ?? string.Empty);
    }

    /// <summary>
    /// Parses the CRM formatted price (e.g. "₪ 1,000.00" or "1,000.00 ₪") without depending
    /// on the machine culture, and returns the full and quarter amounts with the currency symbol.
    /// </summary>
    internal static (string Cost, string Reduced) FormatPrices(string formatted)
    {
        if (string.IsNullOrWhiteSpace(formatted)) return (string.Empty, string.Empty);

        var match = Regex.Match(formatted, @"\d[\d,]*(\.\d+)?");
        if (!match.Success ||
            !decimal.TryParse(match.Value.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
        {
            throw new UserFacingException(UiText.InvalidPrice);
        }

        var symbol = formatted.Replace(match.Value, "").Trim();
        if (symbol.Length == 0) symbol = "₪";

        static string Fmt(decimal d) => d.ToString("#,0.##", CultureInfo.InvariantCulture);
        return ($"{symbol}{Fmt(amount)}", $"{symbol}{Fmt(amount / 4)}");
    }

    private static void CopyHtml(string html)
    {
        var data = new DataObject();
        data.SetData(DataFormats.Html, BuildClipboardHtml(html));
        data.SetData(DataFormats.UnicodeText, HtmlToPlainText(html));
        Clipboard.SetDataObject(data, true);
    }

    // ---- Resource helpers ----

    private static string LoadTextResource(string relativePath)
    {
        StreamResourceInfoOrThrow(relativePath, out var res);
        using var reader = new StreamReader(res.Stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static byte[] LoadBytesResource(string relativePath)
    {
        StreamResourceInfoOrThrow(relativePath, out var res);
        using var ms = new MemoryStream();
        res.Stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static void StreamResourceInfoOrThrow(string relativePath, out System.Windows.Resources.StreamResourceInfo res)
    {
        try
        {
            res = Application.GetResourceStream(new Uri($"pack://application:,,,/{relativePath}"))
                  ?? throw new UserFacingException(UiText.TemplateMissing);
        }
        catch (IOException ex)
        {
            throw new UserFacingException(UiText.TemplateMissing, ex);
        }
    }

    private static string ReplaceImgSrcWithDataUri(string html, string fileNameInHtml, string mime, string resourcePath)
    {
        var srcType = fileNameInHtml.Split('_').Last();
        // Skip the lookup when the template has no such image.
        if (!html.Contains($"src=\"{srcType}\"") && !html.Contains($"src='{srcType}'")) return html;

        var dataUri = $"data:{mime};base64,{Convert.ToBase64String(LoadBytesResource(resourcePath))}";
        return html.Replace($"src=\"{srcType}\"", $"src=\"{dataUri}\"")
                   .Replace($"src='{srcType}'", $"src=\"{dataUri}\"");
    }

    private static string BuildClipboardHtml(string htmlBody)
    {
        const string startMarker = "<!--StartFragment-->";
        const string endMarker = "<!--EndFragment-->";

        var htmlDoc =
            $@"<!DOCTYPE html PUBLIC ""-//W3C//DTD XHTML 1.0 Transitional//EN"" ""http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd"">
<html lang=""he"" xmlns=""http://www.w3.org/1999/xhtml"">
<head>
<meta http-equiv=""Content-Type"" content=""text/html; charset=utf-8""/>
<meta http-equiv=""X-UA-Compatible"" content=""IE=edge""/>
<meta name=""viewport"" content=""width=device-width, initial-scale=1.0""/>
<style type=""text/css"">
body {{ margin: 0; }}
table {{ border-spacing: 0; }}
td {{ padding: 0; }}
img {{ border: 0; }}
</style>
</head><body>
{startMarker}
{htmlBody}
{endMarker}
</body>
</html>";

        const string headerTemplate =
            "Version:0.9\r\nStartHTML:{0:0000000000}\r\nEndHTML:{1:0000000000}\r\n" +
            "StartFragment:{2:0000000000}\r\nEndFragment:{3:0000000000}\r\n";

        var startHtml = string.Format(headerTemplate, 0, 0, 0, 0).Length;
        var endHtml = startHtml + Encoding.UTF8.GetByteCount(htmlDoc);

        var fragmentStartInHtml = htmlDoc.IndexOf(startMarker, StringComparison.Ordinal);
        var fragmentEndInHtml = htmlDoc.IndexOf(endMarker, StringComparison.Ordinal);

        var startFragment = startHtml + Encoding.UTF8.GetByteCount(htmlDoc[..fragmentStartInHtml]) +
                            Encoding.UTF8.GetByteCount(startMarker);
        var endFragment = startHtml + Encoding.UTF8.GetByteCount(htmlDoc[..fragmentEndInHtml]);

        return string.Format(headerTemplate, startHtml, endHtml, startFragment, endFragment) + htmlDoc;
    }

    private static string HtmlToPlainText(string html)
    {
        var s = html.Replace("<br>", "\n").Replace("<br/>", "\n").Replace("<br />", "\n");
        s = s.Replace("</p>", "\n").Replace("</div>", "\n");
        s = Regex.Replace(s, "<.*?>", string.Empty);
        s = System.Net.WebUtility.HtmlDecode(s);
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        return s.Trim();
    }
}
