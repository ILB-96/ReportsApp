using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using Reports.Services.UI;
using Reports.Tabs.CreateCustomer;
using Reports.ViewModels;

namespace Reports.Tabs.CreateDriver;

/// <summary>
/// "נהג / לקוח": one menu item for Create Driver (Betterway website) and Create Customer (Betterway's API),
/// with a switch between them. The details already loaded move with the switch. A page holding a fine from
/// the transfer queue keeps it: the switch waits until that fine is sent, skipped or stopped.
/// </summary>
public partial class DriverCustomerPage : Page
{
    private const string ModeSetting = "CreateFor.Mode";

    private readonly CreateDriverPage _driver;
    private readonly CreateCustomerPage _customer;
    private readonly UserSettingsService _settings;
    private readonly INotificationService _notifications;
    private bool _switching;

    public DriverCustomerPage(
        CreateDriverPage driver,
        CreateCustomerPage customer,
        UserSettingsService settings,
        INotificationService notifications)
    {
        InitializeComponent();
        _driver = driver;
        _customer = customer;
        _settings = settings;
        _notifications = notifications;

        var customerMode = settings.GetSticky(ModeSetting) == "Customer";
        Show(customerMode ? _customer : _driver);
    }

    /// <summary>Create Driver in front (the transfer queue and the case page hand over here).</summary>
    public CreateDriverPage ShowDriver()
    {
        Show(_driver);
        return _driver;
    }

    /// <summary>Create Customer in front.</summary>
    public CreateCustomerPage ShowCustomer()
    {
        Show(_customer);
        return _customer;
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (_switching) return;
        var target = CustomerMode.IsChecked == true ? (Page)_customer : _driver;
        var current = Host.Content as Page;
        if (current is null || ReferenceEquals(current, target)) return;

        // A fine from the queue belongs to the page it was opened on.
        if (HoldsFine(current))
        {
            _notifications.Warning("יש דוח פתוח מתור ההסבה. שלח, דלג או עצור אותו לפני המעבר.");
            Show(current);
            return;
        }

        CarryDetails(current, target);
        Show(target);
    }

    private static bool HoldsFine(Page page) => page switch
    {
        CreateDriverPage d => d.HoldsFine,
        CreateCustomerPage c => c.HoldsFine,
        _ => false,
    };

    /// <summary>The details loaded on one page continue on the other (same person, same rental).</summary>
    private static void CarryDetails(Page from, Page to)
    {
        DriverFormViewModel? source = from switch
        {
            CreateDriverPage d => d.View,
            CreateCustomerPage c => c.View,
            _ => null,
        };
        if (source is null) return;

        switch (to)
        {
            case CreateDriverPage d:
                d.TakeOver(source);
                break;
            case CreateCustomerPage c:
                c.TakeOver(source);
                break;
        }
    }

    private void Show(Page page)
    {
        _switching = true;
        try
        {
            var customer = ReferenceEquals(page, _customer);
            DriverMode.IsChecked = !customer;
            CustomerMode.IsChecked = customer;
            _settings.SetSticky(ModeSetting, customer ? "Customer" : "Driver");
            if (!ReferenceEquals(Host.Content, page)) Host.Navigate(page);
        }
        finally
        {
            _switching = false;
        }
    }

    // Two pages only: no back/forward history.
    private void Host_Navigated(object sender, NavigationEventArgs e)
    {
        while (Host.CanGoBack) Host.RemoveBackEntry();
    }
}
