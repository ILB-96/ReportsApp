using System.IO;
using System.Text;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Reports.Services.BetterwayApi;

/// <summary>
/// Builds a document the way Betterway's site stores uploaded files: one HTML page in which every PDF page
/// is a JPEG embedded as a data URL, inside an A4-proportioned right-to-left container (1024×1449).
/// </summary>
public static class BetterwayDocumentHtml
{
    private const int ContainerWidth = 1024;
    private const int ContainerHeight = 1449;

    /// <summary>Rendered page width in pixels (A4 at ~150 dpi): sharp enough to read, small enough to upload.</summary>
    private const uint RenderWidth = 1240;

    /// <summary>Renders every page of the PDFs, in order. Returns null when there is nothing to render.</summary>
    public static async Task<(string Html, int Pages)?> BuildAsync(IEnumerable<string> pdfPaths, CancellationToken ct = default)
    {
        var pages = new List<(byte[] Jpeg, double Ratio)>();
        foreach (var path in pdfPaths.Where(File.Exists))
            pages.AddRange(await RenderAsync(path, ct));

        return pages.Count == 0 ? null : (Build(pages), pages.Count);
    }

    internal static string Build(IReadOnlyList<(byte[] Jpeg, double Ratio)> pages)
    {
        var html = new StringBuilder();
        html.Append("<html><head><meta charset=\"UTF-8\">")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1.0\">")
            .Append("<meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\">")
            .Append("<style>body{margin:0;padding:0;} .container{overflow:hidden;page-break-after:always;}</style>")
            .Append("</head><body>");

        foreach (var (jpeg, ratio) in pages)
        {
            // Pages taller than A4 (e.g. a phone photo) are fitted by height so they stay inside their page.
            var size = ratio > (double)ContainerHeight / ContainerWidth ? "height: 100%; width: auto;" : "width: 100%;";
            html.Append($"<div class=\"container\" style=\"direction: rtl;width: {ContainerWidth}px;height: {ContainerHeight}px;position: relative;\">")
                .Append($"<img style=\"position: relative;{size} z-index: 1;\" src=\"data:image/jpeg;base64,")
                .Append(Convert.ToBase64String(jpeg))
                .Append("\"></div>");
        }

        return html.Append("</body></html>").ToString();
    }

    /// <summary>Each page as a JPEG, with its height/width ratio.</summary>
    private static async Task<List<(byte[] Jpeg, double Ratio)>> RenderAsync(string pdfPath, CancellationToken ct)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(pdfPath));
        var document = await PdfDocument.LoadFromFileAsync(file);
        var result = new List<(byte[], double)>();

        for (uint i = 0; i < document.PageCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            using var page = document.GetPage(i);
            var ratio = page.Size.Width > 0 ? page.Size.Height / page.Size.Width : 1.414;

            using var stream = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new PdfPageRenderOptions
            {
                DestinationWidth = RenderWidth,
                DestinationHeight = (uint)Math.Round(RenderWidth * ratio),
                BitmapEncoderId = BitmapEncoder.JpegEncoderId,
            });

            using var copy = new MemoryStream();
            stream.Seek(0);
            await stream.AsStreamForRead().CopyToAsync(copy, ct);
            result.Add((copy.ToArray(), ratio));
        }

        return result;
    }
}
