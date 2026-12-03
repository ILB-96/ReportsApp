using System.Windows;
using System.Windows.Controls;
using Reports.Resources;
using Reports.Services.Agreement;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.UI;

namespace Reports.Tabs.CreateAgreement
{
    public partial class CreateAgreement : Page
    {
        private readonly ICrmBrandResolver _brandResolver;
        private readonly IAgreementDraftService _agreementDraftService;
        private readonly IAgreementSubmissionService _agreementSubmissionService;
        private readonly INotificationService _notifications;

        public ChromeSyncStore SyncStore { get; }

        // Created before DataContext is set so the bindings see it on first load.
        public CreateAgreementView View { get; } = new();

        public CreateAgreement(
            ICrmBrandResolver brandResolver,
            ChromeSyncStore syncStore,
            IAgreementDraftService agreementDraftService,
            IAgreementSubmissionService agreementSubmissionService,
            INotificationService notifications)
        {
            InitializeComponent();
            _brandResolver = brandResolver;
            SyncStore = syncStore;
            _agreementDraftService = agreementDraftService;
            _agreementSubmissionService = agreementSubmissionService;
            _notifications = notifications;
            DataContext = this;
        }

        private async void Submit_Click(object sender, RoutedEventArgs e)
        {
            if (!FocusHelper.ValidateAndFocus(this, View, 0)) return;

            try
            {
                using (Loading.BeginScope(UiText.FetchingAgreement, UiText.MayTakeSeconds))
                {
                    var request = View.ToDraftRequest();
                    var draft = await _agreementDraftService.LoadDraftAsync(request);
                    View.FillFromDraft(draft);
                    View.RememberFetch(request.Url, _brandResolver.ServiceTypeFromUrl(request.Url));
                }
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

            try
            {
                string path;
                using (Loading.BeginScope(UiText.CreatingAgreement, UiText.MayTakeSeconds))
                {
                    var brand = View.BrandForSubmit(() => _brandResolver.ServiceTypeFromUrl(View.Url));
                    path = await _agreementSubmissionService.SubmitAsync(View.ToSubmission(brand));
                }

                View.Clear();
                GoTo(0);
                _notifications.Success(UiText.AgreementCreated,
                    NotificationAction.OpenFile(path), NotificationAction.OpenFolder(path));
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
}
