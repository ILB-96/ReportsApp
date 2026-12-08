using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Reports.Controls;
using Reports.Resources;
using Wpf.Ui;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Reports.Services.UI;

public enum NotificationKind { Info, Success, Warning, Error }

public sealed record NotificationAction(string Text, Action Invoke)
{
    public static NotificationAction OpenFile(string path) =>
        new(UiText.OpenFile, () => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));

    /// <summary>Opens a folder, or the folder containing a file with the file selected.</summary>
    public static NotificationAction OpenFolder(string path) =>
        new(UiText.OpenFolder, () => Process.Start(new ProcessStartInfo("explorer.exe",
            Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"")));
}

/// <summary>
/// The one way pages talk to the user: a banner for results/errors and ContentDialogs for questions.
/// Safe to call from any thread.
/// </summary>
public interface INotificationService
{
    void Success(string message, params NotificationAction[] actions);
    void Info(string message);
    void Warning(string message, string? details = null);

    /// <summary>Shows a friendly Hebrew message; the exception goes to the log and the "פרטים" expander.</summary>
    void Error(string message, Exception? exception = null);

    /// <summary>Picks the best user-facing message for an exception (Hebrew text from services is kept).</summary>
    void Error(Exception exception, string fallbackMessage);

    void Dismiss();

    Task<bool> ConfirmAsync(string title, string message, string primaryText = UiText.Ok, string closeText = UiText.Cancel);

    /// <summary>A popup that must be acknowledged (for errors that stop the user on the current page).</summary>
    Task AlertAsync(string title, string message);

    /// <summary>Returns the selected index, or null if the user cancelled.</summary>
    Task<int?> PickAsync(string title, IReadOnlyList<string> items, string primaryText = UiText.Choose);

    /// <summary>
    /// Asks for one line of text. OK stays disabled while <paramref name="isValid"/> rejects the input.
    /// Returns the text, or null if the user cancelled.
    /// </summary>
    Task<string?> PromptAsync(string title, string message, string initialText = "",
        Func<string, bool>? isValid = null, string primaryText = UiText.Ok);
}

public sealed partial class NotificationService : INotificationService
{
    private static readonly TimeSpan SuccessDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan InfoDuration = TimeSpan.FromSeconds(6);

    private readonly IContentDialogService _dialogs;
    private OverlayBanner? _banner;

    public NotificationService(IContentDialogService dialogs)
    {
        _dialogs = dialogs;
    }

    public void AttachBanner(OverlayBanner banner) => _banner = banner;

    public void Success(string message, params NotificationAction[] actions) =>
        Show(NotificationKind.Success, message, null, actions,
            // Keep it up longer when there's something to click.
            actions.Length > 0 ? TimeSpan.FromSeconds(10) : SuccessDuration);

    public void Info(string message) => Show(NotificationKind.Info, message, null, null, InfoDuration);

    public void Warning(string message, string? details = null) =>
        Show(NotificationKind.Warning, message, details, null, null);

    public void Error(string message, Exception? exception = null)
    {
        if (exception is not null) AppLog.Error(exception, message);
        Show(NotificationKind.Error, message, exception?.Message, null, autoClose: null);
    }

    public void Error(Exception exception, string fallbackMessage)
    {
        if (exception is OperationCanceledException)
        {
            Info(UiText.Cancelled);
            return;
        }

        AppLog.Error(exception, fallbackMessage);

        var (message, details) = Describe(exception, fallbackMessage);
        Show(NotificationKind.Error, message, details, null, autoClose: null);
    }

    public void Dismiss() => OnUi(() => _banner?.Hide());

    public Task<bool> ConfirmAsync(string title, string message, string primaryText = UiText.Ok, string closeText = UiText.Cancel) =>
        OnUiAsync(() => ConfirmCoreAsync(title, message, primaryText, closeText));

    public Task<int?> PickAsync(string title, IReadOnlyList<string> items, string primaryText = UiText.Choose) =>
        OnUiAsync(() => PickCoreAsync(title, items, primaryText));

    public Task AlertAsync(string title, string message) =>
        OnUiAsync(async () =>
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
                CloseButtonText = UiText.Ok,
                FlowDirection = FlowDirection.RightToLeft,
                DefaultButton = ContentDialogButton.Close,
            };
            await _dialogs.ShowAsync(dialog, CancellationToken.None);
            return true;
        });

    public Task<string?> PromptAsync(string title, string message, string initialText = "",
        Func<string, bool>? isValid = null, string primaryText = UiText.Ok) =>
        OnUiAsync(() => PromptCoreAsync(title, message, initialText, isValid, primaryText));

    private async Task<string?> PromptCoreAsync(string title, string message, string initialText,
        Func<string, bool>? isValid, string primaryText)
    {
        var input = new System.Windows.Controls.TextBox
        {
            Text = initialText,
            Margin = new Thickness(0, 10, 0, 0),
            FlowDirection = FlowDirection.LeftToRight,
            MinWidth = 260,
        };

        var dialog = new ContentDialog
        {
            Title = title,
            Content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
                    input,
                },
            },
            PrimaryButtonText = primaryText,
            CloseButtonText = UiText.Cancel,
            FlowDirection = FlowDirection.RightToLeft,
            DefaultButton = ContentDialogButton.Primary,
        };

        void Revalidate() => dialog.IsPrimaryButtonEnabled = isValid?.Invoke(input.Text) ?? true;
        input.TextChanged += (_, _) => Revalidate();
        input.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        Revalidate();

        var result = await _dialogs.ShowAsync(dialog, CancellationToken.None);
        return result == ContentDialogResult.Primary ? input.Text : null;
    }

    private async Task<bool> ConfirmCoreAsync(string title, string message, string primaryText, string closeText)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 },
            PrimaryButtonText = primaryText,
            CloseButtonText = closeText,
            FlowDirection = FlowDirection.RightToLeft,
            DefaultButton = ContentDialogButton.Primary,
        };

        var result = await _dialogs.ShowAsync(dialog, CancellationToken.None);
        return result == ContentDialogResult.Primary;
    }

    private async Task<int?> PickCoreAsync(string title, IReadOnlyList<string> items, string primaryText)
    {
        var listBox = new ListBox
        {
            ItemsSource = items,
            Margin = new Thickness(0, 10, 0, 0),
            SelectedIndex = items.Count > 0 ? 0 : -1,
        };

        var dialog = new ContentDialog
        {
            Title = title,
            Content = listBox,
            PrimaryButtonText = primaryText,
            CloseButtonText = UiText.Cancel,
            FlowDirection = FlowDirection.RightToLeft,
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = items.Count > 0,
        };

        listBox.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = listBox.SelectedIndex >= 0;
        listBox.Loaded += (_, _) => listBox.Focus();

        var result = await _dialogs.ShowAsync(dialog, CancellationToken.None);
        return result == ContentDialogResult.Primary && listBox.SelectedIndex >= 0
            ? listBox.SelectedIndex
            : null;
    }

    private void Show(NotificationKind kind, string message, string? details,
        IReadOnlyList<NotificationAction>? actions, TimeSpan? autoClose)
    {
        OnUi(() =>
        {
            if (_banner is null)
            {
                // Before the main window exists — fall back to a plain RTL message box.
                System.Windows.MessageBox.Show(message, "FinesDesk", System.Windows.MessageBoxButton.OK,
                    kind == NotificationKind.Error ? MessageBoxImage.Error : MessageBoxImage.Information,
                    System.Windows.MessageBoxResult.OK, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
                return;
            }

            _banner.Show(kind, message, details, actions, autoClose);
        });
    }

    private static (string Message, string? Details) Describe(Exception ex, string fallback)
    {
        var root = ex is AggregateException agg ? agg.Flatten().InnerExceptions.FirstOrDefault() ?? ex : ex;

        return root switch
        {
            UserFacingException ufe => (ufe.Message, ufe.InnerException?.Message),
            HttpRequestException => ($"{fallback} {UiText.NetworkError}", root.Message),
            TaskCanceledException => ($"{fallback} {UiText.NetworkError}", root.Message),
            IOException when IsFileLocked(root) => (UiText.FileInUse, root.Message),
            // Services already throw some Hebrew messages that are meant for the user.
            _ when HebrewRegex().IsMatch(root.Message) => (root.Message, null),
            _ => (fallback, root.Message),
        };
    }

    private static bool IsFileLocked(Exception ex) =>
        ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021);

    private static Task<T> OnUiAsync<T>(Func<Task<T>> func)
    {
        var dispatcher = Application.Current.Dispatcher;
        return dispatcher.CheckAccess() ? func() : dispatcher.InvokeAsync(func).Task.Unwrap();
    }

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    [GeneratedRegex(@"\p{IsHebrew}")]
    private static partial Regex HebrewRegex();
}

/// <summary>Throw this when the message is already written for the user (in Hebrew).</summary>
public sealed class UserFacingException(string message, Exception? inner = null) : Exception(message, inner);
