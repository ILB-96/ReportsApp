using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Reports.Services.BetterwayApi;
using Reports.Services.BetterwayExternal;
using Reports.Services.Transfer;
using Reports.Services.UI;

namespace Reports.Tabs.Transfer;

/// <summary>
/// "הסבה": Betterway's fines waiting for transfer. Two sources: the website (all four profiles, through the
/// user's session; each fine goes (case →) Create Driver) or the external API (profiles with keys; each fine
/// goes (case →) Create Customer → transfer). Tick fines and start a queue, or open one fine by its ID.
/// </summary>
public partial class TransferPage : Page
{
    private readonly IBetterwayExternalClient _betterway;
    private readonly IBetterwayReportSearch _webReports;
    private readonly BetterwayKeyStore _keys;
    private readonly BetterwayKeysDialog _keysDialog;
    private readonly TransferFlow _flow;
    private readonly INotificationService _notifications;
    private List<ExternalReport> _all = [];
    private List<BetterwayAccount?> _profiles = [];
    private bool _loadedOnce;
    private HwndSource? _hwnd;
    /// <summary>Columns only website fines have, with their place in the full list.</summary>
    private readonly List<(GridViewColumn Column, int Index)> _webOnlyColumns = [];
    private bool _sourceReady;

    private void SkipUnclear_Click(object sender, RoutedEventArgs e) => _keys.SkipUnclearCustomers = SkipUnclear.IsChecked == true;

    private bool IsWeb => _keys.TransferSource == ReportSource.Web;

    public TransferPage(
        IBetterwayExternalClient betterway,
        IBetterwayReportSearch webReports,
        BetterwayKeyStore keys,
        BetterwayKeysDialog keysDialog,
        TransferFlow flow,
        INotificationService notifications)
    {
        InitializeComponent();
        _betterway = betterway;
        _webReports = webReports;
        _keys = keys;
        SkipUnclear.IsChecked = keys.SkipUnclearCustomers;
        _keysDialog = keysDialog;
        _flow = flow;
        _notifications = notifications;

        CenterColumns();
        var allColumns = ((GridView)ReportList.View).Columns;
        foreach (var c in new[] { CustomerColumn, DriverColumn, MuniColumn })
            _webOnlyColumns.Add((c, allColumns.IndexOf(c)));
        SourceBox.SelectedIndex = IsWeb ? 0 : 1;
        ApplySourceUi();
        _sourceReady = true;

        Loaded += async (_, _) =>
        {
            ShowEnvironment();
            HookHorizontalWheel();
            if (_loadedOnce) return;
            _loadedOnce = true;
            if (IsWeb || _keys.ConfiguredAccounts().Count > 0) await RefreshAsync();
            else CountText.Text = "אין מפתחות Betterway. לחץ על \"מפתחות Betterway\" כדי להוסיף.";
        };
        Unloaded += (_, _) => UnhookHorizontalWheel();

        // Temporary: some clicks on this page are lost; this logs what happens to them.
        ClickDiagnostics.Attach(this, ReportList, ListCreateCase, SkipUnclear, IncludeRejected, IdCreateCase);
    }

    public async Task RefreshAsync()
    {
        try
        {
            using var scope = Loading.BeginScope("טוען דוחות מ-Betterway...", "", cancelable: true);
            var includeRejected = IncludeRejected.IsChecked == true;
            var (reports, problems) = IsWeb
                ? await _webReports.GetMissingDocumentReportsAsync(includeRejected, scope.Token)
                : await _betterway.GetAllAwaitingReportsAsync(includeRejected, scope.Token);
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
        var profile = ProfileFilter.SelectedIndex > 0 && ProfileFilter.SelectedIndex < _profiles.Count
            ? _profiles[ProfileFilter.SelectedIndex]
            : null;
        var view = CollectionViewSource.GetDefaultView(ReportList.ItemsSource);
        view.Filter = text.Length == 0 && profile is null
            ? null
            : o => o is ExternalReport r &&
                   (profile is null || r.Account == profile) &&
                   (text.Length == 0 ||
                    $"{r.PlateNumber} {r.ReportNumber} {r.MunicipalityId} {r.CustomerName} {r.DriverName} {r.Municipality} {r.Address} {r.AccountName} {r.Id}"
                        .Contains(text, StringComparison.OrdinalIgnoreCase));
        UpdateCounts();
    }

    private void ProfileFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    /// <summary>The check column's header: ticks every fine shown, or clears them when all are ticked.</summary>
    private void ReportList_HeaderClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } column } || column != CheckColumn) return;
        e.Handled = true;

        var shown = ReportList.Items.Cast<object>().ToList();
        if (shown.Count == 0) return;
        if (shown.All(ReportList.SelectedItems.Contains))
            foreach (var item in shown) ReportList.SelectedItems.Remove(item);
        else
            foreach (var item in shown.Where(i => !ReportList.SelectedItems.Contains(i))) ReportList.SelectedItems.Add(item);
    }

    /// <summary>Header box: ticked when every shown fine is, partly when some are.</summary>
    private void UpdateSelectAllBox()
    {
        var shown = ReportList.Items.Cast<object>().ToList();
        var ticked = shown.Count(ReportList.SelectedItems.Contains);
        SelectAllBox.IsChecked = ticked == 0 ? false : ticked == shown.Count ? true : null;
    }

    /// <summary>"כל הפרופילים" and every profile: all four from the website, those with keys from the API.</summary>
    private void FillProfiles()
    {
        var current = ProfileFilter.SelectedIndex > 0 && ProfileFilter.SelectedIndex < _profiles.Count
            ? _profiles[ProfileFilter.SelectedIndex]
            : null;
        var accounts = IsWeb ? Enum.GetValues<BetterwayAccount>().ToList() : _keys.ConfiguredAccounts().ToList();
        _profiles = [null, .. accounts.Select(a => (BetterwayAccount?)a)];
        ProfileFilter.ItemsSource = _profiles.Select(a => a is { } x ? BetterwayKeyStore.AccountName(x) : "כל הפרופילים").ToList();
        ProfileFilter.SelectedIndex = Math.Max(0, _profiles.IndexOf(current));
    }

    /// <summary>Headers and cells centered (DisplayMemberBinding cells can't be aligned, so they become templates).</summary>
    private void CenterColumns()
    {
        if (ReportList.View is not GridView grid) return;

        var header = new Style(typeof(GridViewColumnHeader), TryFindResource(typeof(GridViewColumnHeader)) as Style);
        header.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
        grid.ColumnHeaderContainerStyle = header;

        var item = new Style(typeof(ListViewItem), ReportList.ItemContainerStyle ?? TryFindResource(typeof(ListViewItem)) as Style);
        item.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        ReportList.ItemContainerStyle = item;

        // Hovering a cell shows its whole value, wrapped (the reason as Betterway wrote it).
        var tip = new Style(typeof(ToolTip), TryFindResource(typeof(ToolTip)) as Style);
        var tipText = new FrameworkElementFactory(typeof(TextBlock));
        tipText.SetBinding(TextBlock.TextProperty, new Binding());
        tipText.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        tipText.SetValue(MaxWidthProperty, 450.0);
        tip.Setters.Add(new Setter(ContentControl.ContentTemplateProperty, new DataTemplate { VisualTree = tipText }));
        ReportList.Resources[typeof(ToolTip)] = tip;

        foreach (var column in grid.Columns)
        {
            if (column.DisplayMemberBinding is not Binding binding) continue;
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, binding);
            if (binding.Path.Path == nameof(ExternalReport.CauseText))
                text.SetBinding(ToolTipProperty, new Binding(nameof(ExternalReport.Cause)));
            else if (binding.Path.Path == nameof(ExternalReport.Address))
                text.SetBinding(ToolTipProperty, binding);
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            column.DisplayMemberBinding = null;
            column.CellTemplate = new DataTemplate { VisualTree = text };
        }
    }

    /// <summary>
    /// Right-click: copy the cell under the mouse, or its whole row. A click still ticks rows, so the cells
    /// themselves stay plain text. The right-click doesn't change which rows are ticked.
    /// </summary>
    private void ReportList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.OriginalSource is not DependencyObject source) return;
        if (FindParent<ListViewItem>(source)?.DataContext is not ExternalReport report) return;

        // The reason cell shows one line; copying it gives Betterway's full text.
        var block = source as TextBlock ?? FindParent<TextBlock>(source);
        var cell = block?.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == nameof(ExternalReport.CauseText)
            ? report.Cause
            : block?.Text;

        var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft, PlacementTarget = ReportList };
        if (!string.IsNullOrWhiteSpace(cell))
            menu.Items.Add(CopyItem("העתק", cell));
        menu.Items.Add(CopyItem("העתק שורה", RowText(report)));
        menu.IsOpen = true;
    }

    private MenuItem CopyItem(string header, string text)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) =>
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
        };
        return item;
    }

    private static string RowText(ExternalReport r) => string.Join("	",
        r.AccountName, r.ReportNumber, r.PlateNumber, r.CustomerName, r.DriverName, r.MunicipalityId, r.DateText, r.Municipality, r.AmountText, r.RejectedText, r.CauseText, r.Address);

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        var current = child is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(child) : LogicalTreeHelper.GetParent(child);
        while (current is not null and not T)
            current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        return current as T;
    }

    /// <summary>Shift + wheel scrolls the table sideways.</summary>
    private void ReportList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 || ListScroller() is not { } scroller) return;
        scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    // A tilting wheel or a touchpad's sideways swipe (WM_MOUSEHWHEEL), which WPF doesn't handle itself.
    private const int WmMouseHWheel = 0x020E;

    private void HookHorizontalWheel()
    {
        if (_hwnd is not null || PresentationSource.FromVisual(this) is not HwndSource source) return;
        _hwnd = source;
        _hwnd.AddHook(OnWindowMessage);
    }

    private void UnhookHorizontalWheel()
    {
        _hwnd?.RemoveHook(OnWindowMessage);
        _hwnd = null;
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmMouseHWheel || !ReportList.IsMouseOver || ListScroller() is not { } scroller) return IntPtr.Zero;
        var delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
        // Right to left: tilting right moves toward the start of the row.
        scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - delta);
        handled = true;
        return IntPtr.Zero;
    }

    private ScrollViewer? ListScroller() => FindChild<ScrollViewer>(ReportList);

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    private void Reports_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCounts();

    private void UpdateCounts()
    {
        var shown = ReportList.ItemsSource is null ? 0 : CollectionViewSource.GetDefaultView(ReportList.ItemsSource).Cast<object>().Count();
        var selected = ReportList.SelectedItems.Count;
        if (_all.Count > 0 || ReportList.ItemsSource is not null)
            CountText.Text = $"{_all.Count} דוחות{(shown != _all.Count ? $", מוצגים {shown}" : "")}, נבחרו {selected}";
        UpdateSelectAllBox();
        StartButton.IsEnabled = selected > 0;
        StartButton.Content = selected > 0 ? $"{StartButtonCaption} ({selected})" : StartButtonCaption;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        // In the order shown (newest first).
        var chosen = ReportList.Items.Cast<ExternalReport>().Where(r => ReportList.SelectedItems.Contains(r)).ToList();
        if (chosen.Count == 0) return;
        ReportList.SelectedItems.Clear();
        await _flow.StartAsync(chosen, createCase: ListCreateCase.IsChecked == true, skipUnclear: SkipUnclear.IsChecked == true);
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
            if (IsWeb)
            {
                // The website list is the search: by Betterway ID, report number or municipality ID.
                if (_all.Count == 0) await RefreshAsync();
                report = _all.FirstOrDefault(r =>
                    r.Id.ToString() == text ||
                    string.Equals(r.ReportNumber, text, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r.MunicipalityId, text, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                using var scope = Loading.BeginScope("מחפש את הדוח ב-Betterway...", "", cancelable: true);
                report = await _betterway.FindReportAsync(text, scope.Token);
            }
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
        await _flow.StartAsync([report], createCase: IdCreateCase.IsChecked == true, skipUnclear: SkipUnclear.IsChecked == true);
    }

    private async void Keys_Click(object sender, RoutedEventArgs e)
    {
        if (!await _keysDialog.ShowAsync()) return;
        ShowEnvironment();
        FillProfiles();
        await RefreshAsync();
    }

    private async void SourceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_sourceReady) return;
        _keys.TransferSource = SourceBox.SelectedIndex == 0 ? ReportSource.Web : ReportSource.Api;
        ApplySourceUi();
        _all = [];
        ReportList.ItemsSource = null;
        CountText.Text = "";
        if (IsWeb || _keys.ConfiguredAccounts().Count > 0) await RefreshAsync();
        else CountText.Text = "אין מפתחות Betterway. לחץ על \"מפתחות Betterway\" כדי להוסיף.";
    }

    /// <summary>What differs between the sources: the keys, the municipality ID column, the profiles, the texts.</summary>
    private void ApplySourceUi()
    {
        var web = IsWeb;
        ApiPanel.Visibility = web ? Visibility.Collapsed : Visibility.Visible;
        ListTitle.Text = web ? "דוחות להסבה לנהג (Betterway)" : "דוחות שממתינים להסבה (API)";
        ReportIdBox.PlaceholderText = web ? "מזהה Betterway, מספר דוח או מזהה עיריה" : "מזהה Betterway או מספר הדוח";
        StartButtonCaption = web ? "צור נהגים לנבחרים" : "התחל עם הנבחרים";

        var columns = ((GridView)ReportList.View).Columns;
        foreach (var (column, index) in _webOnlyColumns)
        {
            if (web && !columns.Contains(column)) columns.Insert(Math.Min(index, columns.Count), column);
            if (!web && columns.Contains(column)) columns.Remove(column);
        }

        FillProfiles();
        UpdateCounts();
    }

    private string StartButtonCaption { get; set; } = "התחל עם הנבחרים";

    private void ShowEnvironment() =>
        EnvironmentText.Text = _keys.Environment == BetterwayEnvironment.Production ? "Production" : "Sandbox (בדיקות)";
}
