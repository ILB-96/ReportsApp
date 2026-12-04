using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using Reports.Resources;
using Reports.Services.UI;
using Reports.Utilities;

namespace Reports.Behaviors;

/// <summary>
/// Lets a file-path TextBox accept a pasted image (e.g. a Win+Shift+S snip): the image is saved as a
/// PNG in Downloads and the box gets its path. Pasting text works as before.
/// <para>Usage: <c>behaviors:ImagePaste.FilePrefix="customer-doc"</c></para>
/// </summary>
public static class ImagePaste
{
    public static readonly DependencyProperty FilePrefixProperty =
        DependencyProperty.RegisterAttached("FilePrefix", typeof(string), typeof(ImagePaste),
            new PropertyMetadata(null, OnFilePrefixChanged));

    public static string? GetFilePrefix(DependencyObject d) => (string?)d.GetValue(FilePrefixProperty);
    public static void SetFilePrefix(DependencyObject d, string? value) => d.SetValue(FilePrefixProperty, value);

    private static void OnFilePrefixChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box) return;
        CommandManager.RemovePreviewExecutedHandler(box, OnPreviewExecuted);
        if (e.NewValue is string { Length: > 0 })
            CommandManager.AddPreviewExecutedHandler(box, OnPreviewExecuted);
    }

    private static void OnPreviewExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste || sender is not TextBox box) return;
        if (!Clipboard.ContainsImage() || Clipboard.ContainsText()) return;

        e.Handled = true;
        PasteInto(box);
    }

    /// <summary>Saves the clipboard image and writes its path into <paramref name="box"/>. Returns false if there is no image.</summary>
    public static bool PasteInto(TextBox box)
    {
        var notifications = App.Services?.GetService<INotificationService>();
        if (!Clipboard.ContainsImage())
        {
            notifications?.Info(UiText.NoImageOnClipboard);
            return false;
        }

        try
        {
            var path = SaveClipboardImage(GetFilePrefix(box) ?? "pasted-image");
            box.Text = path;
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            box.CaretIndex = box.Text.Length;
            notifications?.Success(UiText.ImageSaved(Path.GetFileName(path)));
            return true;
        }
        catch (Exception ex)
        {
            notifications?.Error(ex, UiText.ImageSaveFailed);
            return false;
        }
    }

    private static string SaveClipboardImage(string prefix)
    {
        var image = Clipboard.GetImage() ?? throw new InvalidOperationException("Clipboard image is empty.");
        Directory.CreateDirectory(FileFinder.DownloadsPath);

        // No "screenshot" in the name: that keyword picks the reservation contract.
        var path = Path.Combine(FileFinder.DownloadsPath, $"{prefix} {DateTime.Now:yyyyMMdd-HHmmss}.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }
}
