using System.Globalization;
using System.IO;
using System.Windows;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Reports.Resources;
using Reports.Services.Agreement;
using Reports.Services.BetterwayApi;
using Reports.Services.Files;
using Reports.Services.Reservation;
using Reports.Services.Templates;
using Reports.Services.UI;
using Reports.Utilities;
namespace Reports.Services.Drivers;

public interface IDriverSubmissionService
{
    Task<DriverSubmissionResult> SubmitAsync(DriverSubmission submission, ReservationReceipt reservation,  bool createDriver = true, CancellationToken ct = default);
}
public sealed class DriverSubmissionService(
    IDriverPaths driverPaths,
    ITemplateCatalog templateCatalog,
    IWordPdfExporter pdfExporter,
    IFileDownloader fileDownloader,
    IDocxTemplateGenerator docxTemplateGenerator,
    IBetterwayDriverApi betterwayDriverApi,
    IBetterwayVehicleSearch betterwayVehicleSearch,
    IAgreementGenerator agreementGenerator,
    IBetterwayDocumentUpload documentUpload,
    INotificationService notifications)
    : IDriverSubmissionService
{
    public async Task<DriverSubmissionResult> SubmitAsync(DriverSubmission submission, ReservationReceipt reservation,bool createDriver = true, CancellationToken ct = default)
    {
        // Decide which contract pages go to Betterway first: if we have to ask and the user cancels,
        // nothing has been sent to Betterway yet.
        var contractPath = submission.ContractLink.Replace("\"", "");
        var contractPages = await ChooseContractPagesAsync(contractPath, ct);

        var profile = BetterwayProfileResolver.Resolve(submission.ServiceType);
        
        var dtReservationEndTime = DateInputParser.Parse(reservation.ReservationEndTime ?? "");
        var dtReportEndDate = DateInputParser.Parse(submission.ReportEndDate);
        var contractEndDate =
            dtReportEndDate < dtReservationEndTime ? dtReservationEndTime : DateInputParser.UpperRound(dtReportEndDate);
        var payload = new DriverImportPayload(
            PlateNumber:        NormalizePlate(submission.CarLicense),
            ContractStartDate:  DateInputParser.Parse(submission.ReportStartDate),
            ContractEndDate:    contractEndDate,
            Name:               submission.AccountFullName,
            IdNumber:           submission.DriverId,
            PhoneNumber:        submission.Phone,
            LicenseNumber:      submission.DriverLicense,
            Email:              submission.Email,
            Street:             submission.Address,
            HouseNumber:        submission.House,
            City:               submission.City,
            ZipCode:            submission.PostalCode);

        var result = "";
        IReadOnlyList<DriverContractPiece> pieces = [];
        var extraContracts = new List<ExtraDriverContract>();
        if (createDriver)
        {
            // The contract may be cut to fit the car's ranges in Betterway: the piece holding the fine first.
            pieces = await ValidateSubmission(submission, profile, payload, dtReportEndDate);
            payload = payload with { ContractStartDate = pieces[0].Start, ContractEndDate = pieces[0].End };
            result = await betterwayDriverApi.CreateDriverAsync(payload, profile, ct);
            if (DriverResultMessages.IsImportSuccess(result))
            {
                // The rest of the period, in the car's other ranges: extra contracts; a refusal doesn't undo the first.
                foreach (var extra in pieces.Skip(1))
                {
                    var extraResult = await betterwayDriverApi.CreateDriverAsync(
                        payload with { ContractStartDate = extra.Start, ContractEndDate = extra.End }, profile, ct);
                    var created = DriverResultMessages.IsImportSuccess(extraResult);
                    AppLog.Info($"Extra driver contract {extra}: {(created ? "created" : "refused: " + extraResult)}");
                    extraContracts.Add(new ExtraDriverContract(extra, created));
                }
            }
            else
            {
                AppLog.Info($"Driver import refused by Betterway: {result}");
                return new DriverSubmissionResult
                {
                    ResponseBody = result,
                    DriversFileName = driverPaths.DriversFile(submission.ServiceType),
                    AccountFolder = driverPaths.DriversFolderPath,
                    AgreementGenerated = false
                };
            }
        }
        
        Directory.CreateDirectory(driverPaths.DriversFolderPath);

        var accountFolder = Path.Combine(
            driverPaths.DriversFolderPath,
            $"{submission.AccountFullName} - {NormalizePlate(submission.CarLicense)}");
        
        Directory.CreateDirectory(accountFolder);
        
        var pdfsToMerge = new List<string>();

        await fileDownloader.DownloadAsPdfAsync(submission.LicenseLink, "license", accountFolder, ct);

        await fileDownloader.DownloadAsPdfAsync(submission.PassportLink, "passport", accountFolder, ct);
        await CombinePassportWithEmailAsync(accountFolder, submission.Email, ct);

        await fileDownloader.ImageToPdfAsync(submission.CustomerLink.Replace("\"", ""), Path.Combine(accountFolder, "customer.pdf"),
            deleteOriginal: true, ct);
        await fileDownloader.MoveIfExistsAsync(submission.CustomerLink.Replace("\"", ""), accountFolder, ct);
        // What actually went into contract.pdf, in order — reported to the user.
        var mergedParts = new List<string>();
        void AddPart(string? path, string label)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            pdfsToMerge.Add(path);
            mergedParts.Add(label);
        }

        if (!String.IsNullOrWhiteSpace(reservation.ReservationId))
        {
            var reservationReceipt = await GenerateReservationAsync(reservation, accountFolder, ct);
            AddPart(reservationReceipt, "קבלת הזמנה");
        }
        var contract = contractPages is not null
            ? await fileDownloader.ExtractPdfPagesAsync(contractPath, accountFolder, contractPages.Pages, deleteOriginal: true, ct)
            : await fileDownloader.ExtractPdfPagesAsync(contractPath, accountFolder, pageCount: 20, deleteOriginal: true, ct);
        if (String.IsNullOrWhiteSpace(contract))
        {
            contract = await fileDownloader.ImageToPdfAsync(submission.ContractLink.Replace("\"", ""), Path.Combine(accountFolder, "contract.pdf"),deleteOriginal: true, ct);
        }
        // Only claim the chosen pages when the cut contract really was produced.
        var contractCut = contractPages is not null && !string.IsNullOrWhiteSpace(contract);
        AddPart(contract, contractCut ? $"חוזה ({contractPages!.PagesText})" : "חוזה");
        var contractMissing = !string.IsNullOrWhiteSpace(contractPath) && string.IsNullOrWhiteSpace(contract);

        AddPart(await ConvertOrMoveAsync(submission.PickupLink, "pickup.pdf", accountFolder, ct), "טופס מסירה");
        AddPart(await ConvertOrMoveAsync(submission.ReturnLink, "return.pdf", accountFolder, ct), "טופס החזרה");
        
        
        var shouldGenerateAgreement =
            !string.IsNullOrWhiteSpace(submission.ReservationNumber) ||
            submission.Brand == "autotel";

        if (shouldGenerateAgreement)
        {
            var agreement = await agreementGenerator.GenerateAsync(submission.AccountFullName, submission.CreatedOn, submission.Brand, accountFolder, ct);
            AddPart(agreement, "הסכם");
        }

        await fileDownloader.MergePdfsAsync(pdfsToMerge, Path.Combine(accountFolder, "contract.pdf"), deleteSources: true, ct);

        // The driver now exists in Betterway: attach the license (+ passport) and the merged contract.
        BetterwayUploadResult? upload = null;
        if (createDriver)
        {
            var passport = new[] { "passport_email.pdf", "passport.pdf" }
                .Select(name => Path.Combine(accountFolder, name))
                .FirstOrDefault(File.Exists);
            var licenseFiles = new[] { Path.Combine(accountFolder, "license.pdf"), passport }
                .Where(p => p is not null && File.Exists(p))
                .Select(p => p!)
                .ToList();
            var contractFile = Path.Combine(accountFolder, "contract.pdf");

            upload = await documentUpload.UploadAsync(new BetterwayUploadRequest(
                profile, submission.DriverId, payload.PlateNumber, payload.ContractStartDate,
                licenseFiles, File.Exists(contractFile) ? contractFile : null), ct);

            // The same contract file on each extra contract (the license is already there).
            for (var i = 0; i < extraContracts.Count; i++)
            {
                if (!extraContracts[i].Created || !File.Exists(contractFile)) continue;
                var extraUpload = await documentUpload.UploadAsync(new BetterwayUploadRequest(
                    profile, submission.DriverId, payload.PlateNumber, extraContracts[i].Piece.Start, [], contractFile), ct);
                extraContracts[i] = extraContracts[i] with { Upload = extraUpload.Contract };
            }
        }

        // shellService.OpenDirectory(accountFolder);
        


        return new DriverSubmissionResult
        {
            ResponseBody = result,
            DriversFileName = driverPaths.DriversFile(submission.ServiceType),
            AccountFolder = accountFolder,
            AgreementGenerated = shouldGenerateAgreement,
            ContractPages = contractCut ? contractPages!.PagesText : string.Empty,
            ContractAppendixFound = contractCut && contractPages!.AppendixFound,
            ContractMissing = contractMissing,
            MergedParts = mergedParts,
            BetterwayUpload = upload,
            ContractPieces = pieces,
            ExtraContracts = extraContracts,
        };
    }

    /// <summary>
    /// Page 1 + Appendix A of the customer contract. When Appendix A can't be found, opens the contract
    /// and asks the user which pages to use. Returns null when there is no contract PDF (nothing to choose).
    /// Throws <see cref="OperationCanceledException"/> if the user cancels.
    /// </summary>
    private async Task<ContractPageSelection?> ChooseContractPagesAsync(string contractPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(contractPath) || !File.Exists(contractPath) ||
            !string.Equals(Path.GetExtension(contractPath), ".pdf", StringComparison.OrdinalIgnoreCase))
            return null;

        ContractPageSelection selection;
        try
        {
            selection = await Task.Run(() => ContractPageSelector.Select(contractPath), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error(ex, $"Contract page detection failed: {contractPath}");
            selection = new ContractPageSelection(new[] { 1 }, false, 0, 0, CountPages(contractPath), ex.Message);
        }

        AppLog.Info($"Contract pages for '{Path.GetFileName(contractPath)}': [{selection.PagesText}] — {selection.Reason}");
        if (selection.AppendixFound) return selection;

        // Let the user see the contract while answering.
        try { NotificationAction.OpenFile(contractPath).Invoke(); }
        catch (Exception ex) { AppLog.Error(ex, "Opening contract for manual page choice"); }

        var pageCount = selection.PageCount;
        var answer = await notifications.PromptAsync(
            UiText.ContractAppendixNotFoundTitle,
            UiText.ContractAppendixNotFound(Path.GetFileName(contractPath), pageCount),
            "1, ",
            text => PageRangeFormatter.TryParse(text, pageCount) is not null,
            UiText.UseThesePages);

        var pages = answer is null ? null : PageRangeFormatter.TryParse(answer, pageCount);
        if (pages is null) throw new OperationCanceledException();

        return selection with { Pages = pages, AppendixFound = false, Reason = "chosen by user" };
    }

    private static int CountPages(string pdfPath)
    {
        try
        {
            using var doc = PdfSharpCore.Pdf.IO.PdfReader.Open(pdfPath, PdfSharpCore.Pdf.IO.PdfDocumentOpenMode.Import);
            return doc.PageCount;
        }
        catch
        {
            return 1;
        }
    }
    private static DateTime ParseReservationDate(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new UserFacingException($"חסר {fieldName} — אי אפשר להפיק קבלת הזמנה.");
        if (!DateInputParser.TryParse(value, out var date))
            throw new UserFacingException($"{fieldName} לא תקין: \"{value}\". הפורמט הנדרש: dd/MM/yyyy HH:mm");
        return date;
    }

    private async Task<string> GenerateReservationAsync(ReservationReceipt reservation, string accountFolder, CancellationToken ct)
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
    private async Task<IReadOnlyList<DriverContractPiece>> ValidateSubmission(
        DriverSubmission submission, BetterwayProfile profile, DriverImportPayload payload, DateTime fine)
    {
        if (submission.ReportStartDate == submission.ReportEndDate)
            throw new UserFacingException("תאריך ההתחלה ותאריך הסיום זהים — שנה את טווח החוזה.");
        
        var fields = new Dictionary<string, string>
        {
            ["לוחית רישוי"] = submission.CarLicense,
            ["שם מלא"] = submission.AccountFullName,
            ["תעודת זהות"] = submission.DriverId,
            ["טלפון"] = submission.Phone,
            ["תאריך התחלה"] = submission.ReportStartDate,
            ["תאריך סיום"] = submission.ReportEndDate,
            ["רישיון נהיגה"] = submission.DriverLicense,
            ["כתובת"] = submission.Address,
            ["מספר בית"] = submission.House,
            ["עיר"] = submission.City,
            ["אימייל"] = submission.Email,
            ["מיקוד"] = submission.PostalCode,
            ["סוג שירות"] = submission.ServiceType,
            ["תאריך יצירה"] = submission.CreatedOn
        };

        var missing = fields.FirstOrDefault(x => string.IsNullOrWhiteSpace(x.Value));
        if (!string.IsNullOrWhiteSpace(missing.Key))
            throw new UserFacingException($"חסר שדה: {missing.Key}.");
        
        ParseReportDate(submission.ReportStartDate, "תאריך התחלה");
        ParseReportDate(submission.ReportEndDate,   "תאריך סיום");
        // Check exactly the dates Betterway will get (the end is the later of the contract end and the fine).
        var start = payload.ContractStartDate;
        var end   = payload.ContractEndDate;
        if (start > end)
            throw new UserFacingException("תאריך ההתחלה מאוחר מתאריך הסיום.");
        
        var vehicle = await betterwayVehicleSearch.FindByPlateAsync(profile, NormalizePlate(submission.CarLicense));
        if (vehicle is null)
            throw new UserFacingException($"הרכב {submission.CarLicense} לא נמצא ב-Betterway.");
        
        // Betterway refuses a driver contract that isn't fully inside one of the car's ranges: its ownership
        // contracts when it has any, otherwise its ownership periods (current and past). Ranges are never joined;
        // the period is cut at their edges. Nothing has been sent yet, so a problem stops here with the reason.
        var rangeLabel = vehicle.RangeKind == CarRangeKind.OwnershipContract ? "חוזה בעלות" : "תקופת בעלות";
        var rangeText = vehicle.Ranges.Count == 0 ? "none given" : string.Join(", ", vehicle.Ranges);

        var pieces = DriverContractPlanner.Plan(start, end, fine, vehicle.Ranges);
        AppLog.Info($"Car range for {vehicle.PlateNumber}: {vehicle.RangeKind} {rangeText}; driver {start:dd/MM/yyyy HH:mm}–{end:dd/MM/yyyy HH:mm}, " +
                    $"fine {fine:dd/MM/yyyy HH:mm} → {(pieces is null ? "no range holds the fine" : string.Join(", ", pieces))}");
        if (pieces is not null) return pieces;

        var ranges = string.Join(", ", vehicle.Ranges.OrderBy(r => r.Start ?? DateTime.MinValue));
        throw new UserFacingException(UiText.FineOutsideCarRanges(fine, rangeLabel, ranges));
    }

    private static DateTime ParseReportDate(string raw, string fieldLabel)
    {
        if (DateInputParser.TryParse(raw, out var result))
            return result;
        
        throw new UserFacingException($"{fieldLabel} בפורמט לא תקין: \"{raw}\".");
        
    }
    
    private static string Clean(string? link) => (link ?? string.Empty).Replace("\"", "");
    private async Task<string?> ConvertOrMoveAsync(string? link, string pdfName, string accountFolder, CancellationToken ct)
    {
        var cleaned = Clean(link);
        var pdf = await FileDownloader.ImageToPdfAsync(cleaned, Path.Combine(accountFolder, pdfName), deleteOriginal: true, ct);
        return string.IsNullOrWhiteSpace(pdf)
            ? await fileDownloader.MoveIfExistsAsync(cleaned, accountFolder, ct)
            : pdf;
    }
    private async Task<string?> CombinePassportWithEmailAsync(string accountFolder, string email, CancellationToken ct)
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

    private static string NormalizePlate(string plate)
        => plate.Trim().Replace("-", "");
}