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

    // ---- FlexOffice / back office source ----
    private static string FlexKind(bool? isColmobil) => isColmobil switch
    {
        true => "FlexLease Colmobil",
        false => "ליסינג עסקי",
        null => "סוג לא ידוע",
    };
    public static string SourceFlexOffice(string subscription, bool? isColmobil) =>
        $"מקור: FlexOffice · מנוי {subscription} · {FlexKind(isColmobil)}";
    public static string SourceBackOffice(string reservation) => $"מקור: Back office · הזמנה {reservation}";
    public const string PickFlexSubscriptionTitle = "כמה מנויי FlexOffice פתוחים מתאימים לרכב — בחר את הנכון";
    public static string FlexSubscriptionChoice(string subscription, bool? isColmobil) => $"מנוי {subscription} · {FlexKind(isColmobil)}";

    /// <summary>Picker line for a subscription: what FinesDesk found by itself, else the open tab's id.</summary>
    public static string FlexSubscriptionChoice(Reports.Services.ChromeSync.FlexSubscriptionTab s) =>
        s.Summary ?? FlexSubscriptionChoice(Reports.Services.FlexOffice.CaseSource.ShortId(s), s.IsColmobil);

    // ---- Finding the subscription by the car and the fine's time ----
    public static string FlexLookupChoice(string customer, string start, string? end, bool isPrivate) =>
        $"{(string.IsNullOrWhiteSpace(customer) ? "לקוח לא ידוע" : customer)} · {start} – {end ?? "עדיין אצל הלקוח"}{(isPrivate ? " · לקוח פרטי (B2C)" : "")}";
    public const string PickFlexLookupTitle = "הרכב היה אצל יותר מלקוח אחד (או אצל לקוח פרטי) בזמן הדוח — בחר את המנוי הנכון";
    public const string FindingFlexSubscription = "מחפש את המנוי ב-FlexOffice לפי הרכב וזמן הדוח...";
    public static string FlexFoundByLookup(string subscription) => $"המנוי נמצא ב-FlexOffice לפי הרכב וזמן הדוח: {subscription}.";
    public const string NoFlexSubscriptionForFine =
        "לא נמצא מנוי FlexOffice שבו הרכב היה אצל לקוח בזמן הדוח. הדבק את קישור הלקוח מ-CRM.";
    public const string FlexSubscriptionHasNoCrmLink = "במנוי FlexOffice אין קישור ללקוח ב-CRM. הדבק את קישור הלקוח ידנית.";

    // ---- Driver refused (popup; the form stays as it is) ----
    public const string DriverNotCreatedTitle = "הנהג לא נוצר";
    public const string DriverRejectedOverlap = "ב-Betterway כבר קיים חוזה חופף לנהג ולרכב בתאריכים האלה. בדוק את התאריכים או את החוזה הקיים.";
    public static string DriverRejected(string betterwayMessage) => $"Betterway סירב ליצור את הנהג: {betterwayMessage}";
    public static string FineOutsideCarRanges(DateTime fine, string rangeLabel, string ranges) =>
        $"זמן הדוח ({fine:dd/MM/yyyy HH:mm}) לא נמצא בתוך אף {rangeLabel} של הרכב ב-Betterway ({ranges}), ולכן אי אפשר לפתוח עליו חוזה נהג. בדוק את התאריכים או את הרכב ב-Betterway.";

    /// <summary>The driver contract(s) created when the period had to be cut to the car's ranges (empty when it wasn't).</summary>
    public static string DriverContractPieces(Reports.Services.Drivers.DriverSubmissionResult r)
    {
        var first = r.ContractPieces[0];
        if (r.ExtraContracts.Count == 0)
            return $"החוזה ב-Betterway: {first}.";

        var extras = r.ExtraContracts.Select(c => !c.Created
            ? $"{c.Piece} לא נוצר, צור ידנית"
            : c.Upload switch
            {
                Reports.Services.BetterwayApi.BetterwayUploadStatus.Uploaded => $"{c.Piece} נוצר והחוזה הועלה",
                Reports.Services.BetterwayApi.BetterwayUploadStatus.AlreadyThere => $"{c.Piece} נוצר",
                Reports.Services.BetterwayApi.BetterwayUploadStatus.NoFile => $"{c.Piece} נוצר",
                _ => $"{c.Piece} נוצר, העלה את contract.pdf ידנית",
            });
        return $"התקופה פוצלה לפי טווחי הרכב: חוזה הדוח {first}; חוזים נוספים: {string.Join("; ", extras)}.";
    }

    public static string CarRangeUnavailable(string plate, int status) =>
        $"לא ניתן לבדוק את טווח התאריכים של הרכב {plate} ב-Betterway (HTTP {status}). נסה שוב.";

    // ---- After the case: driver ----
    public const string CheckingDriverInBetterway = "בודק אם הנהג כבר קיים ב-Betterway...";
    public static string DriverAlreadyInBetterway(string profiles) => $"הנהג כבר קיים ב-Betterway ({profiles}) — לא צריך ליצור נהג.";
    public const string DriverFormReady = "הנהג לא קיים ב-Betterway — טופס יצירת הנהג מוכן. בדוק את הפרטים ולחץ על יצירת נהג.";
    public const string DriverPrepFailed = "הקייס נוצר, אבל לא הצלחתי להכין את טופס הנהג. פתח אותו ידנית עם קישור הקייס.";
    public static string FlexOfficeApplied(string subscription, IReadOnlyList<string> filled) =>
        filled.Count == 0
            ? $"זוהה מנוי FlexOffice {subscription}. השדות כבר היו מלאים ולא שונו."
            : $"זוהה מנוי FlexOffice {subscription}. מולאו: {string.Join(", ", filled)}.";
    public const string FlexHeaderUnknown =
        "לא הצלחתי לקרוא את כותרת המנוי ב-FlexOffice, לכן סוג הליסינג לא מולא. בחר אותו ידנית.";
    public const string FlexTabsNotMatched =
        "פתוח מנוי FlexOffice של רכב אחר — לא נעשה בו שימוש.";
    public const string FlexOfficeDismissed = "הוסרו הפרטים שמולאו מ-FlexOffice.";
    public const string CheckingFlexPeriod = "בודק את תקופת החוזה ב-FlexOffice...";
    public const string FineOutsidePeriodTitle = "הדוח מחוץ לתקופת החוזה";
    public const string StillWithCustomer = "היום (הרכב עדיין אצל הלקוח)";
    public const string SendAnyway = "שלח בכל זאת";
    public static string FineOutsideContract(string fineTime, string start, string end) =>
        $"הדוח מתאריך {fineTime} מחוץ לתקופת החוזה {start} – {end}. לשלוח בכל זאת?";
    public const string FlexOfficeNotSignedIn =
        "אין חיבור ל-FlexOffice. פתח את FlexOffice ב-Chrome (מחובר), המתן כמה שניות ונסה שוב.";
    public const string FlexOfficeFailed = "לא הצלחתי לקרוא מ-FlexOffice — יש להשלים תאריכים וקבצים ידנית.";
    public static string FlexNoHandover(string plate) =>
        $"לא נמצאה מסירה של הרכב {plate} ב-FlexOffice — יש להשלים תאריכים וקבצים ידנית.";
    public static string FineOutsidePeriod(string fineTime) =>
        $"שים לב: הדוח ({fineTime}) מחוץ לתקופה שבה הרכב היה אצל הלקוח.";
    public static string FlexDriverPlanned(string start, string? end, bool carStillOut, bool planDownloads,
        bool hasContracts, bool hasPickup, bool hasReturn)
    {
        var parts = new List<string>
        {
            end is null ? $"FlexOffice: תקופה מ-{start}" :
            carStillOut ? $"FlexOffice: תקופה {start} – {end} (הרכב עדיין אצל הלקוח, סיום לפי המנוי)" :
                          $"FlexOffice: תקופה {start} – {end}"
        };
        if (planDownloads)
        {
            var files = new List<string>();
            if (hasContracts) files.Add("חוזה (לפי לוחית הרכב)");
            if (hasPickup) files.Add("טופס מסירה");
            if (hasReturn) files.Add("טופס החזרה");
            if (files.Count > 0) parts.Add($"ביצירת הנהג יורדו: {string.Join(", ", files)}");
            if (carStillOut) parts.Add("אין טופס החזרה (הרכב לא הוחזר)");
            else if (!hasReturn) parts.Add("לא נמצא טופס החזרה");
            if (!hasPickup) parts.Add("לא נמצא טופס מסירה");
            if (!hasContracts) parts.Add("אין חוזים במנוי");
        }
        return string.Join(" · ", parts) + ".";
    }
    public const string DownloadingFlexFiles = "מוריד קבצים מ-FlexOffice ובודק את החוזים...";
    public static string FlexDownloaded(IReadOnlyList<string> parts) => $"הורדו מ-FlexOffice: {string.Join(", ", parts)}.";
    public static string ContractFromFlex(string date, Reports.Services.FlexOffice.ContractMatch how) => how switch
    {
        Reports.Services.FlexOffice.ContractMatch.ByPlate => $"חוזה מ-{date} (כולל את לוחית הרכב)",
        _ => $"חוזה מ-{date} (ללא לוחית — לפי תאריך המסירה)",
    };
    public const string ContractUnconfirmedTitle = "החוזה לא אומת לפי לוחית";
    public static string ContractUnconfirmed(string fileName) =>
        $"אף חוזה במנוי לא כולל את לוחית הרכב. נבחר \"{fileName}\" — חוזה בלי לוחית, הקרוב ביותר לתאריך המסירה. בדוק אותו לפני שממשיכים.";
    public const string ContractNotFoundTitle = "לא נמצא חוזה לרכב";
    public static string ContractNotFoundForPlate(string plate) =>
        $"אף חוזה במנוי לא שייך לרכב {plate} (החוזים כוללים לוחיות של רכבים אחרים). אפשר להמשיך בלי חוזה ולהוסיף אותו ידנית.";
    public const string ContinueAnyway = "המשך";
    public const string ContinueWithoutContract = "המשך בלי חוזה";
    public const string FlexDownloadFailedTitle = "ההורדה מ-FlexOffice נכשלה";
    public const string FlexDownloadFailed = "לא הצלחתי להוריד את הקבצים מ-FlexOffice.";
    public const string ContinueWithoutFiles = "המשך בלי הקבצים";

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

    // ---- Betterway documents upload ----
    public const string UploadingToBetterway = "מעלה מסמכים ל-Betterway...";

    /// <summary>One line on what was uploaded to Betterway and what needs a manual upload.</summary>
    public static string BetterwayUpload(Reports.Services.BetterwayApi.BetterwayUploadResult r)
    {
        var uploaded = new List<string>();
        var notes = new List<string>();
        switch (r.License)
        {
            case Reports.Services.BetterwayApi.BetterwayUploadStatus.Uploaded: uploaded.Add($"רשיון ודרכון ({r.LicensePages} עמ')"); break;
            case Reports.Services.BetterwayApi.BetterwayUploadStatus.AlreadyThere: notes.Add("לנהג כבר יש רשיון ב-Betterway, לא הוחלף"); break;
            case Reports.Services.BetterwayApi.BetterwayUploadStatus.NotFound: notes.Add("הנהג לא נמצא ב-Betterway לצורך העלאה, העלה ידנית"); break;
            case Reports.Services.BetterwayApi.BetterwayUploadStatus.Failed: notes.Add("העלאת הרשיון ל-Betterway נכשלה, העלה ידנית"); break;
        }
        switch (r.Contract)
        {
            case Reports.Services.BetterwayApi.BetterwayUploadStatus.Uploaded: uploaded.Add($"חוזה ({r.ContractPages} עמ')"); break;
            case Reports.Services.BetterwayApi.BetterwayUploadStatus.AlreadyThere: notes.Add("לחוזה ב-Betterway כבר יש קובץ, לא הוחלף"); break;
            case Reports.Services.BetterwayApi.BetterwayUploadStatus.NotFound when r.License != Reports.Services.BetterwayApi.BetterwayUploadStatus.NotFound:
                notes.Add("לא נמצא חוזה לרכב ב-Betterway, העלה את contract.pdf ידנית"); break;
            case Reports.Services.BetterwayApi.BetterwayUploadStatus.Failed: notes.Add("העלאת החוזה ל-Betterway נכשלה, העלה את contract.pdf ידנית"); break;
        }

        var text = uploaded.Count > 0 ? $"הועלו ל-Betterway: {string.Join(", ", uploaded)}." : "";
        if (notes.Count > 0) text += (text.Length > 0 ? " " : "") + string.Join(". ", notes) + ".";
        return text;
    }
}
