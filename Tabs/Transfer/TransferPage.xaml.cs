using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Reports.Services.BetterwayExternal;
using Reports.Services.Transfer;
using Reports.Services.UI;

namespace Reports.Tabs.Transfer;

/// <summary>
/// "הסבה": Betterway's fines waiting for transfer (all accounts with keys). Tick fines and start a queue, or
/// open one fine by its ID. Each fine then goes (case →) Create Customer → transfer.
/// </summary>
public partial class TransferPage : Page
{
    private readonly IBetterwayExternalClient _betterway;
    private readonly BetterwayKeyStore _keys;
    private readonly BetterwayKeysDialog _keysDialog;
    private readonly TransferFlow _flow;
    private readonly INotificationService _notifications;
    private List<ExternalReport> _all = [];
    private bool _loadedOnce;

    public TransferPage(
        IBetterwayExternalClient betterway,
        BetterwayKeyStore keys,
        BetterwayKeysDialog keysDialog,
        TransferFlow flow,
        INotificationService notifications)
    {
        InitializeComponent();
        _betterway = betterway;
        _keys = keys;
        _keysDialog = keysDialog;
        _flow = flow;
        _notifications = notifications;

        Loaded += async (_, _) =>
        {
            ShowEnvironment();
            if (_loadedOnce) return;
            _loadedOnce = true;
            if (_keys.ConfiguredAccounts().Count > 0) await RefreshAsync();
            else CountText.Text = "אין מפתחות Betterway. לחץ על \"מפתחות Betterway\" כדי להוסיף.";
        };
    }

    public async Task RefreshAsync()
    {
        try
        {
            using var scope = Loading.BeginScope("טוען דוחות מ-Betterway...", "", cancelable: true);
            var (reports, problems) = await _betterway.GetAllAwaitingReportsAsync(IncludeRejected.IsChecked == true, scope.Token);
            _all = reports.ToList();
            ReportList.ItemsSource = _all;
            ApplyFilter();
            if (problems.Count > 0) _notifications.Warning(string.Join("\n", problems));
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "טעינת הדוחות מ-Betterway נכשלה.");
        }
        UpdateCounts();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private void Filter_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        if (ReportList.ItemsSource is null) return;
        var text = FilterBox.Text.Trim();
        var view = CollectionViewSource.GetDefaultView(ReportList.ItemsSource);
        view.Filter = text.Length == 0
            ? null
            : o => o is ExternalReport r &&
                   ($"{r.PlateNumber} {r.ReportNumber} {r.Municipality} {r.Address} {r.AccountName} {r.Id}")
                   .Contains(text, StringComparison.OrdinalIgnoreCase);
        UpdateCounts();
    }

    private void Reports_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCounts();

    private void UpdateCounts()
    {
        var shown = ReportList.ItemsSource is null ? 0 : CollectionViewSource.GetDefaultView(ReportList.ItemsSource).Cast<object>().Count();
        var selected = ReportList.SelectedItems.Count;
        if (_all.Count > 0 || ReportList.ItemsSource is not null)
            CountText.Text = $"{_all.Count} דוחות{(shown != _all.Count ? $", מוצגים {shown}" : "")}, נבחרו {selected}";
        StartButton.IsEnabled = selected > 0;
        StartButton.Content = selected > 0 ? $"התחל עם הנבחרים ({selected})" : "התחל עם הנבחרים";
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        // In the order shown (newest first).
        var chosen = ReportList.Items.Cast<ExternalReport>().Where(r => ReportList.SelectedItems.Contains(r)).ToList();
        if (chosen.Count == 0) return;
        ReportList.SelectedItems.Clear();
        await _flow.StartAsync(chosen, createCase: ListCreateCase.IsChecked == true);
    }

    private async void OpenById_Click(object sender, RoutedEventArgs e) => await OpenByIdAsync();

    private async void ReportIdBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await OpenByIdAsync();
    }

    private async Task OpenByIdAsync()
    {
        var text = ReportIdBox.Text.Trim();
        if (text.Length == 0)
        {
            _notifications.Warning("הזן מזהה Betterway או מספר דוח.");
            return;
        }

        ExternalReport? report;
        try
        {
            using var scope = Loading.BeginScope("מחפש את הדוח ב-Betterway...", "", cancelable: true);
            report = await _betterway.FindReportAsync(text, scope.Token);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "חיפוש הדוח ב-Betterway נכשל.");
            return;
        }

        if (report is null)
        {
            _notifications.Warning($"הדוח {text} לא נמצא ברשימת הדוחות שממתינים להסבה (כולל נדחו) באף פרופיל.");
            return;
        }

        ReportIdBox.Text = string.Empty;
        await _flow.StartAsync([report], createCase: IdCreateCase.IsChecked == true);
    }

    private async void Keys_Click(object sender, RoutedEventArgs e)
    {
        if (!await _keysDialog.ShowAsync()) return;
        ShowEnvironment();
        await RefreshAsync();
    }

    private void ShowEnvironment() =>
        EnvironmentText.Text = _keys.Environment == BetterwayEnvironment.Production ? "Production" : "Sandbox (בדיקות)";
}
