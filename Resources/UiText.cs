namespace Reports.Resources;

/// <summary>
/// Every user-facing message in one place, in Hebrew.
/// (A plain static class rather than .resx: the app is Hebrew-only and SDK builds
/// don't regenerate .resx designer classes outside Visual Studio.)
/// </summary>
public static class UiText
{
    // ---- Generic ----
    public const string Loading = "טוען...";
    public const string MayTakeSeconds = "זה יכול לקחת עד כמה שניות...";
    public const string Cancelled = "הפעולה בוטלה.";
    public const string UnexpectedError = "אירעה שגיאה לא צפויה. הפרטים נשמרו בקובץ הלוג.";
    public const string NetworkError = "שגיאת תקשורת. בדוק את החיבור לאינטרנט ונסה שוב.";
    public const string FileInUse = "הקובץ פתוח בתוכנה אחרת. סגור אותו ונסה שוב.";
    public const string Details = "פרטים";
    public const string Close = "סגור";
    public const string Ok = "אישור";
    public const string Cancel = "ביטול";
    public const string Yes = "כן";
    public const string No = "לא";
    public const string OpenFile = "פתח קובץ";
    public const string OpenFolder = "פתח תיקייה";
    public const string Choose = "בחר";
    public const string FixFieldsFirst = "יש להשלים את השדות המסומנים לפני שממשיכים.";

    // ---- Validation ----
    public const string Required = "שדה חובה";
    public const string InvalidNumber = "יש להזין מספר תקין";
    public const string InvalidAmount = "יש להזין סכום תקין (לדוגמה 250 או 250.50)";
    public const string InvalidDate = "פורמט תאריך: dd/MM/yyyy HH:mm";
    public const string InvalidUrl = "יש להזין קישור CRM תקין";
    public const string InvalidEmail = "כתובת אימייל לא תקינה";

    // ---- Chrome sync ----
    public const string ChromeConnected = "מחובר ל-Chrome";
    public const string ChromeDisconnected = "לא מחובר ל-Chrome";
    public const string ChromePortInUse =
        "החיבור ל-Chrome תפוס — כנראה ש-FinesDesk כבר פתוח בחלון אחר. סגור את החלון הזה והשתמש בחלון הפתוח.";
    public const string ChromeNotConnectedHelp =
        "אין חיבור לתוסף ה-Chrome. ודא ש-Chrome פתוח עם התוסף ושלשונית ה-CRM מחוברת, ונסה שוב.";
    public const string NoCrmCookies =
        "לא נמצאו פרטי התחברות ל-CRM עבור הקישור. פתח את לשונית ה-CRM ב-Chrome ונסה שוב.";

    // ---- Drivers ----
    public static string DriverFoundIn(string profiles) => $"נמצא נהג קיים ב: {profiles}. הפרטים מולאו אוטומטית.";
    public const string PickDriverTitle = "נמצאו מספר נהגים — בחר אחד";
    public const string DriverPickCancelled = "לא נבחר נהג. אפשר להמשיך ולמלא את הפרטים ידנית.";

    // ---- Per page ----
    public const string FetchingCase = "מאחזר את פרטי הקייס...";
    public const string FetchingDriver = "מאחזר את פרטי הנהג...";
    public const string FetchingReport = "מאחזר את פרטי הדוח...";
    public const string FetchingAgreement = "מאחזר את פרטי החוזה...";
    public const string CreatingCase = "יוצר קייס...";
    public const string CreatingDriver = "יוצר נהג...";
    public const string CreatingAgreement = "יוצר הסכם...";
    public const string CreatingDeposition = "יוצר תצהיר...";
    public const string CreatingSignature = "יוצר טופס חתימה...";
    public const string CreatingEmail = "יוצר טיוטת מייל...";

    public const string FetchFailed = "אחזור הנתונים נכשל.";
    public const string SubmitFailed = "השליחה נכשלה.";

    public const string CaseCreated = "הקייס נוצר בהצלחה.";
    public const string DriverCreated = "הנהג נוצר בהצלחה.";
    public const string AgreementCreated = "ההסכם נוצר בהצלחה.";
    public const string DepositionCreated = "התצהיר נוצר בהצלחה.";
    public const string SignatureCreated = "טופס החתימה נוצר ונפתח.";
    public const string EmailDraftOpened = "טיוטת המייל נפתחה ב-Outlook.";
    public const string TemplateMissing = "תבנית המסמך לא נמצאה בהתקנה. פנה לתמיכה.";
    public static string CloseFileAndRetry(string fileName) => $"הקובץ \"{fileName}\" פתוח. סגור אותו ונסה שוב.";

    public const string ReasonNotMatchedTitle = "סיבת הדוח לא זוהתה — בחר את הסיבה המתאימה";
    public const string SearchFullReasonList = "חיפוש ברשימה המלאה…";
    public const string SendWithoutReason = "שלח ללא סיבה";
    public const string UnknownServiceType =
        "סוג השירות לא מוכר, ולכן שם החברה וח.פ. יישארו ריקים בתצהיר. להמשיך?";
    public const string UnknownServiceTypeTitle = "סוג שירות לא מוכר";

    public static string CopiedToClipboard(string what) => $"{what} הועתקה ללוח. אפשר להדביק.";
    public const string CopyFailed = "ההעתקה ללוח נכשלה.";
    public const string CaseUrlRequired = "יש להזין קישור לקייס ב-CRM כדי להשתמש בכפתור זה.";
    // ---- Contract pages for Betterway ----
    public const string ContractAppendixNotFoundTitle = "לא נמצא נספח א' בחוזה";
    public static string ContractAppendixNotFound(string fileName, int pageCount) =>
        $"לא הצלחתי למצוא את נספח א' בחוזה \"{fileName}\" ({pageCount} עמודים). החוזה נפתח לעיונך.{Environment.NewLine}" +
        "הזן את העמודים לשליחה ל-Betterway, למשל: 1, 15-16";
    public const string UseThesePages = "השתמש בעמודים";

    // ---- Company registry ----
    public static string CompanyAddressFilled(string address) => $"הכתובת מולאה מרשם החברות: {address}.";
    public const string CompanyNotInRegistry = "החברה לא נמצאה ברשם החברות — יש להשלים כתובת ידנית.";
    public const string CompanyLookupFailed = "לא ניתן היה לבדוק ברשם החברות כרגע — יש להשלים כתובת ידנית.";

    // ---- Pasted images ----
    public const string NoImageOnClipboard = "אין תמונה בלוח. צלם עם Win+Shift+S ונסה שוב.";
    public static string ImageSaved(string fileName) => $"צילום המסך נשמר בהורדות: {fileName}";
    public const string ImageSaveFailed = "שמירת צילום המסך נכשלה.";
    public static string MergedParts(string parts) => $"ב-contract.pdf: {parts}.";
    public const string ContractNotMerged =
        "שים לב: החוזה לא צורף ל-contract.pdf — הוסף אותו ידנית מתיקיית הלקוח.";
    public static string ContractPagesUsed(string pages, bool appendixFound) =>
        appendixFound ? $"מהחוזה נלקחו עמודים {pages} (עמוד ראשון + נספח א')." : $"מהחוזה נלקחו העמודים שבחרת: {pages}.";

    public const string InvalidPrice = "סכום הדוח בקייס לא תקין.";
}
