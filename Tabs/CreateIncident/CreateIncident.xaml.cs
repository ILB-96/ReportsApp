using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.FlexOffice;
using Reports.Services.Incident;
using Reports.Services.UI;

namespace Reports.Tabs.CreateIncident;

public partial class CreateIncident : Page
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly IIncidentDraftService _incidentDraftService;
    private readonly IIncidentSubmissionService _incidentSubmissionService;
    private readonly INotificationService _notifications;
    private readonly ICaseSourceResolver _sourceResolver;
    private readonly IFlexOfficeClient _flexOffice;

    public ChromeSyncStore SyncStore { get; }
    public IReadOnlyList<string> ServiceTypes { get; }
    public CreateIncidentView View { get; } = new();

    public CreateIncident(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        IIncidentDraftService incidentDraftService,
        IIncidentSubmissionService incidentSubmissionService,
        INotificationService notifications,
        ICaseSourceResolver sourceResolver,
        IFlexOfficeClient flexOffice)
    {
        InitializeComponent();

        _incidentDraftService = incidentDraftService;
        _incidentSubmissionService = incidentSubmissionService;
        _notifications = notifications;
        _sourceResolver = sourceResolver;
        _flexOffice = flexOffice;
        ServiceTypes = brandResolver.ServiceTypes;
        _brandResolver = brandResolver;
        SyncStore = syncStore;

        DataContext = this;
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, 0)) return;

        try
        {
            using var scope = Loading.BeginScope(UiText.FetchingCase, UiText.MayTakeSeconds, cancelable: true);
            var ct = scope.Token;

            var request = View.ToDraftRequest();
            var draft = await _incidentDraftService.LoadDraftAsync(request, ct);
            ct.ThrowIfCancellationRequested();

            if (draft is null)
                throw new UserFacingException("לא נמצאו פרטי דוח בטקסט שהודבק. בדוק את הטקסט ונסה שוב.");

            View.DropFlexOffice();   // nothing from a previous case's subscription may carry over
            View.FillFromDraft(draft);
            View.RememberFetch(request.Url, _brandResolver.ServiceTypeFromUrl(request.Url));
            await ApplySourceAsync();
            GoTo(1);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.FetchFailed);
        }
    }

    /// <summary>FlexOffice or back office? Fills the subscription fields when it's a FlexOffice case.</summary>
    private async Task ApplySourceAsync()
    {
        var decision = _sourceResolver.Resolve(View.ReservationNumber, View.CarLicense);
        var subscription = decision.Source.Subscription;

        if (decision.Candidates.Count > 1)
        {
            var labels = decision.Candidates
                .Select(s => UiText.FlexSubscriptionChoice(CaseSource.ShortId(s), s.IsColmobil))
                .ToList();
            var picked = await _notifications.PickAsync(UiText.PickFlexSubscriptionTitle, labels);
            subscription = picked is int i ? decision.Candidates[i] : null;
        }

        if (subscription is not null)
        {
            var filled = View.ApplyFlexOffice(subscription);
            _notifications.Info(UiText.FlexOfficeApplied(CaseSource.ShortId(subscription), filled));
            if (subscription.IsColmobil is null)
                _notifications.Info(UiText.FlexHeaderUnknown);
        }
        else if (decision.Source.Kind == CaseSourceKind.None && decision.UnmatchedFlexTabs > 0)
        {
            _notifications.Info(UiText.FlexTabsNotMatched);
        }
    }

    /// <summary>
    /// For a FlexOffice case: warns (and lets the user still send) when the fine's date is outside the
    /// period the car was with the customer. A FlexOffice problem never blocks sending.
    /// </summary>
    private async Task<bool> ConfirmFineInFlexPeriodAsync()
    {
        if (View.Source is not { Kind: CaseSourceKind.FlexOffice, Subscription: { } subscription }) return true;
        if (!DateTime.TryParse(View.ExecutionDate, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var utc))
            return true;

        var fineTime = FlexOfficeRules.UtcToIsrael(utc);
        VehiclePeriod? period;
        try
        {
            using (Loading.BeginScope(UiText.CheckingFlexPeriod, UiText.MayTakeSeconds))
            {
                var audit = await _flexOffice.GetAuditAsync(subscription.SubscriptionId);
                period = FlexOfficeRules.PeriodFor(View.CarLicense, audit, fineTime);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(ex, "FlexOffice period check");
            return true;
        }

        if (period is null || period.Contains(fineTime)) return true;

        var end = period.End is { } e ? FlexOfficeRules.FormatForForm(e) : UiText.StillWithCustomer;
        return await _notifications.ConfirmAsync(UiText.FineOutsidePeriodTitle,
            UiText.FineOutsideContract(FlexOfficeRules.FormatForForm(fineTime), FlexOfficeRules.FormatForForm(period.Start), end),
            UiText.SendAnyway, UiText.Cancel);
    }

    private void DismissFlexOffice_Click(object sender, RoutedEventArgs e)
    {
        View.DropFlexOffice();
        _notifications.Info(UiText.FlexOfficeDismissed);
    }

    private async void SendFinal_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, 1)) return;

        // Never send a case without a reason silently.
        var reasonId = View.ResolveReportReasonId();
        if (reasonId is null)
        {
            // Offer the closest reasons instead of making the user scroll the whole list.
            var candidates = View.RankReasonCandidates();
            var items = candidates.Concat([UiText.SearchFullReasonList, UiText.SendWithoutReason]).ToList();
            var picked = await _notifications.PickAsync(UiText.ReasonNotMatchedTitle, items);
            if (picked is not int index) return;

            if (index < candidates.Count)
            {
                View.ReportReason = candidates[index];
                reasonId = View.ResolveReportReasonId();
            }
            else if (index == candidates.Count)
            {
                ReasonBox.OpenList();
                return;
            }
            // else: send without a reason, as the user chose.
        }

        if (!await ConfirmFineInFlexPeriodAsync()) return;

        try
        {
            using (Loading.BeginScope(UiText.CreatingCase, UiText.MayTakeSeconds))
            {
                await _incidentSubmissionService.SubmitAsync(View.ToSubmission(reasonId), View.ToSubmitRequest());
            }

            View.Clear();
            FocusHelper.FocusFirstInputLater(this);
            _notifications.Success(UiText.CaseCreated);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.SubmitFailed);
        }
    }

    private void PreviousPage_Click(object sender, RoutedEventArgs e) => GoTo(0);

    private void GoTo(int step)
    {
        View.GoToStep(step);
        FocusHelper.FocusFirstInputLater(this);
    }
}
