using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace Reports.Services.UI;

/// <summary>
/// Temporary: logs what happens to clicks on a page (press, release, who handled them, toggles and selection
/// changes) and every UI freeze, to find why some clicks are lost. Only element types and timings are logged.
/// </summary>
public static class ClickDiagnostics
{
    private const string Tag = "[clicks]";

    public static void Attach(FrameworkElement page, ListBox? list = null, params ToggleButton[] toggles)
    {
        page.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
            Log($"down on {Describe(e.OriginalSource)} (clicks {e.ClickCount})")), handledEventsToo: true);
        page.AddHandler(UIElement.MouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
            Log($"down done, handled={e.Handled}, captured={Describe(Mouse.Captured)}")), handledEventsToo: true);
        page.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
            Log($"up on {Describe(e.OriginalSource)}, captured={Describe(Mouse.Captured)}")), handledEventsToo: true);
        page.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
            Log($"up done, handled={e.Handled}")), handledEventsToo: true);
        page.AddHandler(Mouse.LostMouseCaptureEvent, new MouseEventHandler((_, e) =>
            Log($"capture lost by {Describe(e.OriginalSource)}")), handledEventsToo: true);

        foreach (var t in toggles)
        {
            var name = string.IsNullOrEmpty(t.Name) ? t.GetType().Name : t.Name;
            t.Checked += (_, _) => Log($"{name} checked");
            t.Unchecked += (_, _) => Log($"{name} unchecked");
        }
        if (list is not null)
            list.SelectionChanged += (_, e) => Log($"list selection +{e.AddedItems.Count} -{e.RemovedItems.Count}");

        // UI freezes: a timer that should tick every 100 ms; a late tick means the UI thread was busy.
        var watch = Stopwatch.StartNew();
        var last = watch.ElapsedMilliseconds;
        var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            var now = watch.ElapsedMilliseconds;
            if (now - last > 400) Log($"UI thread busy ~{now - last - 100} ms");
            last = now;
        };
        page.Loaded += (_, _) => { last = watch.ElapsedMilliseconds; timer.Start(); };
        page.Unloaded += (_, _) => timer.Stop();
    }

    private static string Describe(object? o)
    {
        if (o is null) return "none";
        var name = o.GetType().Name;
        if (o is FrameworkElement { Name.Length: > 0 } fe) name += $"#{fe.Name}";
        if (o is DependencyObject d)
        {
            // The nearest meaningful parent: a toggle, a row, a combo box.
            for (var p = d; p is not null; p = p is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
            {
                if (p is ToggleButton or ListViewItem or ComboBox or ComboBoxItem or ButtonBase && !ReferenceEquals(p, o))
                    return $"{name} in {p.GetType().Name}{(p is FrameworkElement { Name.Length: > 0 } pf ? "#" + pf.Name : "")}";
            }
        }
        return name;
    }

    private static void Log(string text) => AppLog.Info($"{Tag} {DateTime.Now:HH:mm:ss.fff} {text}");
}
