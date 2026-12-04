using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Incident;
using Reports.Services.UI;

namespace Reports.Tabs.CreateIncident;

public partial class CreateIncident : Page
{
    private readonly ICrmBrandResolver _brandResolver;
    private readonly IIncidentDraftService _incidentDraftService;
    private readonly IIncidentSubmissionService _incidentSubmissionService;
    private readonly INotificationService _notifications;

    public ChromeSyncStore SyncStore { get; }
    public IReadOnlyList<string> ServiceTypes { get; }
    public CreateIncidentView View { get; } = new();

    public CreateIncident(
        ChromeSyncStore syncStore,
        ICrmBrandResolver brandResolver,
        IIncidentDraftService incidentDraftService,
        IIncidentSubmissionService incidentSubmissionService,
        INotificationService notifications)
    {
        InitializeComponent();

        _incidentDraftService = incidentDraftService;
        _incidentSubmissionService = incidentSubmissionService;
        _notifications = notifications;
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

            View.FillFromDraft(draft);
            View.RememberFetch(request.Url, _brandResolver.ServiceTypeFromUrl(request.Url));
            GoTo(1);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, UiText.FetchFailed);
        }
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
