using Reports.Services.BetterwayApi;

namespace Reports.Services.Drivers;

/// <summary>One driver contract to create in Betterway.</summary>
public sealed record DriverContractPiece(DateTime Start, DateTime End)
{
    public override string ToString() => $"{Start:dd/MM/yyyy HH:mm}–{End:dd/MM/yyyy HH:mm}";
}

/// <summary>
/// Fits the driver's period into the car's ranges in Betterway. Each driver contract must lie fully inside one
/// range (ranges are never joined), so the period is cut at the range edges:
/// <list type="bullet">
/// <item>the piece holding the fine is required and comes first;</item>
/// <item>the rest of the period that falls in other ranges becomes extra contracts;</item>
/// <item>time outside every range is dropped.</item>
/// </list>
/// </summary>
public static class DriverContractPlanner
{
    /// <summary>Gap kept between two pieces so Betterway doesn't see them as overlapping.</summary>
    private static readonly TimeSpan Gap = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The contracts to create, the fine's first. Null when no range holds the fine (nothing valid to create).
    /// No ranges at all = nothing to fit, the period is used as is.
    /// </summary>
    public static IReadOnlyList<DriverContractPiece>? Plan(DateTime start, DateTime end, DateTime fine, IReadOnlyList<CarRange> ranges)
    {
        if (ranges.Count == 0) return [new DriverContractPiece(start, end)];

        // The fine's range: of those holding it, the one that keeps the most of the driver's period.
        var fineRange = ranges
            .Where(r => Contains(r, fine))
            .Select(r => (Range: r, Piece: Clip(r, start, end)))
            .Where(x => x.Piece is not null && x.Piece.Start <= fine && fine <= x.Piece.End)
            .OrderByDescending(x => x.Piece!.End - x.Piece.Start)
            .FirstOrDefault();
        if (fineRange.Piece is null) return null;

        var chosen = new List<DriverContractPiece> { fineRange.Piece };
        foreach (var range in ranges.Where(r => !ReferenceEquals(r, fineRange.Range)).OrderBy(r => r.Start ?? DateTime.MinValue))
        {
            if (Clip(range, start, end) is not { } piece) continue;
            foreach (var part in Subtract(piece, chosen))
                chosen.Add(part);
        }

        return [chosen[0], .. chosen.Skip(1).OrderBy(p => p.Start)];
    }

    private static bool Contains(CarRange r, DateTime t) => (r.Start is not { } s || t >= s) && (r.End is not { } e || t <= e);

    private static DriverContractPiece? Clip(CarRange r, DateTime start, DateTime end)
    {
        var s = r.Start is { } rs && rs > start ? rs : start;
        var e = r.End is { } re && re < end ? re : end;
        return e > s ? new DriverContractPiece(s, e) : null;
    }

    /// <summary>The parts of <paramref name="piece"/> not covered by any chosen piece (kept a minute apart from them).</summary>
    private static List<DriverContractPiece> Subtract(DriverContractPiece piece, IEnumerable<DriverContractPiece> chosen)
    {
        var parts = new List<DriverContractPiece> { piece };
        foreach (var c in chosen)
        {
            var next = new List<DriverContractPiece>();
            foreach (var p in parts)
            {
                if (p.End < c.Start || p.Start > c.End)
                {
                    next.Add(p);
                    continue;
                }
                if (p.Start < c.Start - Gap) next.Add(p with { End = c.Start - Gap });
                if (p.End > c.End + Gap) next.Add(p with { Start = c.End + Gap });
            }
            parts = next;
        }
        return parts.Where(p => p.End - p.Start >= Gap).ToList();
    }
}
