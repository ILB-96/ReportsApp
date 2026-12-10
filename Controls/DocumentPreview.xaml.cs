using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Reports.Services.UI;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Reports.Controls;

/// <summary>
/// Shows a document page by page: a PDF (rendered with Windows' own PDF renderer) or an image. A PDF can be
/// limited to a range of its pages (one part of a merged file).
/// </summary>
public partial class DocumentPreview : UserControl
{
    private string? _path;
    private int _first = 1;   // 1-based, in the file
    private int _count;       // pages in the range
    private int _index;       // 0-based within the range
    private int _version;     // drops renders that finished after another document was chosen

    public DocumentPreview()
    {
        InitializeComponent();
    }

    /// <summary>Shows <paramref name="path"/> from page <paramref name="startPage"/> for <paramref name="pageCount"/> pages (0 = to the end).</summary>
    public async Task ShowAsync(string? path, int startPage = 1, int pageCount = 0)
    {
        _version++;
        _path = path;
        _index = 0;
        _first = Math.Max(1, startPage);
        _count = pageCount;
        OpenButton.IsEnabled = FolderButton.IsEnabled = path is not null && File.Exists(path);

        if (path is null || !File.Exists(path))
        {
            Clear(path is null ? "בחר מסמך מהרשימה כדי לראות אותו." : "הקובץ לא קיים.");
            return;
        }

        if (!IsPdf(path))
        {
            _count = 1;
            try
            {
                PageImage.Source = LoadImage(path);
                EmptyText.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                AppLog.Error(ex, "Previewing an image");
                Clear("לא ניתן להציג את הקובץ. לחץ \"פתח\".");
            }
            UpdatePager();
            return;
        }

        await RenderAsync();
    }

    public void Clear(string message = "בחר מסמך מהרשימה כדי לראות אותו.")
    {
        PageImage.Source = null;
        EmptyText.Text = message;
        EmptyText.Visibility = Visibility.Visible;
        PrevButton.IsEnabled = NextButton.IsEnabled = false;
        PageText.Text = "";
    }

    private async Task RenderAsync()
    {
        var version = _version;
        var path = _path!;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            var pdf = await PdfDocument.LoadFromFileAsync(file);
            var total = (int)pdf.PageCount;
            if (_first > total) _first = total;
            var available = total - _first + 1;
            if (_count <= 0 || _count > available) _count = available;

            using var page = pdf.GetPage((uint)(_first - 1 + _index));
            using var stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Clamp(page.Size.Width * 2, 800, 1600),
            });
            if (version != _version) return;

            var image = new BitmapImage();
            using (var net = stream.AsStreamForRead())
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = net;
                image.EndInit();
            }
            image.Freeze();
            PageImage.Source = image;
            EmptyText.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            AppLog.Error(ex, "Previewing a PDF");
            Clear("לא ניתן להציג את הקובץ. לחץ \"פתח\".");
        }
        UpdatePager();
    }

    private void UpdatePager()
    {
        PageText.Text = _count > 0 ? $"{_index + 1} / {_count}" : "";
        PrevButton.IsEnabled = _index > 0;
        NextButton.IsEnabled = _index < _count - 1;
    }

    private async void Prev_Click(object sender, RoutedEventArgs e)
    {
        if (_index == 0 || _path is null) return;
        _index--;
        _version++;
        await RenderAsync();
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_index >= _count - 1 || _path is null) return;
        _index++;
        _version++;
        await RenderAsync();
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (_path is null) return;
        try { Process.Start(new ProcessStartInfo(_path) { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Error(ex, "Opening a previewed document"); }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_path is null) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_path}\"") { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Error(ex, "Opening a previewed document's folder"); }
    }

    private static bool IsPdf(string path) => string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);

    private static BitmapImage LoadImage(string path)
    {
        var image = new BitmapImage();
        using var stream = File.OpenRead(path);
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
