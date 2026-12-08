using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.UI;
using Wpf.Ui;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;
using PasswordBox = System.Windows.Controls.PasswordBox;

namespace Reports.Services.BetterwayExternal;

/// <summary>
/// "מפתחות Betterway": the environment (sandbox/production) and each account's key and secret.
/// Saved secrets are never shown again; an empty box keeps what is saved.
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

        var rows = new List<(BetterwayAccount Account, TextBox Key, PasswordBox Secret, TextBlock State)>();
        AddRow(grid, 0, new TextBlock { Text = "פרופיל", FontWeight = FontWeights.SemiBold },
            new TextBlock { Text = "ApiKey", FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 4) },
            new TextBlock { Text = "ApiSecret", FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 4) });

        var row = 1;
        foreach (var account in Enum.GetValues<BetterwayAccount>())
        {
            var state = new TextBlock { FontSize = 11, Opacity = 0.7 };
            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
            name.Children.Add(new TextBlock { Text = BetterwayKeyStore.AccountName(account) });
            name.Children.Add(state);
            var key = new TextBox { FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(8, 0, 0, 6), MinWidth = 180 };
            var secret = new PasswordBox { FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(8, 0, 0, 6), MinWidth = 180 };
            AddRow(grid, row++, name, key, secret);
            rows.Add((account, key, secret, state));
        }

        void ShowState()
        {
            var env = environment.SelectedIndex == 1 ? BetterwayEnvironment.Production : BetterwayEnvironment.Sandbox;
            foreach (var r in rows)
            {
                var saved = keys.Get(r.Account, env);
                r.State.Text = saved is null ? "אין מפתח" : "שמור";
                r.Key.Text = saved?.Key ?? "";
                r.Secret.Password = "";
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
            Text = "הסיסמאות נשמרות ב-Windows Credential Manager של המשתמש שלך. סיסמא ריקה = נשאר מה שנשמר.",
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
        foreach (var r in rows)
        {
            var key = r.Key.Text.Trim();
            var secret = r.Secret.Password;
            var saved = keys.Get(r.Account, chosen);
            if (key.Length == 0)
            {
                if (saved is not null) keys.Delete(r.Account, chosen);
                continue;
            }
            if (secret.Length == 0 && saved is null) continue;           // a key without a secret: nothing to save
            keys.Save(r.Account, chosen, new BetterwayApiKey(key, secret.Length > 0 ? secret : saved!.Secret));
        }

        AppLog.Info($"Betterway keys saved ({chosen}): {string.Join(", ", keys.ConfiguredAccounts())}");
        notifications.Success($"מפתחות Betterway נשמרו ({(chosen == BetterwayEnvironment.Production ? "Production" : "Sandbox")}).");
        return true;
    }

    private static void AddRow(Grid grid, int row, UIElement a, UIElement b, UIElement c)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(a, row); Grid.SetColumn(a, 0);
        Grid.SetRow(b, row); Grid.SetColumn(b, 1);
        Grid.SetRow(c, row); Grid.SetColumn(c, 2);
        grid.Children.Add(a); grid.Children.Add(b); grid.Children.Add(c);
    }
}
