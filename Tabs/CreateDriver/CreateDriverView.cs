using Reports.ViewModels;

namespace Reports.Tabs.CreateDriver;

public sealed class CreateDriverView : DriverFormViewModel
{
    public CreateDriverView()
    {
        RequireDriverSubmissionFields();
        RequireReservationFields();
    }
}
