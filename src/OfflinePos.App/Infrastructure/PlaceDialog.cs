using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OfflinePos.Core.Common;

namespace OfflinePos.App.Infrastructure;

/// <summary>The place an item is given in the shop: shelf, row and cabin (each may be empty).</summary>
public sealed record ItemPlace(string? Shelf, string? Row, string? Cabin)
{
    public string Text => ShopLocation.Format(Shelf, Row, Cabin);
}

/// <summary>A small dialog to choose an item's shelf, row and cabin, with places already in use as suggestions.</summary>
public static class PlaceDialog
{
    /// <summary>Built by <see cref="Ask"/>; tests and screenshots set the boxes and press Save through it.</summary>
    internal static Window? Last { get; private set; }

    /// <returns>The chosen place, or null when cancelled.</returns>
    public static ItemPlace? Ask(string itemName, string? shelf, string? row, string? cabin, bool show = true)
    {
        var win = Build(itemName, shelf, row, cabin, out var result);
        if (!show) return null;
        return win.ShowDialog() == true ? result() : null;
    }

    internal static Window Build(string itemName, string? shelf, string? row, string? cabin, out Func<ItemPlace?> result)
    {
        var win = Dialogs.NewWindow("Place in shop", 520);
        Last = win;
        var res = Application.Current;
        var sp = new StackPanel { Margin = new Thickness(24, 22, 24, 22) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var preview = new LocationBadge { Large = true, ShowEmpty = true, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(preview, Dock.Right);
        head.Children.Add(preview);
        head.Children.Add(new TextBlock { Text = "Place in shop", Style = (Style)res.FindResource("Text.H2"), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        sp.Children.Add(new TextBlock { Text = itemName, Style = (Style)res.FindResource("Text.Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 16) });

        var grid = new Grid();
        for (int i = 0; i < 5; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 1 ? new GridLength(12) : new GridLength(1, GridUnitType.Star) });
        ComboBox Box(int col, string label, string name)
        {
            var p = new StackPanel();
            Grid.SetColumn(p, col);
            p.Children.Add(new TextBlock { Text = label, Style = (Style)res.FindResource("Text.Label") });
            var cb = new ComboBox { Name = name };
            p.Children.Add(cb);
            grid.Children.Add(p);
            return cb;
        }
        var shelfBox = Box(0, "SHELF", "ShelfBox");
        var rowBox = Box(2, "ROW", "RowBox");
        var cabinBox = Box(4, "CABIN / BOX", "CabinBox");
        sp.Children.Add(grid);
        var inputs = new PlaceInputs(shelfBox, rowBox, cabinBox);
        void Update()
        {
            preview.Shelf = inputs.Shelf;
            preview.Row = inputs.Row;
            preview.Cabin = inputs.Cabin;
        }
        inputs.Changed += Update;
        inputs.Set(shelf, row, cabin);
        Update();
        if (!inputs.HasLayout)
            sp.Children.Add(new TextBlock
            {
                Text = "No shelves set up yet. Add them once in Items & Stock → Shelves → Set up shelves, then pick them here. You can also type a new place.",
                Style = (Style)res.FindResource("Text.Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
            });

        var error = new TextBlock { Foreground = (System.Windows.Media.Brush)res.FindResource("Brush.Danger"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        sp.Children.Add(error);
        sp.Children.Add(new TextBlock
        {
            Text = "Saved to the item together with the purchase. Leave all three empty to remove the place.",
            Style = (Style)res.FindResource("Text.Muted"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0)
        });

        ItemPlace? chosen = null;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)res.FindResource("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = "Use this place", Style = (Style)res.FindResource("Btn.Primary"), IsDefault = true, MinWidth = 130, Name = "SaveButton" };
        save.Click += (_, _) =>
        {
            try
            {
                chosen = new ItemPlace(ShopLocation.Clean(inputs.Shelf, "Shelf"), ShopLocation.Clean(inputs.Row, "Row"), ShopLocation.Clean(inputs.Cabin, "Cabin"));
                try { win.DialogResult = true; }
                catch (InvalidOperationException) { win.Close(); } // shown without ShowDialog (smoke test)
            }
            catch (BusinessException ex)
            {
                error.Text = Loc.T(ex.Message);
                error.Visibility = Visibility.Visible;
            }
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        sp.Children.Add(buttons);
        win.Content = sp;
        win.Loaded += (_, _) => shelfBox.Focus();
        result = () => chosen;
        return win;
    }
}
