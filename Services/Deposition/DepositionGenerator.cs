using System.IO;
using Reports.Services.Crm;
using Reports.Services.Templates;
using Reports.Utilities;

namespace Reports.Services.Deposition;

public interface IDepositionGenerator
{
    /// <summary>
    /// Generates the deposition docx from the brand template, exports it to PDF,
    /// and returns the produced PDF path.
    /// </summary>
    Task<string> GenerateAsync(
        DepositionData data,
        string outputFolder,
        CancellationToken ct = default);
}

public sealed class DepositionGenerator(
    ITemplateCatalog templateCatalog,
    IWordPdfExporter pdfExporter,
    IDocxTemplateGenerator docxTemplateGenerator)
    : IDepositionGenerator
{
    public async Task<string> GenerateAsync(
        DepositionData data,
        string outputFolder,
        CancellationToken ct = default)
    {
        var fields = new Dictionary<string, string>
        {
            ["Date"]                 = DateTime.Now.ToString("dd/MM/yyyy"),
            ["Municipality"]         = data.Municipality ?? string.Empty,
            ["ReportNumber"]         = data.ReportNumber ?? string.Empty,
            ["ReportDate"]           = data.ReportDate ?? string.Empty,
            ["CompanyName"]          = data.CompanyName ?? string.Empty,
            ["CompanyId"]            = data.CompanyId ?? string.Empty,
            ["ReservationNumber"]    = data.ReservationNumber ?? string.Empty,
            ["ReservationStartDate"] = data.ReservationStartDate ?? string.Empty,
            ["ReservationEndDate"]   = data.ReservationEndDate ?? string.Empty,
            ["CarLicense"]           = data.CarLicense ?? string.Empty,
            ["AccountFullName"]      = data.AccountFullName ?? string.Empty,
            ["DriverId"]             = data.DriverId ?? string.Empty,
            ["Address"]              = data.Address ?? string.Empty
        };

        var safeName = FileNameUtils.SanitizeFileName(data.AccountFullName ?? "Unnamed");
        var docxPath = Path.Combine(outputFolder, $"Owner's declaration - {safeName}.docx");
        var resourceName = templateCatalog.DepositionTemplate();

        await docxTemplateGenerator.GenerateFromEmbeddedAsync(resourceName, docxPath, fields, ct);

        var pdfPath = Path.ChangeExtension(docxPath, ".pdf");
        return await pdfExporter.ExportAsync(docxPath, pdfPath, deleteDocx: true, ct);
    }
}