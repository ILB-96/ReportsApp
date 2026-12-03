using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Reports.ViewModels;

namespace Reports.Services.UI;

public static class FocusHelper
{
    /// <summary>Focuses the first visible, enabled, editable input inside <paramref name="root"/>.</summary>
    public static void FocusFirstInput(DependencyObject root)
    {
        var target = FindVisible<Control>(root, c =>
            c.IsEnabled && c.Focusable && c is TextBox { IsReadOnly: false } or ComboBox);
        target?.Focus();
        if (target is TextBox tb) tb.SelectAll();
    }

    /// <summary>Same as <see cref="FocusFirstInput"/>, after the panel that just became visible has rendered.</summary>
    public static void FocusFirstInputLater(DependencyObject root) =>
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FocusFirstInput(root));

    /// <summary>
    /// Validates a step; when it fails, moves focus to the first field showing an error
    /// (scrolling it into view) so the user sees what to fix.
    /// </summary>
    public static bool ValidateAndFocus(FrameworkElement page, FormViewModelBase vm, int step)
    {
        if (vm.ValidateStep(step)) return true;

        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var invalid = FindVisible<FrameworkElement>(page, Validation.GetHasError);
            if (invalid is null) return;
            invalid.BringIntoView();
            var focusable = invalid is Control { Focusable: true } c ? c
                : FindVisible<Control>(invalid, x => x.Focusable && x.IsEnabled) ?? invalid;
            focusable.Focus();
        });
        return false;
    }

    public static T? FindVisible<T>(DependencyObject root, Func<T, bool> predicate) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { IsVisible: false }) continue;
            // Don't descend into popups/dropdown internals.
            if (child is Popup) continue;

            if (child is T match && predicate(match)) return match;

            var nested = FindVisible(child, predicate);
            if (nested is not null) return nested;
        }

        return null;
    }
}
