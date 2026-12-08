namespace Reports.Services.BetterwayApi;

public sealed record VehicleSearchRequest(
    string SearchTerm,
    int PageSize = 20,
    int PageNumber = 1,
    string SortedBy = "Owner",
    bool IsAscending = true,
    int ResultType = 1);

public sealed class VehicleSearchResponse
{
    public string? SearchTerm { get; set; }
    public List<VehicleItem>? Items { get; set; }
    public int TotalResults { get; set; }
    public int TotalPages { get; set; }
    public int CurrentPage { get; set; }
}

public sealed class VehicleItem
{
    public int Id { get; set; }
    public string? PlateNumber { get; set; }
    public string? Model { get; set; }
    public string? Ownership { get; set; }
    public DateTime? StartDate { get; set; }   // contract start (item-level)
    public DateTime? EndDate { get; set; }     // contract end
    public VehicleOwner? Owner { get; set; }
    public ContractProfile? ContractProfile { get; set; }
}

public sealed class VehicleOwner
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}

public sealed class ContractProfile
{
    public int Id { get; set; }
    public string? Name { get; set; }
}

/// <summary>The part of <c>GET api/Vehicles/Mine/{id}</c> that sets the car's allowed dates.</summary>
public sealed class VehicleDetails
{
    /// <summary>"חוזי בעלות" on the car page: the owner's contracts handing the car over.</summary>
    public List<VehicleRangeEntry>? OwnerContracts { get; set; }

    /// <summary>"בעלות נוכחית": the current owner and its period (an empty end = open).</summary>
    public VehicleRangeEntry? Ownership { get; set; }
}

public sealed class VehicleRangeEntry
{
    public int Id { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}

public enum CarRangeKind
{
    /// <summary>The car has ownership contracts: a driver must fit inside one of them.</summary>
    OwnershipContract,
    /// <summary>No ownership contract: a driver must fit inside an ownership period (current or past).</summary>
    Ownership
}

/// <summary>A period; a null side is open.</summary>
public sealed record CarRange(DateTime? Start, DateTime? End)
{
    public bool Contains(DateTime start, DateTime end) =>
        (Start is not { } s || start >= s) && (End is not { } e || end <= e);

    public override string ToString() => $"{Start:dd/MM/yyyy}–{(End is { } e ? e.ToString("dd/MM/yyyy") : "open")}";
}

/// <summary>
/// The car in Betterway and the dates a driver contract on it must fall within
/// (no ranges = Betterway gave none, nothing to check).
/// </summary>
public sealed record VehicleLookupResult(
    int Id,
    string PlateNumber,
    CarRangeKind RangeKind,
    IReadOnlyList<CarRange> Ranges);
