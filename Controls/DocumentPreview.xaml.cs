using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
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
    private double _zoom = 1; // 1 = the page fits the box's width
    private HwndSource? _hwnd;

    public DocumentPreview()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _hwnd = PresentationSource.FromVisual(this) as HwndSource;
            _hwnd?.AddHook(OnWindowMessage);
        };
        Unloaded += (_, _) =>
        {
            _hwnd?.RemoveHook(OnWindowMessage);
            _hwnd = null;
        };
    }

    // ---- zoom: the page is sized to the box's width × zoom ----

    private void ApplyZoom()
    {
        var width = Scroller.ViewportWidth > 0 ? Scroller.ViewportWidth : Scroller.ActualWidth;
        if (width <= 0) return;
        PageImage.Width = Math.Max(50, (width - 16 - SystemParameters.VerticalScrollBarWidth) * _zoom);
        FitButton.Content = $"{_zoom * 100:0}%";
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.25, 4);
        ApplyZoom();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.25);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.25);
    private void Fit_Click(object sender, RoutedEventArgs e) => SetZoom(1);
    private void Scroller_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyZoom();

    /// <summary>Ctrl+wheel zooms, Shift+wheel scrolls sideways.</summary>
    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SetZoom(e.Delta > 0 ? _zoom * 1.1 : _zoom / 1.1);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private const int WmMouseHWheel = 0x020E;

    /// <summary>The tilt wheel (WPF has no event for it), while the mouse is over the page.</summary>
    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmMouseHWheel || !IsVisible || !Scroller.IsMouseOver) return IntPtr.Zero;
        var delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset + delta);
        handled = true;
        return IntPtr.Zero;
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
                ApplyZoom();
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
            ApplyZoom();
            Scroller.ScrollToTop();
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
