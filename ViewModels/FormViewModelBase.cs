using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using Reports.Resources;
using Reports.Utilities;

namespace Reports.ViewModels;

/// <summary>
/// Shared plumbing for the form pages: property change, multi-step panels, and
/// per-field Hebrew validation (INotifyDataErrorInfo, shown under each field).
/// </summary>
public abstract partial class FormViewModelBase : INotifyPropertyChanged, INotifyDataErrorInfo
{
    private readonly Dictionary<string, List<(int Step, Func<string?> Check)>> _rules = new();
    private readonly Dictionary<string, string> _errors = new();
    private int _currentStep;

    protected FormViewModelBase(int stepCount)
    {
        StepCount = stepCount;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    // ---- Steps ----

    public int StepCount { get; }

    public int CurrentStep
    {
        get => _currentStep;
        private set
        {
            if (_currentStep == value) return;
            _currentStep = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StepText));
            OnPropertyChanged(nameof(InputPanelVisibility));
            OnPropertyChanged(nameof(DataPanelVisibility));
            OnPropertyChanged(nameof(ReservationPanelVisibility));
        }
    }

    /// <summary>"שלב 2 מתוך 3"</summary>
    public string StepText => $"שלב {CurrentStep + 1} מתוך {StepCount}";

    public Visibility InputPanelVisibility => CurrentStep == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DataPanelVisibility => CurrentStep == 1 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ReservationPanelVisibility => CurrentStep == 2 ? Visibility.Visible : Visibility.Collapsed;

    public void ShowInput() => GoToStep(0);
    public void ShowData() => GoToStep(1);
    public void ShowReservation() => GoToStep(2);

    public void GoToStep(int step) => CurrentStep = Math.Clamp(step, 0, StepCount - 1);

    // ---- Validation ----

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName) =>
        propertyName is not null && _errors.TryGetValue(propertyName, out var error)
            ? new[] { error }
            : Array.Empty<string>();

    /// <summary>Registers a check for a field that belongs to <paramref name="step"/>.</summary>
    protected void Rule(int step, string propertyName, Func<string?> check)
    {
        if (!_rules.TryGetValue(propertyName, out var list))
            _rules[propertyName] = list = new();
        list.Add((step, check));
    }

    /// <summary>Validates every field of the given step (default: the current one). Returns true when valid.</summary>
    public bool ValidateStep(int? step = null)
    {
        var target = step ?? CurrentStep;
        var ok = true;
        foreach (var (property, rules) in _rules)
        {
            if (rules.All(r => r.Step != target)) continue;
            ok &= ValidateProperty(property);
        }
        return ok;
    }

    public void ClearErrors()
    {
        var keys = _errors.Keys.ToList();
        _errors.Clear();
        foreach (var key in keys) ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(key));
        OnPropertyChanged(nameof(HasErrors));
    }

    private bool ValidateProperty(string property)
    {
        if (!_rules.TryGetValue(property, out var rules)) return true;

        var error = rules.Select(r => r.Check()).FirstOrDefault(e => e is not null);
        var had = _errors.TryGetValue(property, out var previous);

        if (error is null)
        {
            if (had)
            {
                _errors.Remove(property);
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(property));
                OnPropertyChanged(nameof(HasErrors));
            }
            return true;
        }

        if (!had || previous != error)
        {
            _errors[property] = error;
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(property));
            OnPropertyChanged(nameof(HasErrors));
        }
        return false;
    }

    // ---- Common checks (return null when valid) ----

    protected static string? Required(string? value) =>
        string.IsNullOrWhiteSpace(value) ? UiText.Required : null;

    protected static string? CheckDate(string? value) =>
        string.IsNullOrWhiteSpace(value) || DateInputParser.TryParse(value, out _) ? null : UiText.InvalidDate;

    protected static string? CheckAmount(string? value) =>
        string.IsNullOrWhiteSpace(value) || TryParseAmount(value, out _) ? null : UiText.InvalidAmount;

    protected static string? CheckWholeNumber(string? value) =>
        string.IsNullOrWhiteSpace(value) || int.TryParse(value.Trim().Replace(",", ""), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out _) ? null : UiText.InvalidNumber;

    protected static string? CheckEmail(string? value) =>
        string.IsNullOrWhiteSpace(value) || EmailRegex().IsMatch(value.Trim()) ? null : UiText.InvalidEmail;

    protected static string? CheckUrl(string? value) =>
        string.IsNullOrWhiteSpace(value) ? UiText.Required
        : Uri.TryCreate(value.Trim(), UriKind.Absolute, out var u) && u.Scheme.StartsWith("http") ? null
        : UiText.InvalidUrl;

    /// <summary>Accepts "250", "250.5", "250,50", "₪1,250.00".</summary>
    public static bool TryParseAmount(string? text, out decimal value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var cleaned = text.Replace("₪", "").Replace(" ", "").Trim();

        // "1,250.50" → thousands separator; "250,50" → decimal comma.
        if (cleaned.Contains(',') && !cleaned.Contains('.') && cleaned.Split(',')[^1].Length <= 2)
            cleaned = cleaned.Replace(',', '.');
        else
            cleaned = cleaned.Replace(",", "");

        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    // ---- INotifyPropertyChanged ----

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(propertyName);

        // Re-check a field as soon as the user fixes it.
        if (propertyName is not null && _errors.ContainsKey(propertyName))
            ValidateProperty(propertyName);

        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();
}
