using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// Shows where an item is kept: a pin and one block per part (Shelf A │ Row 3 │ Cabin 12), so a cashier can read
/// it at a glance. Parts that are empty are left out; with no parts the badge hides itself, or shows "Not placed"
/// when <see cref="ShowEmpty"/> is set.
/// </summary>
public sealed class LocationBadge : Border
{
    public static readonly DependencyProperty ShelfProperty = Register(nameof(Shelf));
    public static readonly DependencyProperty RowProperty = Register(nameof(Row));
    public static readonly DependencyProperty CabinProperty = Register(nameof(Cabin));
    public static readonly DependencyProperty LargeProperty = DependencyProperty.Register(nameof(Large), typeof(bool), typeof(LocationBadge),
        new FrameworkPropertyMetadata(false, (d, _) => ((LocationBadge)d).Build()));
    public static readonly DependencyProperty ShowEmptyProperty = DependencyProperty.Register(nameof(ShowEmpty), typeof(bool), typeof(LocationBadge),
        new FrameworkPropertyMetadata(false, (d, _) => ((LocationBadge)d).Build()));

    private static DependencyProperty Register(string name) =>
        DependencyProperty.Register(name, typeof(string), typeof(LocationBadge), new FrameworkPropertyMetadata(null, (d, _) => ((LocationBadge)d).Build()));

    public string? Shelf { get => (string?)GetValue(ShelfProperty); set => SetValue(ShelfProperty, value); }
    public string? Row { get => (string?)GetValue(RowProperty); set => SetValue(RowProperty, value); }
    public string? Cabin { get => (string?)GetValue(CabinProperty); set => SetValue(CabinProperty, value); }
    /// <summary>Bigger text for the bill line and the item form preview.</summary>
    public bool Large { get => (bool)GetValue(LargeProperty); set => SetValue(LargeProperty, value); }
    public bool ShowEmpty { get => (bool)GetValue(ShowEmptyProperty); set => SetValue(ShowEmptyProperty, value); }
    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(LocationBadge),
        new FrameworkPropertyMetadata(false, (d, _) => ((LocationBadge)d).Build()));
    /// <summary>Values only ("C │ 1 │ 3"), for narrow columns; the full place is in the tooltip.</summary>
    public bool Compact { get => (bool)GetValue(CompactProperty); set => SetValue(CompactProperty, value); }

    /// <summary>The text the badge shows, e.g. "Shelf A · Row 3 · Cabin 12" (for tests and tooltips).</summary>
    public string Text => Core.Common.ShopLocation.Format(Shelf, Row, Cabin);

    public LocationBadge()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        SnapsToDevicePixels = true;
        // Letters and numbers of a place read left to right in every language.
        FlowDirection = FlowDirection.LeftToRight;
        Build();
    }

    private void Build()
    {
        var parts = new List<(string Label, string Value)>(3);
        if (!string.IsNullOrWhiteSpace(Shelf)) parts.Add(("Shelf", Shelf!.Trim()));
        if (!string.IsNullOrWhiteSpace(Row)) parts.Add(("Row", Row!.Trim()));
        if (!string.IsNullOrWhiteSpace(Cabin)) parts.Add(("Cabin", Cabin!.Trim()));
        if (parts.Count == 0 && !ShowEmpty)
        {
            Visibility = Visibility.Collapsed;
            Child = null;
            return;
        }
        Visibility = Visibility.Visible;
        double size = Large ? 13.5 : 12;
        CornerRadius = new CornerRadius(Large ? 8 : 6);
        Padding = Large ? new Thickness(8, 4, 10, 4) : new Thickness(6, 2, 8, 2);
        BorderThickness = new Thickness(1);
        ToolTip = parts.Count == 0 ? Loc.T("This item has no place in the shop yet. Set it in the item form.") : Loc.T(Text);

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var pin = new TextBlock { Text = "\uE81D", FontSize = size, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        pin.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Icon");
        panel.Children.Add(pin);

        if (parts.Count == 0)
        {
            SetResourceReference(BackgroundProperty, "Brush.SurfaceAlt");
            SetResourceReference(BorderBrushProperty, "Brush.Border");
            pin.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
            var t = new TextBlock { Text = Loc.T("Not placed"), FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
            panel.Children.Add(t);
            Child = panel;
            return;
        }

        SetResourceReference(BackgroundProperty, "Brush.AccentSoft");
        SetResourceReference(BorderBrushProperty, "Brush.Accent");
        pin.SetResourceReference(TextBlock.ForegroundProperty, "Brush.AccentPressed");
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                var bar = new Border { Width = 1, Margin = new Thickness(7, 2, 7, 2) };
                bar.SetResourceReference(BackgroundProperty, "Brush.Accent");
                panel.Children.Add(bar);
            }
            if (!Compact)
            {
                var label = new TextBlock { Text = Loc.T(parts[i].Label), FontSize = size - 1.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                label.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
                panel.Children.Add(label);
            }
            var value = new TextBlock { Text = parts[i].Value, FontSize = size + 0.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            value.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            panel.Children.Add(value);
        }
        Child = panel;
    }
}
