namespace Reports.Services.Drivers;

public sealed class DriverSubmissionResult
{
    public required string ResponseBody { get; init; }
    public required string DriversFileName { get; init; }
    public required string AccountFolder { get; init; }
    public bool AgreementGenerated { get; init; }

    /// <summary>Contract pages sent to Betterway, e.g. "1, 18–20" (empty when there was no contract PDF).</summary>
    public string ContractPages { get; init; } = string.Empty;

    /// <summary>True when the pages were found automatically (Appendix A), false when the user typed them.</summary>
    public bool ContractAppendixFound { get; init; }

    /// <summary>A contract file was chosen but could not be added to contract.pdf.</summary>
    public bool ContractMissing { get; init; }

    /// <summary>Hebrew names of the parts merged into contract.pdf, in order.</summary>
    public IReadOnlyList<string> MergedParts { get; init; } = [];

    /// <summary>The automatic upload of the license/passport and contract to Betterway (null when not attempted).</summary>
    public Reports.Services.BetterwayApi.BetterwayUploadResult? BetterwayUpload { get; init; }

    /// <summary>The driver contract(s) planned in Betterway, the one holding the fine first (empty = none sent).</summary>
    public IReadOnlyList<DriverContractPiece> ContractPieces { get; init; } = [];

    /// <summary>Contracts beyond the first, for the rest of the period in the car's other ranges.</summary>
    public IReadOnlyList<ExtraDriverContract> ExtraContracts { get; init; } = [];
}

/// <summary>An extra driver contract: whether Betterway created it, and the contract file upload to it.</summary>
public sealed record ExtraDriverContract(
    DriverContractPiece Piece,
    bool Created,
    Reports.Services.BetterwayApi.BetterwayUploadStatus Upload = Reports.Services.BetterwayApi.BetterwayUploadStatus.NoFile);