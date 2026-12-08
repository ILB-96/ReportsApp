using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using FuzzySharp;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.FlexOffice;
using Reports.ViewModels;

namespace Reports.Tabs.CreateIncident;

public sealed class CreateIncidentView : FormViewModelBase
{
    private string _url = string.Empty;
    private string _data = string.Empty;
    private string _reportAddress = string.Empty;
    private string _reportNumber = string.Empty;
    private string _reportReason = string.Empty;
    private string _reportCost = string.Empty;
    private string _municipality = string.Empty;
    private string _description = string.Empty;
    private string _carLicense = string.Empty;
    private string _vehicleId = string.Empty;
    private string _reservationNumber = string.Empty;
    private string _executionDate = string.Empty;
    private string _accountId = string.Empty;
    private string _serviceType = string.Empty;
    private string _customerName = string.Empty;

    public CreateIncidentView() : base(2)
    {
        // The CRM link may be left empty: FinesDesk then finds the customer in FlexOffice by the car and the fine's time.
        Rule(0, nameof(Url), () => string.IsNullOrWhiteSpace(Url) ? null : CheckUrl(Url));
        Rule(0, nameof(Data), () => Required(Data));
        Rule(1, nameof(AccountId), () => Required(AccountId));
        Rule(1, nameof(ReportNumber), () => Required(ReportNumber));
        Rule(1, nameof(CarLicense), () => Required(CarLicense));
        Rule(1, nameof(ReportCost), () => CheckWholeNumber(ReportCost));
    }

    public string Url { get => _url; set => SetField(ref _url, value ?? string.Empty); }
    public string Data { get => _data; set => SetField(ref _data, value ?? string.Empty); }
    public string CarLicense { get => _carLicense; set => SetField(ref _carLicense, value ?? string.Empty); }
    public string VehicleId { get => _vehicleId; set => SetField(ref _vehicleId, value ?? string.Empty); }
    public string ReservationNumber
    {
        get => _reservationNumber;
        set
        {
            if (SetField(ref _reservationNumber, value ?? string.Empty))
                OnReservationNumberChanged();
        }
    }
    public string ReportAddress { get => _reportAddress; set => SetField(ref _reportAddress, value ?? string.Empty); }
    public string ReportNumber { get => _reportNumber; set => SetField(ref _reportNumber, value ?? string.Empty); }
    public string ReportReason { get => _reportReason; set => SetField(ref _reportReason, value ?? string.Empty); }

    /// <summary>Text so bad input gets a message instead of a silent red border; whole shekels.</summary>
    public string ReportCost { get => _reportCost; set => SetField(ref _reportCost, value ?? string.Empty); }

    public string Description { get => _description; set => SetField(ref _description, value ?? string.Empty); }
    public string ExecutionDate { get => _executionDate; set => SetField(ref _executionDate, value ?? string.Empty); }
    public string AccountId { get => _accountId; set => SetField(ref _accountId, value ?? string.Empty); }
    public string ServiceType { get => _serviceType; set => SetField(ref _serviceType, value ?? string.Empty); }

    /// <summary>The chosen CRM account's name: shown for review only, never sent.</summary>
    public string CustomerName
    {
        get => _customerName;
        set
        {
            if (!SetField(ref _customerName, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(CustomerText));
            OnPropertyChanged(nameof(CustomerVisibility));
        }
    }

    private string _transferText = string.Empty;

    /// <summary>Set while this case is part of a Betterway transfer: which fine, and its place in the queue.</summary>
    public string TransferText
    {
        get => _transferText;
        set
        {
            if (!SetField(ref _transferText, value ?? string.Empty)) return;
            OnPropertyChanged(nameof(TransferVisibility));
        }
    }

    public Visibility TransferVisibility => TransferText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string CustomerText => $"לקוח: {CustomerName}";
    public Visibility CustomerVisibility => CustomerName.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string Municipality
    {
        get => _municipality;
        set
        {
            if (SetField(ref _municipality, value ?? string.Empty))
                OnPropertyChanged(nameof(ReportReasonNames));   // refresh the combo's list
        }
    }

    private bool IsTelAviv => Municipality.Contains("תל אביב");

    public IEnumerable<string> ReportReasonNames =>
        (IsTelAviv ? TelAvivReportReasonByName : OthersReportReasonByName2).Keys.Where(k => k.Length > 0);

    public sealed class IncidentRequestData
    {
        public required string Url { get; init; }
        public required string Data { get; init; }
    }

    public IncidentRequestData ToDraftRequest() => new() { Url = Url.Trim(), Data = Data.Trim() };

    /// <summary>For the final send: the link the data was fetched from, not the current link field.</summary>
    public IncidentRequestData ToSubmitRequest() => new() { Url = UrlForSubmit(Url), Data = Data.Trim() };

    // ---- Source: FlexOffice or back office ----
    private CaseSource _source = CaseSource.None;
    private string? _flexDescription;   // what FlexOffice put in, so it can be taken back out
    private string? _flexServiceType;

    public CaseSource Source
    {
        get => _source;
        private set
        {
            if (!SetField(ref _source, value)) return;
            OnPropertyChanged(nameof(SourceText));
            OnPropertyChanged(nameof(SourceVisibility));
            OnPropertyChanged(nameof(DismissFlexVisibility));
        }
    }

    public string SourceText => Source switch
    {
        { Kind: CaseSourceKind.FlexOffice, Subscription: { } s } => UiText.SourceFlexOffice(CaseSource.ShortId(s), s.IsColmobil),
        { Kind: CaseSourceKind.BackOffice, ReservationNumber: { } r } => UiText.SourceBackOffice(r),
        _ => string.Empty,
    };

    public Visibility SourceVisibility => Source.Kind == CaseSourceKind.None ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DismissFlexVisibility => Source.Kind == CaseSourceKind.FlexOffice ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Fills the description (subscription id) and leasing type from the subscription — only empty fields.</summary>
    /// <returns>The Hebrew names of the fields that were filled.</returns>
    public IReadOnlyList<string> ApplyFlexOffice(FlexSubscriptionTab subscription)
    {
        Source = CaseSource.FlexOffice(subscription);
        var filled = new List<string>();

        if (string.IsNullOrWhiteSpace(Description))
        {
            Description = _flexDescription = subscription.SubscriptionId;
            filled.Add("תיאור");
        }

        if (string.IsNullOrWhiteSpace(ServiceType) && subscription.IsColmobil is bool colmobil)
        {
            ServiceType = _flexServiceType = colmobil ? "colmobil" : "lease";
            filled.Add("ליסינג");
        }

        return filled;
    }

    /// <summary>Takes back what FlexOffice filled (unless the user changed it since) and switches the source.</summary>
    public void DropFlexOffice(CaseSource? replaceWith = null)
    {
        if (_flexDescription is not null && Description == _flexDescription) Description = string.Empty;
        if (_flexServiceType is not null && ServiceType == _flexServiceType) ServiceType = string.Empty;
        _flexDescription = _flexServiceType = null;
        Source = replaceWith ?? CaseSource.None;
    }

    // A reservation number means a back-office case: FlexOffice data must not stay on it.
    private void OnReservationNumberChanged()
    {
        var reservation = _reservationNumber.Trim();
        if (reservation.Length > 0)
        {
            if (Source.Kind == CaseSourceKind.FlexOffice) DropFlexOffice(CaseSource.BackOffice(reservation));
            else Source = CaseSource.BackOffice(reservation);
        }
        else if (Source.Kind == CaseSourceKind.BackOffice)
        {
            Source = CaseSource.None;
        }
    }

    public void FillFromDraft(ParkingFinePayload draft)
    {
        AccountId = draft.AccountId ?? string.Empty;
        ExecutionDate = draft.ExecutionDate;
        CarLicense = draft.VehiclePlateNumber;
        VehicleId = draft.VehicleId ?? string.Empty;
        ReportNumber = draft.ReportNumber;
        ReportAddress = draft.ReportAddress;
        Municipality = draft.Municipality;
        ReportReason = draft.ReportReason ?? string.Empty;
        ReportCost = draft.ReportCost == 0 ? string.Empty : draft.ReportCost.ToString(CultureInfo.InvariantCulture);
        Description = draft.Description ?? string.Empty;
    }

    /// <param name="reasonId">Already resolved (and possibly confirmed empty) by the page.</param>
    public ParkingFinePayload ToSubmission(string? reasonId)
    {
        var cityId = IsTelAviv ? "2be8fb17-f8aa-ed11-aad0-6045bd895af9" : "4ce8fb17-f8aa-ed11-aad0-6045bd895af9";
        int? store = ServiceType switch
        {
            "colmobil" => 962940000,
            "lease" => 962940002,
            _ => null
        };

        return new ParkingFinePayload
        (
            ExecutionDate: ExecutionDate,
            VehiclePlateNumber: CarLicense.Trim(),
            ReservationNumber: ReservationNumber.Trim(),
            VehicleId: VehicleId.Trim(),
            ReportNumber: ReportNumber.Trim(),
            ReportAddress: ReportAddress,
            Municipality: Municipality,
            ReportReason: reasonId,
            ReportCost: int.TryParse(ReportCost.Trim().Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cost) ? cost : 0,
            AccountId: AccountId.Trim(),
            Description: Description,
            CityId: cityId,
            Store: store,
            ServiceType: ServiceType
        );
    }

    /// <summary>Clears every field to "" (never null) and returns to step 1.</summary>
    public void Clear()
    {
        Url = Data = ReportAddress = ReportNumber = ReportReason = ReportCost = Municipality = Description =
            CarLicense = VehicleId = ReservationNumber = ExecutionDate = AccountId = ServiceType = CustomerName = string.Empty;
        _flexDescription = _flexServiceType = null;
        Source = CaseSource.None;
        ClearErrors();
        ForgetFetch();
        ShowInput();
    }

    private const int MinScore = 65;
    private const int AmbiguityGap = 3;

    private static int Score(string a, string b) =>
        (Fuzz.TokenSortRatio(a, b) + Fuzz.TokenSetRatio(a, b)) / 2;

    /// <summary>Best matching reason id, or null when nothing matches confidently.</summary>
    public string? ResolveReportReasonId()
    {
        var dict = IsTelAviv ? TelAvivReportReasonByName : OthersReportReasonByName2;
        // Picked from the list (or from the suggestions dialog): use it as is.
        if (dict.TryGetValue(ReportReason?.Trim() ?? string.Empty, out var exactId) && exactId is not null)
            return exactId;

        var typed = NormalizeReason(ReportReason);
        if (typed.Length == 0) return null;

        var ranked = dict.Keys
            .Where(k => k.Length > 0)
            .Select(k => (Key: k, Score: Score(typed, NormalizeReason(k))))
            .OrderByDescending(x => x.Score)
            .ToList();

        if (ranked.Count == 0 || ranked[0].Score < MinScore) return null;

        var best = ranked[0];
        var bestId = dict[best.Key];

        var rival = ranked.Skip(1).FirstOrDefault(r => dict[r.Key] != bestId);
        if (rival.Key is not null && best.Score - rival.Score < AmbiguityGap) return null;

        ReportReason = best.Key;
        return bestId;
    }

    /// <summary>
    /// The reasons closest to the typed/fetched reason, best first, one name per reason id —
    /// offered when <see cref="ResolveReportReasonId"/> can't decide on its own.
    /// </summary>
    public IReadOnlyList<string> RankReasonCandidates(int count = 5)
    {
        var dict = IsTelAviv ? TelAvivReportReasonByName : OthersReportReasonByName2;
        var typed = NormalizeReason(ReportReason);
        if (typed.Length == 0) return [];

        return dict
            .Where(kv => kv.Key.Length > 0 && kv.Value is not null)
            .Select(kv => (kv.Key, Id: kv.Value!, Score: Score(typed, NormalizeReason(kv.Key))))
            .OrderByDescending(x => x.Score)
            .DistinctBy(x => x.Id)
            .Take(count)
            .Select(x => x.Key)
            .ToList();
    }

    private static string NormalizeReason(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = s.Trim()
            .Replace('״', '"')
            .Replace('׳', '\'');
        s = Regex.Replace(s, @"^[א-ת]\.\s*", "");        // leading "א. "
        s = Regex.Replace(s, @"\(א\)\s*$", "");           // trailing "(א)"
        s = Regex.Replace(s, @"[^\p{L}\p{N}\s]", " ");    // punctuation, slashes, quotes → space
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    
    
    private static readonly Dictionary<string, string?> TelAvivReportReasonByName = new(StringComparer.Ordinal)
    {
        [""] = null,
        ["א. השתמשת שלא כדין בנתיב נסיעה אשר יועד וסומן בתמרור כנתיב תחבורה ציבורית"] = "94d99b28-ddd0-ea11-a812-000d3aafe1cf",
        ["החנית את רכבך במקום שהחניה בו נאסרה והאיסור מסומן בתמרור"] = "2be2af5f-ddd0-ea11-a812-000d3aafe1cf",
        ["במקום שהחניה בו נאסרה"] = "2be2af5f-ddd0-ea11-a812-000d3aafe1cf",
        ["הכנסה, נהיגה, השארה של רכב בגן ללא היתר מראש העיריה"] = "4745a881-5908-ee11-8f6e-000d3aad35f2",
        ["העמדת את הרכב במקום חניה לרכב מורשה"] = "139f3535-ddd0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את הרכב במקום המתיר חניה לכלי רכב מסוימים ובשעות מסוימות"] = "5e67b041-ddd0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את הרכב במקום חניה המיועד לרכב של נכה"] = "3633da7d-ddd0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את הרכב בנתיב שיועד לתחבורה ציבורית ובתחום תחנת אוטובוסים"] = "0b01b44d-ddd0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את הרכב מבלי ששילמת אגרת חניה"] = "585d20a2-ded0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את רכבך במקום חניה והוא אינו שייך לסוג הרכב שחנייתו שם הותרה"] = "25c0e06b-ddd0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את רכבך בתחום שנים עשר מטר מהצומת"] = "ef1c5646-ded0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את רכבך הנ\"ל לצד רכב אחר שעמד לצד הדרך (חניה כפולה)"] = "c0db2534-ded0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את רכבך הנ\"ל תוך הפרעה או עיכוב התנועה"] = "f6299609-ded0-ea11-a812-000d3aafe1cf",
        ["באופן שיש בו כדי להפריע"] = "f6299609-ded0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את רכבך/ חלק מרכבך על המדרכה"] = "efbea515-ded0-ea11-a812-000d3aafe1cf",
        ["העמדת/ החנית את רכבך/חלק מרכבך על המדרכה- 2 גלגלים"] = "78cfbe21-ded0-ea11-a812-000d3aafe1cf",
        ["העמדת/החנית את הרכב באופן העלול להפריע או לעכב את התנועה"] = "98ae6df4-f1b1-ed11-9885-6045bd8c9d7a",
        ["העמדת/החנית את הרכב במקום בו החניה אסורה על פי תמרור אין עצירה"] = "80ae6df4-f1b1-ed11-9885-6045bd8c9d7a",
        ["העמדת/החנית את הרכב במקום בו החניה אסורה על פי תמרור אין עצירה פרט לפריקה וטעינה מיידית ובלתי פוסקת"] = "94ae6df4-f1b1-ed11-9885-6045bd8c9d7a",
        ["העמדת/החנית את הרכב במקום חניה מוסדר והשתמשת באמצעי תשלום שלא בהתאם להוראות החניה"] = "697b3b5a-3b60-ee11-8df0-0022487fe0e0",
        ["העמדת/החנית את הרכב במקום חניה מוסדר מבלי ששילמת אגרת הסדר חניה באמצעי תשלום שנקבע בחוק העזר"] = "fa947315-df9f-ed11-aad1-0022487fee57",
    };
    private static readonly Dictionary<string, string?> OthersReportReasonByName2 = new(StringComparer.Ordinal)
    {
        [""] = null,
        ["אנא בחר סיבה אחרת"] = "65306c08-7325-ee11-9cbc-6045bd895bb0",
        ["בלימת פתע"] = "d73e8641-1905-ee11-8f6e-6045bd895e74",
        ["החנית את רכבך במקום שהחניה בו נאסרה והאיסור מסומן בתמרור(א)"] = "90a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["במקום שהחניה בו נאסרה"] = "90a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת את הרכב במקום חניה לרכב מורשה(א)"] = "92a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את הרכב במקום בו החניה אסורה על פי תמרור אין עצירה(א)"] = "94a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את הרכב במקום המתיר חניה לכלי רכב מסוימים ובשעות מסוימות(א)"] = "96a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את הרכב במקום חניה המיועד לרכב של נכה(א)"] = "98a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את הרכב בנתיב שיועד לתחבורה ציבורית ובתחום תחנת אוטובוסים(א)"] = "9aa94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/החנית את רכבך הנ״ל בתחום תחנת אוטובוסים ו/או נתיב תחבורה ציבורית לפי סעיף 72 (א) (12) לתקנות ה תעבורה"] = "9aa94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את הרכב מבלי ששילמת אגרת חניה(א)"] = "9ca94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["חניה ללא תשלום אגרת חניה"] = "9ca94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["במקום חניה מסודר החנית את רכבך בלי ששלמת אגרת הסדר חניה"] = "9ca94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["מבלי ששולמה אגרת החניה במקום חניה מוסדר כאמור בחוק העזר."] = "9ca94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את רכבך במקום חניה והוא אינו שייך לסוג הרכב שחנייתו שם הותרה(א)"] = "9ea94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את רכבך בתחום שנים עשר מטר מהצומת(א)"] = "a0a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את רכבך הנ\"ל לצד רכב אחר שעמד לצד הדרך (חניה כפולה)(א)"] = "a2a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את רכבך הנ\"ל תוך הפרעה או עיכוב התנועה(א)"] = "a4a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["באופן שיש בו כדי להפריע"] = "a4a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את רכבך/ חלק מרכבך על המדרכה(א)"] = "a6a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/ החנית את רכבך/חלק מרכבך על המדרכה- 2 גלגלים(א)"] = "a8a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["החנית את רכבך עם 2 גלגלים בלבד על המדרכה"] = "a8a94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/החנית את הרכב במקום חניה מוסדר מבלי ששילמת אגרת הסדר חניה באמצעי תשלום שנקבע בחוק העזר(א)"] = "aaa94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["העמדת/החנית את רכבך הנ\"ל במקום חניה שלא בתוך אחד השטחים המסומנים בקווי צבע, או באופן אחר. בניגוד לסעיף 7(א) בחוק העזר"] = "ccaa3cf1-4f73-ef11-a670-000d3a4cdf46",
        ["העמיד/החנה/עצר/ השאיר רכב במקום הגורם הפרעה/עיכוב התנועה"] = "429dcae7-e773-ee11-8179-6045bd895a41",
        ["השלכת פסולת ברשות רבים/יחיד"] = "fba75caf-b90d-ee11-8f6d-0022487fe31a",
        ["חניה באדום לבן(א)"] = "aca94c7c-1cab-ed11-aad0-6045bd8c985b",
        ["חניה בשטח של גן ציבורי/ שפת הים"] = "34ee6c9e-3213-ee11-8f6d-6045bd895a41",
        ["חניה כפולה"] = "bdd2ed97-69f5-ed11-8849-6045bd895a41",
        ["מהירות מ 31 עד 40 קמ\"ש מעל, דרך בין עירונית"] = "e060d880-9cd6-f011-8544-7c1e5229d764",
    };
}
