using System.IO;

namespace Reports.Services.Deposition;

public interface IDepositionSubmissionService
{
    Task<string> SubmitAsync(DepositionData submission, CancellationToken ct = default);
}

public sealed class DepositionSubmissionService(IDepositionGenerator depositionGenerator)
    : IDepositionSubmissionService
{
    public Task<string> SubmitAsync(DepositionData submission, CancellationToken ct = default)
    {
        var downloadsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads");

        Directory.CreateDirectory(downloadsPath);

        return depositionGenerator.GenerateAsync(
            submission,
            downloadsPath,
            ct);
    }
}