namespace Reports.Services.Deposition;

public sealed record DepositionData
{
    public string? Brand                { get; init; }
    public string? Municipality         { get; init; }
    public string? ReportNumber         { get; init; }
    public string? ReportDate           { get; init; }
    public string? CompanyName          { get; init; }
    public string? CompanyId            { get; init; }
    public string? ReservationNumber    { get; init; }
    public string? ReservationStartDate { get; init; }
    public string? ReservationEndDate   { get; init; }
    public string? CarLicense           { get; init; }
    public string? AccountFullName      { get; init; }
    public string? DriverId             { get; init; }
    public string? Address              { get; init; }
}