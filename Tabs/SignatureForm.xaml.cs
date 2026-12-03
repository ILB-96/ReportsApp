using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Reports.Resources;
using Reports.Services.Templates;
using Reports.Services.UI;
using Reports.Utilities;
using Reports.ViewModels;
using Xceed.Words.NET;

namespace Reports.Tabs;

public sealed class SignatureView : FormViewModelBase
{
    private const string BrandKey = "Signature.Brand";
    private readonly UserSettingsService _settings;

    private bool _isGoto;
    private string _for = string.Empty, _report = string.Empty, _car = string.Empty,
        _name = string.Empty, _id = string.Empty, _license = string.Empty, _address = string.Empty;

    public SignatureView(UserSettingsService settings) : base(1)
    {
        _settings = settings;
        _isGoto = settings.GetSticky(BrandKey) == "goto";

        Rule(0, nameof(Report), () => Required(Report));
        Rule(0, nameof(Car), () => Required(Car));
        Rule(0, nameof(Name), () => Required(Name));
        Rule(0, nameof(Id), () => Required(Id));
    }

    /// <summary>Remembered between runs and app restarts.</summary>
    public bool IsGoto
    {
        get => _isGoto;
        set
        {
            if (!SetField(ref _isGoto, value)) return;
            OnPropertyChanged(nameof(IsAutotel));
            _settings.SetSticky(BrandKey, Brand);
        }
    }

    public bool IsAutotel { get => !IsGoto; set => IsGoto = !value; }
    public string Brand => IsGoto ? "goto" : "autotel";

    public string For { get => _for; set => SetField(ref _for, value ?? ""); }
    public string Report { get => _report; set => SetField(ref _report, value ?? ""); }
    public string Car { get => _car; set => SetField(ref _car, value ?? ""); }
    public string Name { get => _name; set => SetField(ref _name, value ?? ""); }
    public string Id { get => _id; set => SetField(ref _id, value ?? ""); }
    public string License { get => _license; set => SetField(ref _license, value ?? ""); }
    public string Address { get => _address; set => SetField(ref _address, value ?? ""); }

    /// <summary>Template tokens: &lt;&lt;Name&gt;&gt; etc.</summary>
    public Dictionary<string, string> ToFields() => new()
    {
        ["For"] = For.Trim(), ["Report"] = Report.Trim(), ["Car"] = Car.Trim(), ["Name"] = Name.Trim(),
        ["Id"] = Id.Trim(), ["License"] = License.Trim(), ["Address"] = Address.Trim(),
    };

    /// <summary>Clears the form but keeps the brand choice.</summary>
    public void Clear()
    {
        For = Report = Car = Name = Id = License = Address = string.Empty;
        ClearErrors();
    }
}

public partial class SignatureForm
{
    private readonly ITemplateCatalog _templateCatalog;
    private readonly INotificationService _notifications;

    public SignatureView View { get; }

    public SignatureForm(ITemplateCatalog templateCatalog, INotificationService notifications, UserSettingsService settings)
    {
        InitializeComponent();
        _templateCatalog = templateCatalog;
        _notifications = notifications;
        View = new SignatureView(settings);
        DataContext = this;
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (!FocusHelper.ValidateAndFocus(this, View, 0)) return;

        var fields = View.ToFields();
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var fileName = $"Signature - {FileNameUtils.SanitizeFileName(fields["Name"])}.docx";
        var docxPath = Path.Combine(downloads, fileName);
        var resourceName = _templateCatalog.SignatureTemplate(View.Brand);

        try
        {
            using (Loading.BeginScope(UiText.CreatingSignature))
            {
                await Task.Run(() => Generate(resourceName, fields, downloads, docxPath));
            }

            Process.Start(new ProcessStartInfo(docxPath) { UseShellExecute = true });
            View.Clear();
            FocusHelper.FocusFirstInputLater(this);

            _notifications.Success(UiText.SignatureCreated, NotificationAction.OpenFolder(docxPath));
        }
        catch (FileNotFoundException ex)
        {
            _notifications.Error(UiText.TemplateMissing, ex);
        }
        catch (IOException ex)
        {
            // Most often the previous copy is still open in Word.
            _notifications.Error(UiText.CloseFileAndRetry(fileName), ex);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex, "יצירת טופס החתימה נכשלה.");
        }
    }

    /// <summary>Runs off the UI thread; throws instead of showing UI.</summary>
    private static void Generate(string resourceName, Dictionary<string, string> fields, string folder, string docxPath)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
                           ?? throw new FileNotFoundException($"Embedded template not found: {resourceName}");

        Directory.CreateDirectory(folder);

        // Unique temp copy so two runs never collide.
        var tempTemplatePath = Path.Combine(Path.GetTempPath(), $"signature_template_{Guid.NewGuid():N}.docx");
        try
        {
            using (var fileStream = File.Create(tempTemplatePath))
                stream.CopyTo(fileStream);

            using var doc = DocX.Load(tempTemplatePath);
            TokenMerge.ReplaceTokens(doc, fields);
            doc.SaveAs(docxPath);
        }
        finally
        {
            try { File.Delete(tempTemplatePath); } catch { /* best effort */ }
        }
    }
}
