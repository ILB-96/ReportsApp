using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Reports.Services.UI;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;

namespace Reports.Controls
{
    /// <summary>
    /// The single app-wide notification banner (hosted once in MainWindow).
    /// Use <see cref="INotificationService"/> rather than calling this directly.
    /// </summary>
    public partial class OverlayBanner : UserControl
    {
        private int _version;

        public OverlayBanner()
        {
            InitializeComponent();
        }

        public bool IsShowing => Banner.Visibility == Visibility.Visible;

        public async void Show(
            NotificationKind kind,
            string message,
            string? details,
            IReadOnlyList<NotificationAction>? actions,
            TimeSpan? autoClose)
        {
            var version = ++_version;

            var accent = kind switch
            {
                NotificationKind.Success => Find("SystemFillColorSuccessBrush", Color.FromRgb(0x0F, 0x7B, 0x0F)),
                NotificationKind.Error => Find("SystemFillColorCriticalBrush", Color.FromRgb(0xC4, 0x2B, 0x1C)),
                NotificationKind.Warning => Find("SystemFillColorCautionBrush", Color.FromRgb(0x9D, 0x5D, 0x00)),
                _ => Find("SystemAccentColorPrimaryBrush", Color.FromRgb(0x00, 0x5F, 0xB8)),
            };

            Icon.Symbol = kind switch
            {
                NotificationKind.Success => SymbolRegular.CheckmarkCircle20,
                NotificationKind.Error => SymbolRegular.ErrorCircle20,
                NotificationKind.Warning => SymbolRegular.Warning20,
                _ => SymbolRegular.Info20,
            };
            Icon.Filled = true;
            Icon.Foreground = accent;
            Banner.BorderBrush = accent;

            Message.Text = message;

            // Rebuild action buttons, keeping the details toggle.
            for (var i = ActionsPanel.Children.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(ActionsPanel.Children[i], DetailsButton))
                    ActionsPanel.Children.RemoveAt(i);
            }

            if (actions is not null)
            {
                foreach (var action in actions)
                {
                    var btn = new Button
                    {
                        Content = action.Text,
                        Appearance = ControlAppearance.Secondary,
                        Padding = new Thickness(10, 3, 10, 3),
                        Margin = new Thickness(0, 0, 6, 0),
                    };
                    btn.Click += (_, _) =>
                    {
                        try { action.Invoke(); }
                        catch (Exception ex) { AppLog.Error(ex, "Banner action failed"); }
                        Hide();
                    };
                    ActionsPanel.Children.Insert(ActionsPanel.Children.Count - 1, btn);
                }
            }

            DetailsText.Text = details ?? string.Empty;
            DetailsText.Visibility = Visibility.Collapsed;
            DetailsChevron.Symbol = SymbolRegular.ChevronDown16;
            DetailsButton.Visibility = string.IsNullOrWhiteSpace(details) ? Visibility.Collapsed : Visibility.Visible;

            ActionsPanel.Visibility = ActionsPanel.Children.Count > 1 || DetailsButton.Visibility == Visibility.Visible
                ? Visibility.Visible
                : Visibility.Collapsed;

            Banner.Visibility = Visibility.Visible;
            (Resources["ShowStoryboard"] as Storyboard)?.Begin();

            if (autoClose is { } delay)
            {
                await Task.Delay(delay);
                // Only auto-close if nothing newer replaced us and the user isn't reading details.
                if (version == _version && DetailsText.Visibility != Visibility.Visible)
                    Hide();
            }
        }

        public async void Hide()
        {
            if (!IsShowing) return;
            var version = ++_version;

            (Resources["HideStoryboard"] as Storyboard)?.Begin();
            await Task.Delay(220);

            if (version == _version)
                Banner.Visibility = Visibility.Collapsed;
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Hide();

        private void Details_Click(object sender, RoutedEventArgs e)
        {
            var open = DetailsText.Visibility != Visibility.Visible;
            DetailsText.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            DetailsChevron.Symbol = open ? SymbolRegular.ChevronUp16 : SymbolRegular.ChevronDown16;
        }

        private Brush Find(string key, Color fallback) =>
            TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);
    }
}
