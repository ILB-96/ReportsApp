using Reports.Services.Files;

namespace Reports.Services.Drivers;

public enum PreparedDocumentState
{
    Ready,
    Missing,
}

/// <summary>
/// One document as Betterway will get it. Contract parts all live in the one merged contract.pdf, so each
/// part points at its first page there.
/// </summary>
public sealed record PreparedDocument(
    string Group,
    string Label,
    PreparedDocumentState State,
    string? FilePath = null,
    int StartPage = 1,
    int PageCount = 0,
    string Note = "")
{
    public bool IsReady => State == PreparedDocumentState.Ready;
    public string StateText => IsReady ? "✓" : "✗";
    public string PagesText => IsReady && PageCount > 0 ? (PageCount == 1 ? "עמוד 1" : $"{PageCount} עמודים") : "";
    public string Details => string.Join(" · ", new[] { PagesText, Note }.Where(s => s.Length > 0));
}

/// <summary>
/// The driver's documents, built before anything is sent to Betterway, in a staging folder (the originals are
/// copied, not moved, so preparing again starts from the same files).
/// </summary>
public sealed class PreparedDriverDocuments
{
    public required string StagingFolder { get; init; }

    /// <summary>The folder the files were built in (they move to the customer's folder after a send).</summary>
    public required string DocsFolder { get; init; }

    public required IReadOnlyList<PreparedDocument> Items { get; init; }

    /// <summary>Original local files used, deleted after a successful send (as the one-step send did).</summary>
    public required IReadOnlyList<string> Originals { get; init; }

    public required IReadOnlyList<string> MergedParts { get; init; }
    public ContractPageSelection? ContractPages { get; init; }
    public bool ContractCut { get; init; }
    public bool ContractMissing { get; init; }
    public bool AgreementGenerated { get; init; }

    public int MissingCount => Items.Count(i => !i.IsReady);
}
