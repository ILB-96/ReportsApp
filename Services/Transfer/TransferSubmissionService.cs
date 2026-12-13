using System.IO;
using Reports.Services.Agreement;
using Reports.Services.BetterwayExternal;
using Reports.Services.Drivers;
using Reports.Services.Files;
using Reports.Services.UI;
using Reports.Utilities;

namespace Reports.Services.Transfer;

public interface ITransferSubmissionService
{
    /// <summary>Builds the customer's documents (separate PDFs, not merged) and transfers the fine in Betterway.</summary>
    Task<TransferResult> SubmitAsync(TransferSubmission submission, CancellationToken ct = default);
}

/// <summary>
/// The Betterway transfer (הסבה) through the external API. Documents by customer:
/// <list type="bullet">
/// <item>Back office (Goto/Autotel, has a reservation): the generated agreement → CustomerContractFirstPage,
/// the generated reservation receipt → ContractTransferSignDoc.</item>
/// <item>FlexOffice (Goto Lease/Colmobil): the whole contract → ContractTransferSignDoc, the pickup form →
/// ContractPickUpForm, the return form (if any) → ContractReturnForm.</item>
/// <item>License slot: Israeli license; tourist license + passport + email page; business: the pasted profile image.</item>
/// </list>
/// </summary>
public sealed class TransferSubmissionService(
    IDriverPaths driverPaths,
    IFileDownloader fileDownloader,
    IAgreementGenerator agreementGenerator,
    ICustomerDocuments documents,
    IBetterwayExternalClient betterway) : ITransferSubmissionService
{
    public async Task<TransferResult> SubmitAsync(TransferSubmission submission, CancellationToken ct = default)
    {
        var customer = submission.Customer;
        var plate = Plate(submission.Report.PlateNumber ?? customer.CarLicense);
        var folder = Path.Combine(driverPaths.DriversFolderPath, FileNameUtils.SanitizeFileName($"{customer.AccountFullName} - {plate}"));
        Directory.CreateDirectory(folder);

        var sent = new List<TransferDocument>();
        var missing = new List<string>();
        void Add(string field, string label, string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                sent.Add(new TransferDocument(field, label, path, new FileInfo(path).Length));
            else
                missing.Add(label);
        }

        // Contract documents, by where the customer comes from.
        if (submission.IsBackOffice)
        {
            Add(nameof(TransferData.CustomerContractFirstPage), "הסכם",
                await agreementGenerator.GenerateAsync(customer.AccountFullName, customer.CreatedOn, customer.Brand, folder, ct));
            Add(nameof(TransferData.ContractTransferSignDoc), "קבלת הזמנה",
                await documents.GenerateReservationAsync(submission.Reservation, folder, ct));
        }
        else
        {
            Add(nameof(TransferData.ContractTransferSignDoc), "חוזה",
                await documents.ConvertOrMoveAsync(customer.ContractLink, "contract.pdf", folder, ct));
            Add(nameof(TransferData.ContractPickUpForm), "טופס מסירה",
                await documents.ConvertOrMoveAsync(customer.PickupLink, "pickup.pdf", folder, ct));
            if (!string.IsNullOrWhiteSpace(customer.ReturnLink))
                Add(nameof(TransferData.ContractReturnForm), "טופס החזרה",
                    await documents.ConvertOrMoveAsync(customer.ReturnLink, "return.pdf", folder, ct));
        }

        // The license slot.
        var license = submission.Kind switch
        {
            CustomerKind.Business => await documents.ConvertOrMoveAsync(customer.CustomerLink, "business_profile.pdf", folder, ct),
            CustomerKind.Tourist => await TouristLicenseAsync(customer, folder, ct),
            _ => await fileDownloader.DownloadAsPdfAsync(customer.LicenseLink, "license", folder, ct),
        };
        Add(nameof(TransferData.ContractDriversLicense), submission.Kind switch
        {
            CustomerKind.Business => "צילום פרופיל העסק",
            CustomerKind.Tourist => "רשיון, דרכון ואימייל",
            _ => "רשיון נהיגה",
        }, license);

        // Nothing goes to Betterway while a required document is missing (they'd refuse or, worse, accept it).
        if (missing.Count > 0)
            throw new UserFacingException($"חסרים מסמכים להסבה: {string.Join(", ", missing)}. הוסף אותם ונסה שוב. הקבצים שנוצרו נמצאים בתיקייה {folder}.");

        var data = await BuildAsync(submission, plate, sent, ct);
        AppLog.Info($"Transfer {submission.Report.Account} report {submission.Report.Id}: {submission.Kind}, " +
                    $"{(submission.IsBackOffice ? "back office" : "FlexOffice")}, rental {submission.RentalStart:dd/MM/yyyy HH:mm}–{submission.RentalEnd:dd/MM/yyyy HH:mm}, " +
                    $"documents {string.Join(", ", sent.Select(d => $"{d.Field} {d.Bytes / 1024} KB"))}");

        var api = await betterway.SetTransferDataAsync(submission.Report.Account, submission.Report.Id, data, ct);
        return new TransferResult(api, folder, sent, missing);
    }

    private async Task<string?> TouristLicenseAsync(DriverSubmission customer, string folder, CancellationToken ct)
    {
        var license = await fileDownloader.DownloadAsPdfAsync(customer.LicenseLink, "license", folder, ct);
        await fileDownloader.DownloadAsPdfAsync(customer.PassportLink, "passport", folder, ct);
        var passport = await documents.CombinePassportWithEmailAsync(folder, customer.Email, ct)
                       ?? (File.Exists(Path.Combine(folder, "passport.pdf")) ? Path.Combine(folder, "passport.pdf") : null);

        var parts = new[] { license, passport }.Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p)).Select(p => p!).ToList();
        if (parts.Count == 0) return null;
        if (parts.Count == 1) return parts[0];
        return await fileDownloader.MergePdfsAsync(parts, Path.Combine(folder, "license_passport.pdf"), deleteSources: false, ct);
    }

    private static async Task<TransferData> BuildAsync(TransferSubmission s, string plate, IReadOnlyList<TransferDocument> docs, CancellationToken ct)
    {
        var c = s.Customer;
        var tourist = s.Kind == CustomerKind.Tourist;
        var data = new TransferData
        {
            CarNumber = plate,
            DriverFirstName = s.FirstName.Trim(),
            DriverLastName = s.LastName.Trim(),
            DriverIDNumber = tourist ? null : Digits(c.DriverId),
            DriverPassportNumber = tourist ? c.DriverId.Trim() : null,
            DriverIsFromAbroad = tourist,
            DriverCity = c.City.Trim(),
            DriverStreet = NullIfEmpty(c.Address),
            DriverBuilding = NullIfEmpty(c.House),
            DriverPostalCode = c.PostalCode.Trim(),
            DriverLicenseNumber = s.Kind == CustomerKind.Business ? null : NullIfEmpty(c.DriverLicense),
            DriverMobilePhoneNumber = NullIfEmpty(c.Phone),
            DriverEmail = NullIfEmpty(c.Email),
            RentalContractStart = s.RentalStart,
            RentalContractEnd = s.RentalEnd,
        };

        foreach (var doc in docs)
        {
            var base64 = Convert.ToBase64String(await File.ReadAllBytesAsync(doc.Path, ct));
            typeof(TransferData).GetProperty(doc.Field)!.SetValue(data, base64);
        }
        return data;
    }

    private static string Plate(string plate) => new(plate.Where(char.IsDigit).ToArray());
    private static string Digits(string s) => new(s.Where(char.IsDigit).ToArray());
    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
