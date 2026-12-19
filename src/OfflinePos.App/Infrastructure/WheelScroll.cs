using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// Calm, controllable scrolling everywhere.
/// WPF on its own scrolls 3 lines (or 3 whole rows / cards in a list) for every wheel event, whatever its size.
/// A laptop touchpad or a smooth-scrolling mouse sends many small events, so pages raced away.
/// Here the distance follows how far the wheel or fingers actually moved: one normal wheel notch is 48 px
/// (the Windows default of 3 lines), and lists that scroll by whole rows move one row per notch.
/// When a list reaches its end, the page around it scrolls on.
/// </summary>
public static class WheelScroll
{
    /// <summary>Distance of one wheel notch (120 units).</summary>
    public const double PixelsPerNotch = 48;

    private sealed class Rest { public double Units; }
    private static readonly ConditionalWeakTable<ScrollViewer, Rest> Pending = new();

    public static void Install() =>
        EventManager.RegisterClassHandler(typeof(ScrollViewer), UIElement.MouseWheelEvent, new MouseWheelEventHandler(OnWheel), false);

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not ScrollViewer sv || e.Delta == 0) return;
        if (Keyboard.Modifiers != ModifierKeys.None) return; // Shift = sideways, Ctrl = zoom: handled elsewhere
        if (sv.ScrollableHeight <= 0) return;
        bool up = e.Delta > 0;
        // At its end already: let the page around it scroll instead.
        if (up ? sv.VerticalOffset <= 0.5 : sv.VerticalOffset >= sv.ScrollableHeight - 0.5) return;
        e.Handled = true;

        if (ByPixels(sv))
        {
            var to = sv.VerticalOffset - e.Delta * PixelsPerNotch / 120.0;
            sv.ScrollToVerticalOffset(Math.Clamp(to, 0, sv.ScrollableHeight));
            return;
        }
        // Lists that scroll whole rows: one row per notch; small touchpad movements add up first.
        var rest = Pending.GetValue(sv, _ => new Rest());
        if (Math.Sign(rest.Units) != Math.Sign(e.Delta)) rest.Units = 0;
        rest.Units += e.Delta;
        while (rest.Units >= 120) { sv.LineUp(); rest.Units -= 120; }
        while (rest.Units <= -120) { sv.LineDown(); rest.Units += 120; }
    }

    /// <summary>True when the offset is in pixels (normal pages, and lists set to scroll by pixel).</summary>
    private static bool ByPixels(ScrollViewer sv)
    {
        if (!sv.CanContentScroll) return true;
        return sv.TemplatedParent is ItemsControl ic
               && VirtualizingPanel.GetIsVirtualizing(ic)
               && VirtualizingPanel.GetScrollUnit(ic) == ScrollUnit.Pixel;
    }
}
