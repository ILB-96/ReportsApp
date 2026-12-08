using Reports.Resources;
using Reports.Services.UI;

namespace Reports.Services.Drivers;

/// <summary>Turns the raw Betterway response into a Hebrew result for the user.</summary>
public static class DriverResultMessages
{
    public static bool IsSuccess(DriverSubmissionResult result) => IsImportSuccess(result.ResponseBody);

    /// <summary>
    /// Betterway's Import answers <c>{"Success":false,"Message":"…"}</c> when it refuses (overlapping contract,
    /// dates outside the car's contract, …). An empty body means nothing was sent (reservation only).
    /// </summary>
    public static bool IsImportSuccess(string responseBody)
    {
        if (TryReadImportResponse(responseBody, out var success, out _) && success is { } ok) return ok;
        return !responseBody.Contains("לא נמצא") && !responseBody.Contains("קיים");
    }

    /// <summary>Betterway's own reason for refusing, in Hebrew, for the popup.</summary>
    public static string RejectionMessage(DriverSubmissionResult result)
    {
        TryReadImportResponse(result.ResponseBody, out _, out var message);
        if (result.ResponseBody.Contains("קיים חוזה חופף")) return UiText.DriverRejectedOverlap;
        return string.IsNullOrWhiteSpace(message) ? UiText.DriverRejected(result.ResponseBody) : UiText.DriverRejected(message);
    }

    private static bool TryReadImportResponse(string body, out bool? success, out string? message)
    {
        success = null;
        message = null;
        if (string.IsNullOrWhiteSpace(body)) return false;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return false;
            foreach (var p in json.RootElement.EnumerateObject())
            {
                if (p.NameEquals("Success") || p.NameEquals("success"))
                    success = p.Value.ValueKind switch
                    {
                        System.Text.Json.JsonValueKind.True => true,
                        System.Text.Json.JsonValueKind.False => false,
                        _ => null,
                    };
                else if ((p.NameEquals("Message") || p.NameEquals("message")) && p.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                    message = p.Value.GetString();
            }
            return true;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    public static void Report(INotificationService notifications, DriverSubmissionResult result, string successText)
    {
        if (IsSuccess(result))
        {
            var successMessage = successText;
            if (!string.IsNullOrEmpty(result.ContractPages))
                successMessage += " " + UiText.ContractPagesUsed(result.ContractPages, result.ContractAppendixFound);
            if (result.MergedParts.Count > 0)
                successMessage += " " + UiText.MergedParts(string.Join(", ", result.MergedParts));
            if (result.BetterwayUpload is { } upload && UiText.BetterwayUpload(upload) is { Length: > 0 } uploadText)
                successMessage += " " + uploadText;
            if (result.ContractPieces.Count > 0 && UiText.DriverContractPieces(result) is { Length: > 0 } piecesText)
                successMessage += " " + piecesText;

            var extraProblem = result.ExtraContracts.Any(c => !c.Created ||
                c.Upload is Reports.Services.BetterwayApi.BetterwayUploadStatus.Failed or Reports.Services.BetterwayApi.BetterwayUploadStatus.NotFound);
            if (result.ContractMissing || result.BetterwayUpload?.HasProblem == true || extraProblem)
            {
                // The driver was created, but the file the user sends on is incomplete — make that loud.
                notifications.Warning(result.ContractMissing ? $"{successMessage} {UiText.ContractNotMerged}" : successMessage);
                return;
            }

            notifications.Success(successMessage, NotificationAction.OpenFolder(result.AccountFolder));
            return;
        }

        var message = result.ResponseBody.Contains("קיים")
            ? "הנהג כבר קיים ב-Betterway — לא נוצר נהג חדש."
            : "Betterway לא מצא את הנהג או הרכב — הנהג לא נוצר.";

        AppLog.Info($"Driver submission rejected: {result.ResponseBody}");
        notifications.Warning(message, result.ResponseBody);
    }

    public static string FixFields => UiText.FixFieldsFirst;
}
