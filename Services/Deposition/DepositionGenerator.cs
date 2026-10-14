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
            ["Municipality"]         = data.Municipality,
            ["ReportNumber"]         = data.ReportNumber,
            ["ReportDate"]           = data.ReportDate,
            ["CompanyName"]          = data.CompanyName,
            ["CompanyId"]            = data.CompanyId,
            ["ReservationNumber"]    = data.ReservationNumber,
            ["ReservationStartDate"] = data.ReservationStartDate,
            ["ReservationEndDate"]   = data.ReservationEndDate,
            ["CarLicense"]           = data.CarLicense,
            ["AccountFullName"]      = data.AccountFullName,
            ["DriverId"]             = data.DriverId,
            ["Address"]              = data.Address
        };

        var safeName = FileNameUtils.SanitizeFileName(data.AccountFullName ?? "Unnamed");
        var docxPath = Path.Combine(outputFolder, $"Owner's declaration - {safeName}.docx");
        var resourceName = templateCatalog.DepositionTemplate();

        await docxTemplateGenerator.GenerateFromEmbeddedAsync(resourceName, docxPath, fields, ct);

        var pdfPath = Path.ChangeExtension(docxPath, ".pdf");
        return await pdfExporter.ExportAsync(docxPath, pdfPath, deleteDocx: true, ct);
    }
}