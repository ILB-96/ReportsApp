using Reports.ViewModels;

namespace Reports.Tabs.CreateReservation;

public sealed class CreateReservationView : DriverFormViewModel
{
    public CreateReservationView()
    {
        RequireDriverSubmissionFields();
        RequireReservationFields();
    }
}
