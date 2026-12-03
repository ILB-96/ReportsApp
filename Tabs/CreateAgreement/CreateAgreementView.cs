using Reports.Services.Crm;
using Reports.ViewModels;

namespace Reports.Tabs.CreateAgreement;

public sealed class CreateAgreementView : FormViewModelBase
{
    private string _url = string.Empty;
    private string _fullName = string.Empty;
    private string _createdOn = string.Empty;

    public CreateAgreementView() : base(2)
    {
        Rule(0, nameof(Url), () => CheckUrl(Url));
        Rule(1, nameof(FullName), () => Required(FullName));
        Rule(1, nameof(CreatedOn), () => Required(CreatedOn));
    }

    public string Url { get => _url; set => SetField(ref _url, value ?? string.Empty); }
    public string FullName { get => _fullName; set => SetField(ref _fullName, value ?? string.Empty); }
    public string CreatedOn { get => _createdOn; set => SetField(ref _createdOn, value ?? string.Empty); }

    public sealed class AgreementRequestData
    {
        public required string Url { get; init; }
    }

    public AgreementRequestData ToDraftRequest() => new() { Url = Url.Trim() };

    public void FillFromDraft(DriverAgreementData draft)
    {
        FullName = draft.FullName;
        CreatedOn = draft.CreatedOn;
    }

    public DriverAgreementData ToSubmission(string brand) =>
        new(Brand: brand, FullName: FullName.Trim(), CreatedOn: CreatedOn.Trim());

    public void Clear()
    {
        Url = FullName = CreatedOn = string.Empty;
        ClearErrors();
        ForgetFetch();
    }
}
