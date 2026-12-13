using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.UI;
using Wpf.Ui;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using PasswordBox = System.Windows.Controls.PasswordBox;
using CheckBox = System.Windows.Controls.CheckBox;

namespace Reports.Services.BetterwayExternal;

/// <summary>
/// "מפתחות Betterway": the environment (sandbox/production) and each account's key and secret.
/// Saved keys and secrets are never shown again (only the key's last characters, to tell keys apart);
/// an empty box keeps what is saved, and "מחק" deletes a profile's keys.
/// </summary>
public sealed class BetterwayKeysDialog(IContentDialogService dialogs, BetterwayKeyStore keys, INotificationService notifications)
{
    public async Task<bool> ShowAsync()
    {
        var environment = new ComboBox
        {
            ItemsSource = new[] { "Sandbox (בדיקות)", "Production (אמיתי)" },
            SelectedIndex = keys.Environment == BetterwayEnvironment.Production ? 1 : 0,
            Margin = new Thickness(0, 4, 0, 12),
        };

        var grid = new Grid { FlowDirection = FlowDirection.RightToLeft };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var rows = new List<(BetterwayAccount Account, PasswordBox Key, PasswordBox Secret, TextBlock State, CheckBox Delete)>();
        AddRow(grid, 0, new TextBlock { Text = "פרופיל", FontWeight = FontWeights.SemiBold },
            new TextBlock { Text = "ApiKey", FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 4) },
            new TextBlock { Text = "ApiSecret", FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 4) },
            new TextBlock());

        var row = 1;
        foreach (var account in Enum.GetValues<BetterwayAccount>())
        {
            var state = new TextBlock { FontSize = 11, Opacity = 0.7 };
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            name.Children.Add(new TextBlock { Text = BetterwayKeyStore.AccountName(account) });
            name.Children.Add(state);
            var key = new PasswordBox { FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(8, 0, 0, 6), MinWidth = 180 };
            var secret = new PasswordBox { FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(8, 0, 0, 6), MinWidth = 180 };
            var delete = new CheckBox { Content = "מחק", Margin = new Thickness(8, 0, 0, 6), MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            AddRow(grid, row++, name, key, secret, delete);
            rows.Add((account, key, secret, state, delete));
        }

        void ShowState()
        {
            var env = environment.SelectedIndex == 1 ? BetterwayEnvironment.Production : BetterwayEnvironment.Sandbox;
            foreach (var r in rows)
            {
                var saved = keys.Get(r.Account, env);
                r.State.Text = saved is null ? "אין מפתח" : $"שמור (…{Tail(saved.Key)})";
                r.Key.Password = "";
                r.Secret.Password = "";
                r.Delete.IsChecked = false;
                r.Delete.IsEnabled = saved is not null;
            }
        }
        environment.SelectionChanged += (_, _) => ShowState();
        ShowState();

        var content = new StackPanel { MinWidth = 520 };
        content.Children.Add(new TextBlock { Text = "סביבה" });
        content.Children.Add(environment);
        content.Children.Add(grid);
        content.Children.Add(new TextBlock
        {
            Text = "המפתחות נשמרים מוצפנים ב-Windows Credential Manager של המשתמש שלך ולא מוצגים שוב. שדה ריק = נשאר מה שנשמר. כדי להחליף, הזן מפתח חדש (ו/או סוד חדש).",
            TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 8, 0, 0),
        });

        var dialog = new ContentDialog
        {
            Title = "מפתחות Betterway",
            Content = content,
            PrimaryButtonText = "שמור",
            CloseButtonText = UiText.Cancel,
            FlowDirection = FlowDirection.RightToLeft,
            DefaultButton = ContentDialogButton.Primary,
            DialogMaxWidth = 760,
        };

        if (await dialogs.ShowAsync(dialog, CancellationToken.None) != ContentDialogResult.Primary) return false;

        var chosen = environment.SelectedIndex == 1 ? BetterwayEnvironment.Production : BetterwayEnvironment.Sandbox;
        keys.Environment = chosen;
        var incomplete = new List<string>();
        foreach (var r in rows)
        {
            var key = r.Key.Password.Trim();
            var secret = r.Secret.Password;
            var saved = keys.Get(r.Account, chosen);
            if (r.Delete.IsChecked == true)
            {
                if (saved is not null) keys.Delete(r.Account, chosen);
                continue;
            }
            if (key.Length == 0 && secret.Length == 0) continue;           // keep what is saved
            if (saved is null && (key.Length == 0 || secret.Length == 0))
            {
                incomplete.Add(BetterwayKeyStore.AccountName(r.Account));   // a new profile needs both
                continue;
            }
            keys.Save(r.Account, chosen, new BetterwayApiKey(
                key.Length > 0 ? key : saved!.Key,
                secret.Length > 0 ? secret : saved!.Secret));
        }
        if (incomplete.Count > 0)
            notifications.Warning($"לא נשמר (חסר מפתח או סוד): {string.Join(", ", incomplete)}");

        AppLog.Info($"Betterway keys saved ({chosen}): {string.Join(", ", keys.ConfiguredAccounts())}");
        notifications.Success($"מפתחות Betterway נשמרו ({(chosen == BetterwayEnvironment.Production ? "Production" : "Sandbox")}).");
        return true;
    }

    private static void AddRow(Grid grid, int row, params UIElement[] cells)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetRow(cells[i], row);
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
    }

    /// <summary>The key's last 3 characters: enough to tell keys apart, useless on their own.</summary>
    private static string Tail(string key) => key.Length <= 6 ? "" : key[^3..];
}
