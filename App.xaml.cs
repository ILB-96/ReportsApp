using System.Windows;
using Reports.Configuration;
using Reports.Tabs.CreateDriver;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Reports.Utilities;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Microsoft.Extensions.Logging;
using Reports.Services.Agreement;
using Reports.Services.BetterwayApi;
using Reports.Services.BetterwayExternal;
using Reports.Services.Transfer;
using Reports.Tabs.Transfer;
using Reports.Tabs.CreateCustomer;
using Reports.Services.ChromeSync;
using Reports.Services.Crm;
using Reports.Services.Deposition;
using Reports.Services.Drivers;
using Reports.Services.Email;
using Reports.Services.Email.CustomerRequests;
using Reports.Services.Email.OperationMail;
using Reports.Services.Files;
using Reports.Services.GotoTech;
using Reports.Services.Incident;
using Reports.Services.Navigation;
using Reports.Services.Templates;
using Reports.Tabs;
using Reports.Tabs.CreateAgreement;
using Reports.Tabs.CreateIncident;
using Reports.Tabs.CreateDeposition;
using Reports.Tabs.CreateReservation;
using Wpf.Ui;
using Wpf.Ui.Abstractions;
using Reports.Resources;
using Reports.Services.UI;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;

namespace Reports;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    private IHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        // One FinesDesk at a time (the Chrome extension talks to one port): an open copy is brought to the
        // front and this one closes; a leftover copy without a window is closed.
        if (!AppInstances.ClaimSingleInstance())
        {
            Shutdown();
            return;
        }

        // Closing the main window ends the app, even if some other window was left behind.
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        ApplicationThemeManager.Apply(
            ApplicationTheme.Light,   // or Dark
            WindowBackdropType.Mica,  // or Tabbed, Acrylic, etc.
            true                      // force update existing windows
        );
        DispatcherUnhandledException += (s, args) =>
        {
            // Full details go to the log; the user gets a short Hebrew message.
            var notifications = Services?.GetService<INotificationService>();
            if (notifications is not null)
                notifications.Error(args.Exception, UiText.UnexpectedError);
            else
            {
                AppLog.Error(args.Exception, "Unhandled (startup)");
                MessageBox.Show(UiText.UnexpectedError, "FinesDesk", MessageBoxButton.OK, MessageBoxImage.Error,
                    System.Windows.MessageBoxResult.OK, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            }
            args.Handled = true;      // ×ž×©××™×¨ ××ª ×”××¤×œ×™×§×¦×™×” ×‘×—×™×™×
        };

        TaskScheduler.UnobservedTaskException += (s, args) =>
        {
            AppLog.Error(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };

        base.OnStartup(e);
        
        _host = Host.CreateDefaultBuilder()
            .ConfigureLogging(logging =>
            {
                // Get rid of providers that can trigger EventLog
                logging.ClearProviders();

                // Desktop-friendly providers
                logging.AddDebug();
                // logging.AddConsole(); // optional (WPF usually doesn't need it)
            })
            .ConfigureAppConfiguration((ctx, cfg) =>
            {
                cfg.Sources.Clear();
                cfg.SetBasePath(AppContext.BaseDirectory)
                    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                    .AddEnvironmentVariables();
            })
            .ConfigureServices((ctx, services) =>
            {
                services.Configure<AppOptions>(ctx.Configuration.GetSection("App"));
                services.AddSingleton<INavigationViewPageProvider, DependencyInjectionPageProvider>();
                services.AddSingleton<IContentDialogService, ContentDialogService>();
                services.AddSingleton<NotificationService>();
                services.AddSingleton<INotificationService>(sp => sp.GetRequiredService<NotificationService>());
                services.AddSingleton<UserSettingsService>();
                services.AddSingleton<CreateDriverPage>();
                services.AddSingleton<DriverCustomerPage>();
                services.AddSingleton<CreateDeposition>();
                services.AddSingleton<IDepositionGenerator, DepositionGenerator>();
                services.AddSingleton<IDepositionSubmissionService, DepositionSubmissionService>();
                services.AddSingleton<CreateReservationPage>();
                services.AddSingleton<CreateIncident>();
                services.AddSingleton<IDriverDraftService, DriverDraftService>();
                services.AddSingleton<IIncidentDraftService, IncidentDraftService>();
                services.AddSingleton<IIncidentSubmissionService, IncidentSubmissionService>();
                services.AddSingleton<CaseDriverResolver>();
                services.AddSingleton<IAgreementSubmissionService, AgreementSubmissionService>();
                services.AddSingleton<IAgreementDraftService, AgreementDraftService>();
                
                services.AddSingleton<IBetterwayVehicleSearch, BetterwayVehicleSearch>();
                services.AddSingleton<IDriverSubmissionService, DriverSubmissionService>();
                services.AddSingleton<ICustomerDocuments, CustomerDocuments>();

                // Betterway external API: fine transfers (הסבה).
                services.AddSingleton<BetterwayKeyStore>();
                services.AddSingleton<BetterwayKeysDialog>();
                services.AddHttpClient<IBetterwayExternalClient, BetterwayExternalClient>(c => c.Timeout = TimeSpan.FromMinutes(3));
                services.AddSingleton<ITransferSubmissionService, TransferSubmissionService>();
                services.AddSingleton<TransferSession>();
                services.AddSingleton<Reports.Services.Email.CrmEmailSender>();
                services.AddSingleton<Reports.Services.Runs.RunLog>();
                services.AddSingleton<Reports.Services.Incident.AutoCaseService>();
                services.AddSingleton<Reports.Tabs.RunLog.RunLogPage>();
                services.AddSingleton<TransferFlow>();
                services.AddSingleton<Reports.Services.FlexOffice.FlexCustomerFinder>();
                services.AddSingleton<TransferPage>();
                services.AddSingleton<CreateCustomerPage>();
                services.AddSingleton<DriverLookupFlow>();
                services.AddSingleton<Reports.Services.FlexOffice.ICaseSourceResolver, Reports.Services.FlexOffice.CaseSourceResolver>();
                services.AddSingleton<ICrmBrandResolver, CrmBrandResolver>();
                services.AddSingleton<IDriverPaths, DriverPaths>();
                services.AddSingleton<ITemplateCatalog, TemplateCatalog>();
                services.AddSingleton<IWordPdfExporter, WordPdfExporter>();
                services.AddSingleton<IFileDownloader, FileDownloaderService>();
                services.AddSingleton<IShellService, ShellServiceAdapter>();
                services.AddSingleton<IDocxTemplateGenerator, DocxTemplateGeneratorAdapter>();
                services.AddSingleton<IAddressParser, AddressParser>();
                services.AddSingleton<IEmailComposerService, EmailComposerService>();

                services.AddTransient<IEmailDraftBuilder<CustomerRequestEmailModel>, CustomerRequestEmailDraftBuilder>();
                services.AddTransient<IEmailDraftBuilder<OperationMailModel>, OperationMailDraftBuilder>();
                services.AddSingleton<SignatureForm>();
                services.AddSingleton<CreateCustomerRequest>();
                services.AddSingleton<CreateOperationMail>();
                services.AddSingleton<CreateAgreement>();
                services.AddSingleton<ShortcutsPage>();
                services.AddSingleton<ChromeSyncStore>();
                services.AddHostedService<ChromeTabsListener>();
                services.AddSingleton<ICrmCookieProvider, CrmCookieProvider>();
                services.AddSingleton<MainWindow>();
                services.AddSingleton<IGotoTechTokenProvider, GotoTechTokenProvider>();
                services.AddHttpClient<GotoTechApiClient>();
                services.AddSingleton<IAgreementGenerator, AgreementGenerator>();

                
                services.AddHttpClient<IBetterwayTokenProvider, BetterwayTokenProvider>(c =>
                {
                    c.BaseAddress = new Uri("https://api.betterway.co.il/");
                });

                services.AddHttpClient<IBetterwayDriverApi, BetterwayNewDriver>(c =>
                {
                    c.BaseAddress = new Uri("https://api.betterway.co.il/");
                    c.DefaultRequestHeaders.Add("Origin", "https://app.betterway.co.il");
                    c.DefaultRequestHeaders.Add("Referer", "https://app.betterway.co.il/");
                });
                services.AddHttpClient<IBetterwayDriverSearch, BetterwayDriverSearch>(c =>
                {
                    c.BaseAddress = new Uri("https://api.betterway.co.il/");
                    c.DefaultRequestHeaders.Add("Origin", "https://app.betterway.co.il");
                    c.DefaultRequestHeaders.Add("Referer", "https://app.betterway.co.il/");
                });
                services.AddHttpClient<IBetterwayDocumentUpload, BetterwayDocumentUpload>(c =>
                {
                    c.BaseAddress = new Uri("https://api.betterway.co.il/");
                    c.Timeout = TimeSpan.FromMinutes(2);   // a multi-page contract is a few MB
                    c.DefaultRequestHeaders.Add("Origin", "https://app.betterway.co.il");
                    c.DefaultRequestHeaders.Add("Referer", "https://app.betterway.co.il/");
                });
                services.AddHttpClient<IBetterwayReportSearch, BetterwayReportSearch>(c =>
                {
                    c.BaseAddress = new Uri("https://api.betterway.co.il/");
                    c.DefaultRequestHeaders.Add("Origin", "https://app.betterway.co.il");
                    c.DefaultRequestHeaders.Add("Referer", "https://app.betterway.co.il/");
                });
                services.AddHttpClient<IBetterwayDriverTransfer, BetterwayDriverTransfer>(c =>
                {
                    c.BaseAddress = new Uri("https://api.betterway.co.il/");
                    c.DefaultRequestHeaders.Add("Origin", "https://app.betterway.co.il");
                    c.DefaultRequestHeaders.Add("Referer", "https://app.betterway.co.il/");
                });
                services.AddHttpClient<IBetterwayClientSearch, BetterwayClientSearch>(c =>
                {
                    c.BaseAddress = new Uri("https://api.betterway.co.il/");
                    c.DefaultRequestHeaders.Add("Origin", "https://app.betterway.co.il");
                    c.DefaultRequestHeaders.Add("Referer", "https://app.betterway.co.il/");
                });
                services.AddHttpClient<Reports.Services.FlexOffice.IFlexOfficeClient, Reports.Services.FlexOffice.FlexOfficeClient>(c =>
                    {
                        c.BaseAddress = new Uri("https://flexoffice.gotoglobal.com/");
                        c.Timeout = TimeSpan.FromSeconds(30);
                    })
                    .ConfigurePrimaryHttpMessageHandler(() => new System.Net.Http.HttpClientHandler { UseCookies = false });
                services.AddHttpClient<Reports.Services.Registry.ICompanyRegistryLookup, Reports.Services.Registry.CompanyRegistryLookup>(c =>
                {
                    c.BaseAddress = new Uri("https://data.gov.il/");
                    c.Timeout = TimeSpan.FromSeconds(10);
                    c.DefaultRequestHeaders.UserAgent.ParseAdd("FinesDesk/1.0");
                });
                services.AddHttpClient<IBetterwayVehicleSearch, BetterwayVehicleSearch>(c =>
                {
                    c.BaseAddress = new Uri("https://api.betterway.co.il/");
                    c.DefaultRequestHeaders.Add("Origin", "https://app.betterway.co.il");
                    c.DefaultRequestHeaders.Add("Referer", "https://app.betterway.co.il/");
                });
            })
            .Build();

        _host.Start();
        Services = _host.Services;
        
        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        mainWindow.Show();
    }
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnExit(ExitEventArgs e)
    {
        // Never linger in the background holding the Chrome port: if shutting down takes too long, end the process.
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(8));
            AppLog.Info("Shutdown took too long; ending the process.");
            Environment.Exit(e.ApplicationExitCode);
        }) { IsBackground = true, Name = "Shutdown watchdog" };
        watchdog.Start();

        if (_host is { } host)
        {
            // Off the UI thread: stopping/disposing must not wait on the dispatcher that is shutting down.
            var stopped = Task.Run(async () =>
            {
                try { await host.StopAsync(TimeSpan.FromSeconds(3)); }
                catch (Exception ex) { AppLog.Error(ex, "Stopping background services"); }
                host.Dispose();
            }).Wait(TimeSpan.FromSeconds(5));
            if (!stopped) AppLog.Info("Background services did not stop in time.");
        }

        base.OnExit(e);
    }
}