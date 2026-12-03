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
            notifications.Success(successText, NotificationAction.OpenFolder(result.AccountFolder));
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
