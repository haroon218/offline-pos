using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OfflinePos.App.Infrastructure;

/// <summary>Screen limits so a dialog never opens larger than a small laptop screen (e.g. 1366 × 768).</summary>
public static class ScreenInfo
{
    public static double DialogMaxHeight => Math.Max(400, SystemParameters.WorkArea.Height - 12);
    public static double DialogMaxWidth => Math.Max(600, SystemParameters.WorkArea.Width - 12);
}

/// <summary>Behaviours shared by every dialog window.</summary>
public static class WindowBehavior
{
    public static readonly DependencyProperty CloseOnClickProperty =
        DependencyProperty.RegisterAttached("CloseOnClick", typeof(bool), typeof(WindowBehavior), new PropertyMetadata(false, OnCloseOnClick));

    public static bool GetCloseOnClick(DependencyObject d) => (bool)d.GetValue(CloseOnClickProperty);
    public static void SetCloseOnClick(DependencyObject d, bool v) => d.SetValue(CloseOnClickProperty, v);

    private static void OnCloseOnClick(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Button b && e.NewValue is true)
            b.Click += (_, _) => CloseWindow(Window.GetWindow(b));
    }

    /// <summary>Closes a dialog the same way its Cancel button would, so its own cancel logic still runs.</summary>
    public static void CloseWindow(Window? w)
    {
        if (w == null) return;
        var cancel = FindCancel(w);
        if (cancel != null && cancel.IsEnabled && cancel.IsVisible)
        {
            cancel.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (!w.IsLoaded) return;
            if (!w.IsVisible) return;
        }
        if (w.IsVisible) w.Close();
    }

    private static Button? FindCancel(DependencyObject root)
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is Button { IsCancel: true } b) return b;
            var r = FindCancel(c);
            if (r != null) return r;
        }
        return null;
    }

    /// <summary>Called once at start-up: Esc closes any dialog that has no Cancel button of its own.</summary>
    public static void RegisterGlobalHandlers()
    {
        EventManager.RegisterClassHandler(typeof(Window), UIElement.KeyDownEvent, new KeyEventHandler((s, e) =>
        {
            if (e.Handled || e.Key != Key.Escape || s is not Window w) return;
            if (w.Style != Application.Current.TryFindResource("Window.Dialog") as Style) return;
            if (FindCancel(w) != null) return; // the Cancel button handles Esc itself
            e.Handled = true;
            w.Close();
        }));
        // Some machines draw a black strip on size-to-content windows with a custom frame; one redraw fixes it.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is Window w && w.SizeToContent != SizeToContent.Manual)
                w.Dispatcher.BeginInvoke(new Action(() => { w.InvalidateMeasure(); w.InvalidateVisual(); }), System.Windows.Threading.DispatcherPriority.Loaded);
        }));
    }
}
