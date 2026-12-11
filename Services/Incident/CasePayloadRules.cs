namespace Reports.Services.Incident;

/// <summary>Case fields that follow from other fields (shared by the case page and the automatic queue).</summary>
public static class CasePayloadRules
{
    private const string TelAvivCityId = "2be8fb17-f8aa-ed11-aad0-6045bd895af9";
    private const string OtherCityId = "4ce8fb17-f8aa-ed11-aad0-6045bd895af9";

    public static bool IsTelAviv(string? municipality) => (municipality ?? "").Contains("תל אביב");

    public static string CityId(string? municipality) => IsTelAviv(municipality) ? TelAvivCityId : OtherCityId;

    /// <summary>The leasing store for "colmobil" / "lease"; null for the brands themselves.</summary>
    public static int? Store(string? serviceType) => serviceType switch
    {
        "colmobil" => 962940000,
        "lease" => 962940002,
        _ => null,
    };
}
