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

    /// <summary>
    /// Builds every document the driver will get (license, contract parts, …) in a staging folder, before
    /// anything is sent to Betterway. Asks for the contract pages when Appendix A isn't found.
    /// </summary>
    Task<PreparedDriverDocuments> PrepareDocumentsAsync(DriverSubmission submission, ReservationReceipt reservation, CancellationToken ct = default);

    /// <summary>Creates the driver (and any extra contracts) and uploads the prepared documents.</summary>
    Task<DriverSubmissionResult> SubmitPreparedAsync(DriverSubmission submission, ReservationReceipt reservation,
        PreparedDriverDocuments prepared, CancellationToken ct = default);
}

/// <summary>Where each document comes from: a URL to download or a local file.</summary>
internal sealed record DocumentLinks(string License, string Passport, string Contract, string Customer, string Pickup, string Return)
{
    public static DocumentLinks From(DriverSubmission s) =>
        new(s.LicenseLink, s.PassportLink, s.ContractLink, s.CustomerLink, s.PickupLink, s.ReturnLink);
}

/// <summary>What went into the customer's folder.</summary>
internal sealed record BuiltDocuments(
    IReadOnlyList<(string Label, int Pages)> Parts,
    bool ContractCut,
    bool ContractMissing,
    bool AgreementGenerated);

public sealed class DriverSubmissionService(
    IDriverPaths driverPaths,
    IFileDownloader fileDownloader,
    IBetterwayDriverApi betterwayDriverApi,
    IBetterwayVehicleSearch betterwayVehicleSearch,
    IAgreementGenerator agreementGenerator,
    IBetterwayDocumentUpload documentUpload,
    ICustomerDocuments documents,
    INotificationService notifications)
    : IDriverSubmissionService
{
    private const string PickupLabel = "טופס מסירה";
    private const string ReturnLabel = "טופס החזרה";

    public async Task<DriverSubmissionResult> SubmitAsync(DriverSubmission submission, ReservationReceipt reservation,bool createDriver = true, CancellationToken ct = default)
    {
        // Decide which contract pages go to Betterway first: if we have to ask and the user cancels,
        // nothing has been sent to Betterway yet.
        var contractPath = submission.ContractLink.Replace("\"", "");
        var contractPages = await ChooseContractPagesAsync(contractPath, ct);

        var profile = BetterwayProfileResolver.Resolve(submission.ServiceType);
        var payload = BuildPayload(submission, reservation);

        var result = "";
        IReadOnlyList<DriverContractPiece> pieces = [];
        var extraContracts = new List<ExtraDriverContract>();
        if (createDriver)
        {
            var created = await CreateInBetterwayAsync(submission, profile, payload, ct);
            if (created is null) return Refused(submission, "");
            (result, pieces, extraContracts, payload) = created.Value;
            if (!DriverResultMessages.IsImportSuccess(result)) return Refused(submission, result);
        }

        Directory.CreateDirectory(driverPaths.DriversFolderPath);
        var accountFolder = AccountFolder(submission);
        Directory.CreateDirectory(accountFolder);

        var built = await BuildDocumentsAsync(submission, reservation, DocumentLinks.From(submission), contractPages, accountFolder, ct);

        // The driver now exists in Betterway: attach the license (+ passport) and the merged contract.
        BetterwayUploadResult? upload = null;
        if (createDriver)
            upload = await UploadAsync(profile, submission, payload, accountFolder, extraContracts, ct);

        return Result(submission, result, accountFolder, built.AgreementGenerated,
            built.ContractCut ? contractPages : null, built.ContractMissing, built.Parts.Select(p => p.Label).ToList(),
            upload, pieces, extraContracts);
    }

    public async Task<PreparedDriverDocuments> PrepareDocumentsAsync(DriverSubmission submission, ReservationReceipt reservation, CancellationToken ct = default)
    {
        // A fresh staging folder; the previous preparation (if any) is thrown away.
        var root = StagingRoot();
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
        catch (Exception ex) { AppLog.Error(ex, "Clearing the previous document staging folder"); }

        var staging = Path.Combine(root, Guid.NewGuid().ToString("N")[..8]);
        var sources = Path.Combine(staging, "src");
        var docs = Path.Combine(staging, "docs");
        Directory.CreateDirectory(sources);
        Directory.CreateDirectory(docs);

        // Local files are copied (the build moves or deletes what it is given); URLs stay URLs.
        var originals = new List<string>();
        string Stage(string link)
        {
            var path = (link ?? "").Trim().Replace("\"", "");
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile) path = uri.LocalPath;
            if (path.Length == 0 || !File.Exists(path)) return link ?? "";
            var copy = Path.Combine(sources, $"{originals.Count}_{Path.GetFileName(path)}");
            File.Copy(path, copy, overwrite: true);
            originals.Add(path);
            return copy;
        }
        var links = new DocumentLinks(
            Stage(submission.LicenseLink), Stage(submission.PassportLink), Stage(submission.ContractLink),
            Stage(submission.CustomerLink), Stage(submission.PickupLink), Stage(submission.ReturnLink));

        var contractPages = await ChooseContractPagesAsync(links.Contract.Replace("\"", ""), ct);
        var built = await BuildDocumentsAsync(submission, reservation, links, contractPages, docs, ct);

        var items = new List<PreparedDocument>();

        // License slot: the license, and the passport (+ email page) for a tourist; with neither (a business,
        // or nothing downloaded), the customer document goes there instead.
        var license = Path.Combine(docs, "license.pdf");
        var passportEmail = Path.Combine(docs, "passport_email.pdf");
        var passport = Path.Combine(docs, "passport.pdf");
        var customer = Path.Combine(docs, "customer.pdf");
        var customerInLicenseSlot = LicenseSlotFiles(docs).Contains(customer);
        if (File.Exists(license))
            items.Add(new PreparedDocument("רשיון", "רשיון נהיגה", PreparedDocumentState.Ready, license, 1, CountPages(license)));
        else if (customerInLicenseSlot)
            items.Add(new PreparedDocument("רשיון", "מסמך לקוח (במקום רשיון)", PreparedDocumentState.Ready, customer, 1, CountPages(customer),
                string.IsNullOrWhiteSpace(submission.LicenseLink) ? "אין רשיון" : "הרשיון לא הורד"));
        else
            items.Add(new PreparedDocument("רשיון", "רשיון נהיגה", PreparedDocumentState.Missing,
                Note: string.IsNullOrWhiteSpace(submission.LicenseLink) ? "אין קישור לרשיון" : "הקובץ לא הורד"));

        if (File.Exists(passportEmail))
            items.Add(new PreparedDocument("רשיון", "דרכון + דף אימייל", PreparedDocumentState.Ready, passportEmail, 1, CountPages(passportEmail)));
        else if (File.Exists(passport))
            items.Add(new PreparedDocument("רשיון", "דרכון", PreparedDocumentState.Ready, passport, 1, CountPages(passport)));
        else if (!string.IsNullOrWhiteSpace(submission.PassportLink))
            items.Add(new PreparedDocument("רשיון", "דרכון", PreparedDocumentState.Missing, Note: "הקובץ לא הורד"));

        // Contract slot: each part of the merged contract.pdf, in order.
        var contract = Path.Combine(docs, "contract.pdf");
        var page = 1;
        foreach (var (label, pages) in built.Parts)
        {
            items.Add(new PreparedDocument("חוזה", label, PreparedDocumentState.Ready, contract, page, pages));
            page += Math.Max(pages, 1);
        }
        if (!built.Parts.Any(p => p.Label.StartsWith("חוזה", StringComparison.Ordinal)))
            items.Add(new PreparedDocument("חוזה", "חוזה", PreparedDocumentState.Missing,
                Note: string.IsNullOrWhiteSpace(submission.ContractLink) ? "אין קישור לחוזה" : "לא ניתן היה להוסיף את החוזה"));
        foreach (var (label, link) in new[] { (PickupLabel, submission.PickupLink), (ReturnLabel, submission.ReturnLink) })
            if (!built.Parts.Any(p => p.Label == label))
                items.Add(new PreparedDocument("חוזה", label, PreparedDocumentState.Missing,
                    Note: string.IsNullOrWhiteSpace(link) ? "לא נמצא" : "לא ניתן היה להוסיף"));

        // Kept in the customer's folder only (not sent).
        if (File.Exists(customer) && !customerInLicenseSlot)
            items.Add(new PreparedDocument("בתיקיה בלבד", "מסמך לקוח", PreparedDocumentState.Ready, customer, 1, CountPages(customer), "לא נשלח ל-Betterway"));

        AppLog.Info($"Driver documents prepared: {items.Count(i => i.IsReady)} ready, {items.Count(i => !i.IsReady)} missing " +
                    $"[{string.Join(", ", items.Select(i => $"{i.Label}:{(i.IsReady ? "ok" : "missing")}"))}]");

        return new PreparedDriverDocuments
        {
            StagingFolder = staging,
            DocsFolder = docs,
            Items = items,
            Originals = originals,
            MergedParts = built.Parts.Select(p => p.Label).ToList(),
            ContractPages = contractPages,
            ContractCut = built.ContractCut,
            ContractMissing = built.ContractMissing,
            AgreementGenerated = built.AgreementGenerated,
        };
    }

    public async Task<DriverSubmissionResult> SubmitPreparedAsync(DriverSubmission submission, ReservationReceipt reservation,
        PreparedDriverDocuments prepared, CancellationToken ct = default)
    {
        if (!Directory.Exists(prepared.DocsFolder))
            throw new UserFacingException("המסמכים שהוכנו כבר לא קיימים. הכן את המסמכים שוב.");

        var profile = BetterwayProfileResolver.Resolve(submission.ServiceType);
        var payload = BuildPayload(submission, reservation);

        var created = await CreateInBetterwayAsync(submission, profile, payload, ct);
        if (created is null) return Refused(submission, "");
        var (result, pieces, extraContracts, finalPayload) = created.Value;
        if (!DriverResultMessages.IsImportSuccess(result)) return Refused(submission, result);

        // The driver exists: the prepared files move to the customer's folder, then go to Betterway from there.
        Directory.CreateDirectory(driverPaths.DriversFolderPath);
        var accountFolder = AccountFolder(submission);
        Directory.CreateDirectory(accountFolder);
        foreach (var file in Directory.EnumerateFiles(prepared.DocsFolder))
            File.Copy(file, Path.Combine(accountFolder, Path.GetFileName(file)), overwrite: true);

        var upload = await UploadAsync(profile, submission, finalPayload, accountFolder, extraContracts, ct);

        // As the one-step send did: the original downloads are used up.
        foreach (var original in prepared.Originals)
        {
            try { if (File.Exists(original)) File.Delete(original); }
            catch (Exception ex) { AppLog.Error(ex, "Deleting an original document after the send"); }
        }
        try { Directory.Delete(prepared.StagingFolder, recursive: true); }
        catch (Exception ex) { AppLog.Error(ex, "Deleting the document staging folder"); }

        return Result(submission, result, accountFolder, prepared.AgreementGenerated,
            prepared.ContractCut ? prepared.ContractPages : null, prepared.ContractMissing, prepared.MergedParts,
            upload, pieces, extraContracts);
    }

    private static string StagingRoot() => Path.Combine(Path.GetTempPath(), "FinesDesk", "driver-docs");

    private string AccountFolder(DriverSubmission submission) => Path.Combine(
        driverPaths.DriversFolderPath,
        $"{submission.AccountFullName} - {NormalizePlate(submission.CarLicense)}");

    private static DriverImportPayload BuildPayload(DriverSubmission submission, ReservationReceipt reservation)
    {
        var dtReservationEndTime = DateInputParser.Parse(reservation.ReservationEndTime ?? "");
        var dtReportEndDate = DateInputParser.Parse(submission.ReportEndDate);
        var contractEndDate =
            dtReportEndDate < dtReservationEndTime ? dtReservationEndTime : DateInputParser.UpperRound(dtReportEndDate);
        return new DriverImportPayload(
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
    }

    /// <summary>
    /// Creates the driver contract(s): the one holding the fine first, then the rest of the period in the car's
    /// other ranges. Returns Betterway's answer to the first; a refusal there stops (nothing else sent).
    /// </summary>
    private async Task<(string Result, IReadOnlyList<DriverContractPiece> Pieces, List<ExtraDriverContract> Extras, DriverImportPayload Payload)?>
        CreateInBetterwayAsync(DriverSubmission submission, BetterwayProfile profile, DriverImportPayload payload, CancellationToken ct)
    {
        var extraContracts = new List<ExtraDriverContract>();
        // The contract may be cut to fit the car's ranges in Betterway: the piece holding the fine first.
        var pieces = await ValidateSubmission(submission, profile, payload, DateInputParser.Parse(submission.ReportEndDate));
        payload = payload with { ContractStartDate = pieces[0].Start, ContractEndDate = pieces[0].End };
        var result = await betterwayDriverApi.CreateDriverAsync(payload, profile, ct);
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
        }
        return (result, pieces, extraContracts, payload);
    }

    private DriverSubmissionResult Refused(DriverSubmission submission, string result) => new()
    {
        ResponseBody = result,
        DriversFileName = driverPaths.DriversFile(submission.ServiceType),
        AccountFolder = driverPaths.DriversFolderPath,
        AgreementGenerated = false
    };

    private DriverSubmissionResult Result(DriverSubmission submission, string result, string accountFolder, bool agreement,
        ContractPageSelection? cutPages, bool contractMissing, IReadOnlyList<string> mergedParts,
        BetterwayUploadResult? upload, IReadOnlyList<DriverContractPiece> pieces, IReadOnlyList<ExtraDriverContract> extraContracts) => new()
    {
        ResponseBody = result,
        DriversFileName = driverPaths.DriversFile(submission.ServiceType),
        AccountFolder = accountFolder,
        AgreementGenerated = agreement,
        ContractPages = cutPages?.PagesText ?? string.Empty,
        ContractAppendixFound = cutPages?.AppendixFound ?? false,
        ContractMissing = contractMissing,
        MergedParts = mergedParts,
        BetterwayUpload = upload,
        ContractPieces = pieces,
        ExtraContracts = extraContracts,
    };

    /// <summary>
    /// Builds the customer's documents in <paramref name="accountFolder"/>: license, passport (+ email page),
    /// customer image, and contract.pdf merged from the reservation receipt, contract pages, pickup, return
    /// and agreement.
    /// </summary>
    private async Task<BuiltDocuments> BuildDocumentsAsync(DriverSubmission submission, ReservationReceipt reservation,
        DocumentLinks links, ContractPageSelection? contractPages, string accountFolder, CancellationToken ct)
    {
        var contractPath = links.Contract.Replace("\"", "");
        var pdfsToMerge = new List<string>();

        await fileDownloader.DownloadAsPdfAsync(links.License, "license", accountFolder, ct);

        await fileDownloader.DownloadAsPdfAsync(links.Passport, "passport", accountFolder, ct);
        await documents.CombinePassportWithEmailAsync(accountFolder, submission.Email, ct);

        await fileDownloader.ImageToPdfAsync(links.Customer.Replace("\"", ""), Path.Combine(accountFolder, "customer.pdf"),
            deleteOriginal: true, ct);
        await fileDownloader.MoveIfExistsAsync(links.Customer.Replace("\"", ""), accountFolder, ct);
        // What actually went into contract.pdf, in order — reported to the user.
        var parts = new List<(string Label, int Pages)>();
        void AddPart(string? path, string label)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            pdfsToMerge.Add(path);
            parts.Add((label, CountPages(path)));
        }

        if (!String.IsNullOrWhiteSpace(reservation.ReservationId))
        {
            var reservationReceipt = await documents.GenerateReservationAsync(reservation, accountFolder, ct);
            AddPart(reservationReceipt, "קבלת הזמנה");
        }
        var contract = contractPages is not null
            ? await fileDownloader.ExtractPdfPagesAsync(contractPath, accountFolder, contractPages.Pages, deleteOriginal: true, ct)
            : await fileDownloader.ExtractPdfPagesAsync(contractPath, accountFolder, pageCount: 20, deleteOriginal: true, ct);
        if (String.IsNullOrWhiteSpace(contract))
        {
            contract = await fileDownloader.ImageToPdfAsync(contractPath, Path.Combine(accountFolder, "contract.pdf"),deleteOriginal: true, ct);
        }
        // Only claim the chosen pages when the cut contract really was produced.
        var contractCut = contractPages is not null && !string.IsNullOrWhiteSpace(contract);
        AddPart(contract, contractCut ? $"חוזה ({contractPages!.PagesText})" : "חוזה");
        var contractMissing = !string.IsNullOrWhiteSpace(contractPath) && string.IsNullOrWhiteSpace(contract);

        AddPart(await documents.ConvertOrMoveAsync(links.Pickup, "pickup.pdf", accountFolder, ct), PickupLabel);
        AddPart(await documents.ConvertOrMoveAsync(links.Return, "return.pdf", accountFolder, ct), ReturnLabel);

        var shouldGenerateAgreement =
            !string.IsNullOrWhiteSpace(submission.ReservationNumber) ||
            submission.Brand == "autotel";

        if (shouldGenerateAgreement)
        {
            var agreement = await agreementGenerator.GenerateAsync(submission.AccountFullName, submission.CreatedOn, submission.Brand, accountFolder, ct);
            AddPart(agreement, "הסכם");
        }

        await fileDownloader.MergePdfsAsync(pdfsToMerge, Path.Combine(accountFolder, "contract.pdf"), deleteSources: true, ct);

        return new BuiltDocuments(parts, contractCut, contractMissing, shouldGenerateAgreement);
    }

    /// <summary>
    /// What goes into Betterway's license slot: the license and the passport (+ email page); with neither,
    /// the customer document (a business profile, or the only ID there is).
    /// </summary>
    private static List<string> LicenseSlotFiles(string folder)
    {
        var passport = new[] { "passport_email.pdf", "passport.pdf" }
            .Select(name => Path.Combine(folder, name))
            .FirstOrDefault(File.Exists);
        var files = new[] { Path.Combine(folder, "license.pdf"), passport }
            .Where(p => p is not null && File.Exists(p))
            .Select(p => p!)
            .ToList();
        var customer = Path.Combine(folder, "customer.pdf");
        if (files.Count == 0 && File.Exists(customer)) files.Add(customer);
        return files;
    }

    /// <summary>Attaches the license (+ passport) and the merged contract; the contract also to each extra contract.</summary>
    private async Task<BetterwayUploadResult> UploadAsync(BetterwayProfile profile, DriverSubmission submission,
        DriverImportPayload payload, string accountFolder, List<ExtraDriverContract> extraContracts, CancellationToken ct)
    {
        var licenseFiles = LicenseSlotFiles(accountFolder);
        var contractFile = Path.Combine(accountFolder, "contract.pdf");

        var upload = await documentUpload.UploadAsync(new BetterwayUploadRequest(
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
        return upload;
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
    
    private static string NormalizePlate(string plate)
        => plate.Trim().Replace("-", "");
}