using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Reports.Behaviors;

/// <summary>
/// &lt;ui:TextBox behaviors:NumericInput.DigitsAndDash="True"/&gt;
/// Allows only 0-9 and '-' when typing or pasting (car / report numbers).
/// </summary>
public static partial class NumericInput
{
    public static readonly DependencyProperty DigitsAndDashProperty =
        DependencyProperty.RegisterAttached("DigitsAndDash", typeof(bool), typeof(NumericInput),
            new PropertyMetadata(false, OnChanged));

    public static bool GetDigitsAndDash(DependencyObject d) => (bool)d.GetValue(DigitsAndDashProperty);
    public static void SetDigitsAndDash(DependencyObject d, bool value) => d.SetValue(DigitsAndDashProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;

        if ((bool)e.NewValue)
        {
            tb.PreviewTextInput += OnPreviewTextInput;
            DataObject.AddPastingHandler(tb, OnPaste);
        }
        else
        {
            tb.PreviewTextInput -= OnPreviewTextInput;
            DataObject.RemovePastingHandler(tb, OnPaste);
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !Allowed().IsMatch(e.Text);

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(DataFormats.UnicodeText) is not string text) return;

        // Keep what's usable instead of rejecting the whole paste ("12-345-67 " → "12-345-67").
        var cleaned = Disallowed().Replace(text, "");
        if (cleaned.Length == 0)
        {
            e.CancelCommand();
            return;
        }

        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, cleaned);
        e.DataObject = data;
    }

    [GeneratedRegex("^[0-9-]+$")]
    private static partial Regex Allowed();

    [GeneratedRegex("[^0-9-]")]
    private static partial Regex Disallowed();
}
