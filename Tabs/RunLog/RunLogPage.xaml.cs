using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClosedXML.Excel;
using Reports.Services.Email;
using Reports.Services.Runs;
using Reports.Services.UI;
using Reports.Utilities;

namespace Reports.Tabs.RunLog;

/// <summary>
/// "מעקב": what the transfer queue did with each fine (filter by outcome and date, export to Excel), and the
/// shared inboxes the fine emails are sent from.
/// </summary>
public partial class RunLogPage : Page
{
    private const string AllItems = "הכל";
    private const string IssuesOnly = "בעיות בלבד";

    private readonly Services.Runs.RunLog _log;
    private readonly CrmEmailSender _emails;
    private readonly INotificationService _notifications;
    private IReadOnlyList<RunLogEntry> _shown = [];

    public RunLogPage(Services.Runs.RunLog log, CrmEmailSender emails, INotificationService notifications)
    {
        InitializeComponent();
        _log = log;
        _emails = emails;
        _notifications = notifications;

        OutcomeFilter.ItemsSource = new[] { AllItems, IssuesOnly }.Concat(RunOutcome.All).ToList();
        OutcomeFilter.SelectedIndex = 0;
        FromDate.SelectedDate = DateTime.Today.AddDays(-7);
        ToDate.SelectedDate = DateTime.Today;

        _log.Changed += (_, _) => Dispatcher.BeginInvoke(Reload);
        Loaded += (_, _) => { ShowInboxes(); Reload(); };
    }

    // ---- Shared inboxes ----

    private void ShowInboxes()
    {
        GotoInbox.Text = InboxText("goto");
        AutotelInbox.Text = InboxText("autotel");
    }

    private string InboxText(string brand) => _emails.InboxFor(brand)?.Label ?? "לא נבחרה תיבה: מיילים לא יישלחו";

    private async void PickInbox_Click(object sender, RoutedEventArgs e)
    {
        var brand = (string)((FrameworkElement)sender).Tag;
        try
        {
            IReadOnlyList<CrmInbox> inboxes;
            using (var scope = Loading.BeginScope($"טוען תיבות מ-CRM של {CrmEmailSender.BrandName(brand)}…", null, cancelable: true))
                inboxes = await _emails.ListInboxesAsync(brand, scope.Token);

            if (inboxes.Count == 0)
            {
                _notifications.Warning("לא נמצאו ב-CRM תורים עם כתובת מייל.");
                return;
            }
            var picked = await _notifications.PickAsync($"תיבת המייל של {CrmEmailSender.BrandName(brand)}", inboxes.Select(i => i.Label).ToList());
            if (picked is not int index) return;

            _emails.SetInbox(brand, inboxes[index]);
            ShowInboxes();
            _notifications.Success($"מעכשיו המיילים של {CrmEmailSender.BrandName(brand)} יישלחו מ-{inboxes[index].Email}.");
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "לא ניתן לטעון את התיבות מה-CRM.");
        }
    }

    private async void SendSamples_Click(object sender, RoutedEventArgs e)
    {
        var brand = (string)((FrameworkElement)sender).Tag;
        if (_emails.InboxFor(brand) is not { } inbox)
        {
            _notifications.Warning("קודם יש לבחור תיבה.");
            return;
        }
        if (!await _notifications.ConfirmAsync("מייל בדיקה",
                $"יישלחו 5 מיילים (כל התבניות, עם דוח לדוגמה) מ-{inbox.Email} אל המשתמש שלך ב-CRM. להמשיך?",
                "שלח", Reports.Resources.UiText.Cancel))
            return;

        try
        {
            int sent;
            using (var scope = Loading.BeginScope("שולח מיילי בדיקה…", null, cancelable: true))
                sent = await _emails.SendSamplesAsync(brand, scope.Token);
            _notifications.Success($"נשלחו {sent} מיילי בדיקה. הם יגיעו לתיבה של המשתמש שלך ב-CRM.");
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "שליחת מיילי הבדיקה נכשלה.");
        }
    }

    // ---- The log ----

    private void Filter_Changed(object sender, EventArgs e)
    {
        if (IsLoaded) Reload();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Reload();

    private void Reload()
    {
        var from = FromDate.SelectedDate ?? DateTime.Today.AddDays(-7);
        var to = (ToDate.SelectedDate ?? DateTime.Today).AddDays(1);
        var filter = OutcomeFilter.SelectedItem as string ?? AllItems;

        _shown = _log.Query(from, to)
            .Where(e => filter switch
            {
                AllItems => true,
                IssuesOnly => e.HasIssue,
                _ => e.Outcome == filter,
            })
            .ToList();
        EntryList.ItemsSource = _shown;

        var created = _shown.Count(e => e.Outcome == RunOutcome.CaseCreated);
        var existing = _shown.Count(e => e.Outcome == RunOutcome.CaseExists);
        var issues = _shown.Count(e => e.HasIssue);
        CountText.Text = $"{_shown.Count} דוחות · {created} קייסים חדשים · {existing} קיימים · {issues} עם בעיה";
    }

    private void EntryList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EntryList.SelectedItem is not RunLogEntry entry) return;
        var url = entry.CaseUrl.Length > 0 ? entry.CaseUrl : entry.CustomerUrl;
        if (url.Length == 0) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { _notifications.Error(ex, "לא ניתן לפתוח את הקישור."); }
    }

    // ---- Copying ----

    /// <summary>Right-click: copy the value under the mouse, the whole row, or the row's CRM links.</summary>
    private void EntryList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.OriginalSource is not DependencyObject source) return;
        if (FindParent<ListViewItem>(source) is not { DataContext: RunLogEntry entry } row) return;
        row.IsSelected = true;

        var cell = (source as TextBlock ?? FindParent<TextBlock>(source))?.Text;
        var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft, PlacementTarget = EntryList };
        if (!string.IsNullOrWhiteSpace(cell)) menu.Items.Add(CopyItem("העתק", cell));
        menu.Items.Add(CopyItem("העתק שורה", RowText(entry)));
        if (entry.CaseUrl.Length > 0) menu.Items.Add(CopyItem("העתק קישור לקייס", entry.CaseUrl));
        if (entry.CustomerUrl.Length > 0) menu.Items.Add(CopyItem("העתק קישור ללקוח", entry.CustomerUrl));
        menu.IsOpen = true;
    }

    private void EntryList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (EntryList.SelectedItem is not RunLogEntry entry) return;
        e.Handled = true;
        Copy(RowText(entry));
    }

    private MenuItem CopyItem(string header, string text)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => Copy(text);
        return item;
    }

    private void Copy(string text)
    {
        try
        {
            Clipboard.SetText(text.Trim());
            _notifications.Info("הועתק.");
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "ההעתקה נכשלה.");
        }
    }

    private static string RowText(RunLogEntry e) => string.Join("\t",
        e.TimeText, e.Profile, e.Fine, e.Car, e.Outcome, e.Customer, e.Email, e.Driver, e.Message);

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        for (var current = child; current is not null;
             current = current is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                 ? System.Windows.Media.VisualTreeHelper.GetParent(current)
                 : LogicalTreeHelper.GetParent(current))
        {
            if (current is T found) return found;
        }
        return null;
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_shown.Count == 0)
        {
            _notifications.Info("אין שורות לייצוא.");
            return;
        }

        try
        {
            using var book = new XLWorkbook();
            var sheet = book.Worksheets.Add("מעקב");
            sheet.RightToLeft = true;
            string[] headers = ["זמן", "פרופיל", "מספר דוח", "רכב", "תוצאה", "לקוח", "מייל", "נהג / לקוח", "הערה", "קייס", "לקוח ב-CRM"];
            for (var c = 0; c < headers.Length; c++) sheet.Cell(1, c + 1).Value = headers[c];
            sheet.Row(1).Style.Font.Bold = true;

            var row = 2;
            foreach (var x in _shown)
            {
                object[] values = [x.TimeText, x.Profile, x.Fine, x.Car, x.Outcome, x.Customer, x.Email, x.Driver, x.Message, x.CaseUrl, x.CustomerUrl];
                for (var c = 0; c < values.Length; c++) sheet.Cell(row, c + 1).Value = values[c]?.ToString() ?? "";
                row++;
            }
            sheet.Columns().AdjustToContents(1, 200, 8, 60);

            var path = Path.Combine(FileFinder.DownloadsPath, $"FinesDesk-מעקב-{DateTime.Now:yyyyMMdd-HHmm}.xlsx");
            book.SaveAs(path);
            _notifications.Success($"נשמר: {Path.GetFileName(path)}", NotificationAction.OpenFile(path));
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "הייצוא נכשל.");
        }
    }
}
