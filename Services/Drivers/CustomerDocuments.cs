using System.Globalization;
using System.IO;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Reports.Services.Files;
using Reports.Services.Reservation;
using Reports.Services.Templates;
using Reports.Services.UI;
using Reports.Utilities;

namespace Reports.Services.Drivers;

/// <summary>Documents FinesDesk makes for a customer, shared by Create Driver and the Betterway transfer.</summary>
public interface ICustomerDocuments
{
    /// <summary>The reservation receipt (קבלת הזמנה) as PDF in the customer's folder.</summary>
    Task<string> GenerateReservationAsync(ReservationReceipt reservation, string accountFolder, CancellationToken ct);

    /// <summary>An image link becomes a PDF; any other file is moved into the folder. Null when there is nothing.</summary>
    Task<string?> ConvertOrMoveAsync(string? link, string pdfName, string accountFolder, CancellationToken ct);

    /// <summary>passport.pdf + a page with the email, as passport_email.pdf (null when there's no passport or email).</summary>
    Task<string?> CombinePassportWithEmailAsync(string accountFolder, string email, CancellationToken ct);
}

public sealed class CustomerDocuments(
    ITemplateCatalog templateCatalog,
    IWordPdfExporter pdfExporter,
    IFileDownloader fileDownloader,
    IDocxTemplateGenerator docxTemplateGenerator) : ICustomerDocuments
{
    private static DateTime ParseReservationDate(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new UserFacingException($"חסר {fieldName} — אי אפשר להפיק קבלת הזמנה.");
        if (!DateInputParser.TryParse(value, out var date))
            throw new UserFacingException($"{fieldName} לא תקין: \"{value}\". הפורמט הנדרש: dd/MM/yyyy HH:mm");
        return date;
    }

    public async Task<string> GenerateReservationAsync(ReservationReceipt reservation, string accountFolder, CancellationToken ct)
    {
        var fields = new Dictionary<string, string>
        {
            ["Name"] = reservation.DriverName ?? "",
            ["Date"] = ParseReservationDate(reservation.ReservationEndTime, "תאריך סיום ההזמנה").ToString("dd/MM/yyyy"),
            ["Id"] = reservation.DriverId ?? "",
            ["Car"] = reservation.CarType ?? "",
            ["CarId"] = reservation.CarLicense ?? "",
            ["Address"] = reservation.OriginAddress ?? "",
            ["Km"] = reservation.DistanceKm ?? "",
            ["Reservation"] = reservation.ReservationId ?? "",
            ["Start"] = ParseReservationDate(reservation.ReservationStartTime, "תאריך תחילת ההזמנה").ToString("dd/MM/yyyy HH:mm"),
            ["End"] = ParseReservationDate(reservation.ReservationEndTime, "תאריך סיום ההזמנה").ToString("dd/MM/yyyy HH:mm"),
            ["Cost"] = reservation.ReservationCost.ToString(CultureInfo.InvariantCulture)
        };

        var safeName = FileNameUtils.SanitizeFileName(reservation.DriverName ?? "");
        var docxPath = Path.Combine(accountFolder, $"Reservation - {safeName}.docx");
        var resourceName = templateCatalog.ReservationTemplate(string.IsNullOrWhiteSpace(reservation.Brand) ? "goto" : reservation.Brand);

        await docxTemplateGenerator.GenerateFromEmbeddedAsync(resourceName, docxPath, fields, ct);
        
        var pdfPath = Path.ChangeExtension(docxPath, ".pdf");
        return await pdfExporter.ExportAsync(docxPath, pdfPath, deleteDocx: true, ct);
    }
    /// <summary>Checks the form and returns the driver contract(s) to create, the one holding the fine first.</summary>
    private static string Clean(string? link) => (link ?? string.Empty).Replace("\"", "");
    public async Task<string?> ConvertOrMoveAsync(string? link, string pdfName, string accountFolder, CancellationToken ct)
    {
        var cleaned = Clean(link);
        // A PDF is moved in under the target name too, not only a converted image.
        var pdf = await FileDownloader.ToPdfAsync(cleaned, Path.Combine(accountFolder, pdfName), ct);
        return string.IsNullOrWhiteSpace(pdf)
            ? await fileDownloader.MoveIfExistsAsync(cleaned, accountFolder, ct)
            : pdf;
    }
    public async Task<string?> CombinePassportWithEmailAsync(string accountFolder, string email, CancellationToken ct)
    {
        var passportPdf = Path.Combine(accountFolder, "passport.pdf");
        if (!File.Exists(passportPdf) || string.IsNullOrWhiteSpace(email))
            return null;

        // 1. One-page docx: the email as a big, centered single line.
        var emailDocx = Path.Combine(accountFolder, "email.docx");
        CreateEmailPageDocx(emailDocx, email.Trim());

        // 2. Render to PDF (deletes the docx).
        var emailPdf = Path.ChangeExtension(emailDocx, ".pdf");
        await pdfExporter.ExportAsync(emailDocx, emailPdf, deleteDocx: true, ct);

        // 3. Merge: passport (page 1) + email (page 2). Deletes both sources.
        var combinedPdf = Path.Combine(accountFolder, "passport_email.pdf");
        await fileDownloader.MergePdfsAsync([passportPdf, emailPdf], combinedPdf, deleteSources: true, ct);

        return combinedPdf;
    }

    private static void CreateEmailPageDocx(string path, string email)
    {
        // Keep it on one line: scale down as the address gets longer, still "big".
        var pt = email.Length switch
        {
            <= 20 => 44,
            <= 30 => 32,
            <= 45 => 24,
            _     => 18
        };
        var halfPoints = (pt * 2).ToString();

        using var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = doc.AddMainDocumentPart();

        main.Document = new Document(
            new Body(
                new Paragraph(
                    new ParagraphProperties(
                        new Justification { Val = JustificationValues.Center }),
                    new Run(
                        new RunProperties(
                            new RunFonts { Ascii = "Arial", HighAnsi = "Arial" },
                            new Bold(),
                            new FontSize { Val = halfPoints }),
                        new Text(email))),
                // Center the line vertically on the page as well.
                new SectionProperties(
                    new VerticalTextAlignmentOnPage { Val = VerticalJustificationValues.Center })));
    }
}
