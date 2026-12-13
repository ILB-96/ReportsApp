using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.UI;
using Wpf.Ui;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;

namespace Reports;

public partial class MainWindow
{
    private static readonly Dictionary<Type, (string Title, string Subtitle)> PageInfo = new()
    {
        [typeof(Tabs.SignatureForm)] = ("טופס חתימה", "ממלא את תבנית החתימה (אוטותל / גוטו) ושומר קובץ Word בתיקיית ההורדות."),
        [typeof(Tabs.CreateCustomerRequest)] = ("בקשת שיוך לקוח", "פותח טיוטת מייל לבקשת שיוך לקוח לרכב לטווח זמנים."),
        [typeof(Tabs.CreateOperationMail)] = ("מייל תפעול", "מאחזר דוח מקייס ב-CRM ופותח טיוטת מייל לתפעול."),
        [typeof(Tabs.CreateAgreement.CreateAgreement)] = ("יצירת הסכם", "מאחזר את פרטי הלקוח מה-CRM ומייצר מסמך הסכם."),
        [typeof(Tabs.CreateReservation.CreateReservationPage)] = ("נהג + קבלת הזמנה", "מאחזר נהג והזמנה, יוצר את הנהג ומפיק קבלת הזמנה."),
        [typeof(Tabs.CreateDeposition.CreateDeposition)] = ("יצירת תצהיר", "מאחזר את פרטי הנהג וההזמנה ומפיק תצהיר PDF."),
        [typeof(Tabs.ShortcutsPage)] = ("קיצורים", "תבניות מייל מוכנות להעתקה ללוח."),
        [typeof(Tabs.CreateDriver.DriverCustomerPage)] = ("נהג / לקוח", "נהג: יוצר נהג וחוזה ב-Betterway. לקוח: מסב את הדוח ללקוח דרך ה-API."),
        [typeof(Tabs.CreateIncident.CreateIncident)] = ("קייס דוח חניה", "מאחזר את פרטי הדוח ופותח קייס ב-CRM."),
        [typeof(Tabs.Transfer.TransferPage)] = ("הסבת דוחות", "דוחות שממתינים להסבה ב-Betterway: בחר דוחות, מצא את הלקוח, פתח קייס והסב."),
        [typeof(Tabs.RunLog.RunLogPage)] = ("מעקב", "מה נעשה עם כל דוח בתורי ההסבה (קייס, מייל, נהג / לקוח), ותיבות המייל המשותפות."),
    };

    private readonly UserSettingsService _settings;
    private readonly ChromeSyncStore _syncStore;
    private readonly NotificationService _notifications;
    private readonly DispatcherTimer _statusTimer;
    private object? _currentPage;

    public MainWindow(
        INavigationViewPageProvider pageProvider,
        IContentDialogService contentDialogService,
        NotificationService notifications,
        UserSettingsService settings,
        ChromeSyncStore syncStore)
    {
        InitializeComponent();

        _settings = settings;
        _syncStore = syncStore;
        _notifications = notifications;

        RootNavigation.SetPageProviderService(pageProvider);
        contentDialogService.SetDialogHost(RootContentDialogPresenter);
        notifications.AttachBanner(Banner);

        RootNavigation.Navigated += OnNavigated;
        PreviewKeyDown += OnPreviewKeyDown;
        SourceInitialized += (_, _) => RestoreWindowPlacement();
        Closing += OnClosing;

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += (_, _) => UpdateChromeStatus();
        _statusTimer.Start();
        UpdateChromeStatus();

        Loaded += (_, _) =>
        {
            var start = PageInfo.Keys.FirstOrDefault(t => t.FullName == _settings.Current.LastPage)
                        ?? typeof(Tabs.SignatureForm);
            RootNavigation.Navigate(start);
        };
    }

    // ---- Navigation / header ----

    /// <summary>Opens a page as if its menu item was clicked (e.g. the case page handing over to Create Driver).</summary>
    public void NavigateTo(Type pageType) => RootNavigation.Navigate(pageType);

    private void OnNavigated(NavigationView sender, NavigatedEventArgs args)
    {
        _currentPage = args.Page;
        var type = args.Page?.GetType();
        if (type is null) return;

        if (PageInfo.TryGetValue(type, out var info))
        {
            PageTitle.Text = info.Title;
            PageSubtitle.Text = info.Subtitle;
        }

        _settings.Current.LastPage = type.FullName;

        // Put the caret in the first field so the user can start typing right away.
        if (args.Page is FrameworkElement page)
            page.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FocusHelper.FocusFirstInput(page));
    }

    // ---- Keyboard ----

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        // While a dialog is open, Enter/Esc belong to it — never to the page's default/cancel buttons behind it.
        if (RootContentDialogPresenter.Content is not null)
        {
            if (e.Key is Key.Enter or Key.Escape &&
                !IsInside(Keyboard.FocusedElement as DependencyObject, RootContentDialogPresenter))
            {
                e.Handled = true;
            }
            return;
        }

        // Ctrl+1…9 → menu item
        if (ctrl && e.Key is >= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9)
        {
            var index = e.Key >= Key.NumPad1 ? e.Key - Key.NumPad1 : e.Key - Key.D1;
            if (index < RootNavigation.MenuItems.Count &&
                RootNavigation.MenuItems[index] is NavigationViewItem { TargetPageType: { } target })
            {
                RootNavigation.Navigate(target);
                e.Handled = true;
            }
            return;
        }

        // Ctrl+Enter → main action of the current step (works even inside multi-line boxes)
        if (ctrl && e.Key == Key.Enter && _currentPage is DependencyObject page)
        {
            var button = FocusHelper.FindVisible<Button>(page, b => b.IsDefault && b.IsEnabled);
            if (button is not null)
            {
                Invoke(button);
                e.Handled = true;
            }
            return;
        }

        // Esc → close the banner first; otherwise WPF routes it to the step's IsCancel ("חזרה") button.
        if (e.Key == Key.Escape && Banner.IsShowing)
        {
            _notifications.Dismiss();
            e.Handled = true;
        }
    }

    private static bool IsInside(DependencyObject? element, DependencyObject container)
    {
        for (var current = element; current is not null;
             current = current is Visual or System.Windows.Media.Media3D.Visual3D
                 ? VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current)
                 : LogicalTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, container)) return true;
        }

        return false;
    }

    private static void Invoke(Button button)
    {
        // Commit the focused TextBox binding first (UpdateSourceTrigger may be LostFocus).
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox tb)
            tb.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();

        if (new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke) is IInvokeProvider invoker)
            invoker.Invoke();
    }

    // ---- Chrome extension status ----

    private void UpdateChromeStatus()
    {
        var last = _syncStore.LastSyncUtc;
        var connected = _syncStore.IsConnected;

        ChromeStatusIcon.Symbol = connected ? SymbolRegular.PlugConnected20 : SymbolRegular.PlugDisconnected20;
        ChromeStatusIcon.Foreground = (Brush)FindResource(connected ? "StatusOkBrush" : "StatusBadBrush");

        var detail = _syncStore.ListenerUnavailable
            ? UiText.ChromePortInUse
            : connected
                ? $"עודכן לפני {(int)(DateTime.UtcNow - last!.Value).TotalSeconds} שנ׳"
                : last is null
                    ? UiText.ChromeNotConnectedHelp
                    : $"עדכון אחרון לפני {(int)(DateTime.UtcNow - last.Value).TotalMinutes} דק׳. {UiText.ChromeNotConnectedHelp}";

        ChromeStatus.ToolTip = $"{(connected ? UiText.ChromeConnected : UiText.ChromeDisconnected)}{Environment.NewLine}{detail}";
    }

    // ---- Window placement ----

    private void RestoreWindowPlacement()
    {
        var s = _settings.Current;
        if (s.WindowWidth is not { } w || s.WindowHeight is not { } h) return;

        Width = Math.Max(MinWidth, w);
        Height = Math.Max(MinHeight, h);

        if (s.WindowLeft is { } left && s.WindowTop is { } top && IsOnScreen(left, top, Width, Height))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }

        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private static bool IsOnScreen(double left, double top, double width, double height) =>
        left + width > SystemParameters.VirtualScreenLeft + 50 &&
        top >= SystemParameters.VirtualScreenTop - 10 &&
        left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 50 &&
        top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 50;

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _statusTimer.Stop();
        var s = _settings.Current;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.WindowLeft = bounds.Left;
        s.WindowTop = bounds.Top;
        s.WindowWidth = bounds.Width;
        s.WindowHeight = bounds.Height;
        s.WindowMaximized = WindowState == WindowState.Maximized;
        _settings.Save();
    }
}
