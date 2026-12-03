using System.IO;
using Reports.Services.Crm;

namespace Reports.Services.Agreement;

public interface IAgreementSubmissionService
{
    /// <returns>Path of the generated agreement file.</returns>
    Task<string> SubmitAsync(DriverAgreementData submission, CancellationToken ct = default);
}

public sealed class AgreementSubmissionService(IAgreementGenerator agreementGenerator)
    : IAgreementSubmissionService
{
    public Task<string> SubmitAsync(DriverAgreementData submission, CancellationToken ct = default)
    {
        var downloadsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");

        if (string.IsNullOrWhiteSpace(submission.Brand))
            throw new Reports.Services.UI.UserFacingException("לא זוהה המותג (אוטותל / גוטו) — אי אפשר לבחור תבנית הסכם.");

        return agreementGenerator.GenerateAsync(
            submission.FullName,
            submission.CreatedOn,
            submission.Brand,
            downloadsPath,
            ct);
    }
}