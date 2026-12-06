using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace Reports.Services.Files;

/// <summary>Which pages of a customer contract go to Betterway.</summary>
/// <param name="Pages">1-based page numbers, in order.</param>
/// <param name="AppendixFound">False when Appendix A could not be located reliably.</param>
/// <param name="AppendixStart">First page of Appendix A (0 when not found).</param>
/// <param name="AppendixEnd">Last page of Appendix A (0 when not found).</param>
/// <param name="PageCount">Total pages in the contract.</param>
/// <param name="Reason">Short technical explanation, for the log.</param>
public sealed record ContractPageSelection(
    IReadOnlyList<int> Pages,
    bool AppendixFound,
    int AppendixStart,
    int AppendixEnd,
    int PageCount,
    string Reason)
{
    /// <summary>"1, 18–20"</summary>
    public string PagesText => PageRangeFormatter.Format(Pages);
}

/// <summary>
/// Finds page 1 + "Appendix A" / "נספח א'" in the customer contract (Chrome print-to-PDF, English or Hebrew).
/// <para>
/// The contracts share a layout: every appendix starts with a heading line in a larger font that
/// begins with "Appendix X –" / "נספח X'". References in the body ("as detailed in Appendix A") and the
/// table of contents use the body font, so they are ignored. Appendix A runs until the next appendix
/// heading: if that heading is at the top of a page the previous page is the last one, otherwise
/// Appendix A still ends on the heading's page.
/// </para>
/// </summary>
public static class ContractPageSelector
{
    /// <summary>Appendix A is normally 2–3 pages; more than this means we found the wrong thing.</summary>
    private const int MaxAppendixPages = 4;

    /// <summary>How much bigger than the body text a heading must be (points).</summary>
    private const double HeadingSizeMargin = 1.0;

    /// <summary>A heading in the top part of the page (fraction of page height) starts a new page.</summary>
    private const double TopOfPage = 0.80;

    private static readonly Regex EnglishHeading =
        new(@"^(appendix|annex|schedule)\s+([a-h])(\s|$)", RegexOptions.Compiled);

    private static readonly Regex HebrewHeading =
        new(@"^נספח\s+([א-ח])(\s|$)", RegexOptions.Compiled);

    private sealed record Line(int Page, double Y, double PageHeight, double Size, string Text);

    private sealed record Heading(int Page, double Y, double PageHeight, char Letter, string Text);

    /// <summary>The license plates written in the contract (normally exactly one: the contract's car).</summary>
    public static IReadOnlyList<string> FindPlates(string pdfPath)
    {
        using var document = PdfDocument.Open(pdfPath);
        var text = string.Join("\n", document.GetPages().Select(p => p.Text));
        return Reports.Services.FlexOffice.FlexOfficeRules.FindPlates(text);
    }

    public static ContractPageSelection Select(string pdfPath)
    {
        using var document = PdfDocument.Open(pdfPath);
        var pageCount = document.NumberOfPages;
        var lines = ReadLines(document);

        var bodySize = Median(lines.Select(l => l.Size).Where(s => s > 0));
        var headings = lines
            .Where(l => l.Size >= bodySize + HeadingSizeMargin)
            .Select(ToHeading)
            .OfType<Heading>()
            .ToList();

        var start = headings.FirstOrDefault(h => h.Letter is 'a' or 'א');
        if (start is null)
            return NotFound(pageCount, $"no Appendix A heading (body font {bodySize:0.#}pt, {headings.Count} other headings)");

        var next = headings.FirstOrDefault(h =>
            h.Letter is not ('a' or 'א') && (h.Page > start.Page || (h.Page == start.Page && h.Y < start.Y)));

        int end;
        if (next is null)
            end = Math.Min(start.Page + 2, pageCount);
        else if (next.Page == start.Page)
            end = start.Page;
        else
            end = next.Y >= next.PageHeight * TopOfPage ? next.Page - 1 : next.Page;

        var length = end - start.Page + 1;
        if (length < 1 || length > MaxAppendixPages)
            return NotFound(pageCount, $"Appendix A at p{start.Page} would be {length} pages (next heading: {next?.Text ?? "none"})");

        var pages = new List<int> { 1 };
        pages.AddRange(Enumerable.Range(start.Page, length).Where(p => p != 1));

        return new ContractPageSelection(pages, true, start.Page, end, pageCount,
            $"Appendix A p{start.Page}–{end}; next heading: {next?.Text ?? "none"} (p{next?.Page})");
    }

    private static ContractPageSelection NotFound(int pageCount, string reason) =>
        new(new[] { 1 }, false, 0, 0, pageCount, reason);

    /// <summary>Words grouped into lines (same baseline), top to bottom, with the line's font size.</summary>
    private static List<Line> ReadLines(PdfDocument document)
    {
        var result = new List<Line>();
        foreach (var page in document.GetPages())
        {
            var grouped = page.GetWords()
                .Where(w => w.Letters.Count > 0)
                .GroupBy(w => Math.Round(w.BoundingBox.Bottom / 3.0))
                .OrderByDescending(g => g.Key);

            foreach (var group in grouped)
            {
                var words = group.OrderBy(w => w.BoundingBox.Left).ToList();
                var text = string.Join(" ", words.Select(w => w.Text));
                var size = words.Max(w => w.Letters.Max(l => l.PointSize));
                result.Add(new Line(page.Number, words[0].BoundingBox.Bottom, page.Height, size, text));
            }
        }

        return result;
    }

    private static Heading? ToHeading(Line line)
    {
        foreach (var candidate in new[] { line.Text, Reverse(line.Text) })
        {
            var normalized = Normalize(candidate);

            var en = EnglishHeading.Match(normalized);
            if (en.Success) return new Heading(line.Page, line.Y, line.PageHeight, en.Groups[2].Value[0], line.Text);

            var he = HebrewHeading.Match(normalized);
            if (he.Success) return new Heading(line.Page, line.Y, line.PageHeight, he.Groups[1].Value[0], line.Text);
        }

        return null;
    }

    /// <summary>Lowercase; quotes, gereshes, dashes and other punctuation become spaces; spaces collapsed.</summary>
    internal static string Normalize(string text)
    {
        var chars = text.ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : ' ')
            .ToArray();
        return Regex.Replace(new string(chars), @"\s+", " ").Trim();
    }

    /// <summary>Hebrew from Chrome PDFs often comes out in visual (reversed) order.</summary>
    private static string Reverse(string text)
    {
        var chars = text.ToCharArray();
        Array.Reverse(chars);
        return new string(chars);
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? 0 : sorted[sorted.Count / 2];
    }
}

/// <summary>Formats and parses page lists like "1, 18–20" / "1, 18-20".</summary>
public static class PageRangeFormatter
{
    public static string Format(IReadOnlyList<int> pages)
    {
        var parts = new List<string>();
        for (var i = 0; i < pages.Count; i++)
        {
            var from = pages[i];
            while (i + 1 < pages.Count && pages[i + 1] == pages[i] + 1) i++;
            parts.Add(from == pages[i] ? $"{from}" : $"{from}–{pages[i]}");
        }

        return string.Join(", ", parts);
    }

    /// <summary>Parses "1, 18-20" (also "–", spaces, ";"). Returns null if anything is invalid or out of range.</summary>
    public static IReadOnlyList<int>? TryParse(string? text, int pageCount)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = Regex.Replace(text, @"\s*[-–—]\s*", "-");

        var pages = new List<int>();
        foreach (var raw in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Replace('–', '-').Replace('—', '-');
            var bounds = part.Split('-', StringSplitOptions.RemoveEmptyEntries);
            if (bounds.Length is < 1 or > 2 || !bounds.All(b => int.TryParse(b, out _))) return null;

            var from = int.Parse(bounds[0]);
            var to = bounds.Length == 2 ? int.Parse(bounds[1]) : from;
            if (from < 1 || to > pageCount || from > to) return null;

            for (var p = from; p <= to; p++)
                if (!pages.Contains(p)) pages.Add(p);
        }

        return pages.Count == 0 ? null : pages;
    }
}
