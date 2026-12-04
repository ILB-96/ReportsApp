using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Reports.Controls;

/// <summary>
/// Editable combo box with "contains, ignore case" filtering of its suggestions.
/// The dropdown opens on click (text area or arrow), Alt+Down, or when the user types —
/// never just because it got focus.
/// </summary>
public partial class FuzzyUrlComboBox : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable), typeof(FuzzyUrlComboBox),
            new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(FuzzyUrlComboBox),
            new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty PlaceholderTextProperty =
        DependencyProperty.Register(nameof(PlaceholderText), typeof(string), typeof(FuzzyUrlComboBox),
            new PropertyMetadata(string.Empty));

    private ICollectionView? _view;

    /// <summary>True only while a text change comes from the user typing, deleting or pasting.</summary>
    private bool _userEdit;

    public FuzzyUrlComboBox()
    {
        InitializeComponent();
        Combo.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(Combo_TextChanged));
        Combo.PreviewTextInput += (_, _) => _userEdit = true;
        DataObject.AddPastingHandler(Combo, (_, _) => _userEdit = true);
        Combo.DropDownClosed += (_, _) => ClearFilter();
        Combo.SelectionChanged += Combo_SelectionChanged;
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public new bool Focus() => Combo.Focus();

    /// <summary>Focuses the box and opens the full (unfiltered) list.</summary>
    public void OpenList()
    {
        Combo.Focus();
        ClearFilter();
        Combo.IsDropDownOpen = true;
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var self = (FuzzyUrlComboBox)d;
        // A private view so filtering here doesn't affect other controls bound to the same collection.
        self._view = e.NewValue is IEnumerable source ? new CollectionViewSource { Source = source }.View : null;
        self.Combo.ItemsSource = self._view;
    }

    private void Combo_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Only the text area needs help: the arrow (ToggleButton) already toggles the list itself,
        // and opening it here as well made the arrow open-then-close in the same click.
        if (Combo.IsDropDownOpen || !IsInEditableText(e.OriginalSource as DependencyObject)) return;

        ClearFilter();
        Combo.IsDropDownOpen = true;
    }

    private void Combo_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Deleting counts as editing; arrows/Enter/Tab etc. are navigation and must not filter.
        _userEdit = e.Key is Key.Back or Key.Delete;
    }

    private void Combo_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_userEdit || _view is null) return;
        _userEdit = false;

        var typed = Combo.Text?.Trim() ?? string.Empty;
        _view.Filter = typed.Length == 0
            ? null
            : item => item?.ToString()?.Contains(typed, StringComparison.OrdinalIgnoreCase) == true;

        var hasMatches = !_view.IsEmpty;
        if (Combo.IsDropDownOpen != hasMatches) Combo.IsDropDownOpen = hasMatches;
    }

    /// <summary>
    /// WPF empties an editable ComboBox when its selected item is removed from the list — here that
    /// happens whenever the Chrome tab of the picked link closes or navigates away. The link the user
    /// chose is still what they want, so put it back.
    /// </summary>
    private void Combo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Combo.SelectedItem is not null || e.RemovedItems.Count == 0) return;

        var lost = e.RemovedItems[0]?.ToString();
        // Still in the list → the user changed the text themselves; leave it alone.
        if (string.IsNullOrEmpty(lost) || SourceContains(lost)) return;

        // The ComboBox clears its text right after this event, so restore it afterwards.
        Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
        {
            if (string.IsNullOrEmpty(Combo.Text)) Combo.Text = lost;
        });
    }

    private bool SourceContains(string value)
    {
        if (ItemsSource is null) return false;
        foreach (var item in ItemsSource)
            if (string.Equals(item?.ToString(), value, StringComparison.Ordinal)) return true;
        return false;
    }

    private void ClearFilter()
    {
        if (_view is { Filter: not null }) _view.Filter = null;
    }

    /// <summary>True when the element is inside the combo's editable TextBox (not the arrow or the list).</summary>
    private bool IsInEditableText(DependencyObject? element)
    {
        var editable = Combo.Template?.FindName("PART_EditableTextBox", Combo) as DependencyObject;
        for (var current = element; current is not null && !ReferenceEquals(current, Combo);
             current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is ToggleButton or Popup) return false;
            if (editable is not null && ReferenceEquals(current, editable)) return true;
            if (editable is null && current is TextBox) return true;
        }

        return false;
    }
}
