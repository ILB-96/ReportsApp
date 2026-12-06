using Reports.Resources;
using Reports.Services.UI;

namespace Reports.Services.Drivers;

/// <summary>Turns the raw Betterway response into a Hebrew result for the user.</summary>
public static class DriverResultMessages
{
    public static bool IsSuccess(DriverSubmissionResult result) =>
        !result.ResponseBody.Contains("לא נמצא") && !result.ResponseBody.Contains("קיים");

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

            if (result.ContractMissing || result.BetterwayUpload?.HasProblem == true)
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
