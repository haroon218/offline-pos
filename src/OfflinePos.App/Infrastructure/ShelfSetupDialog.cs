using System.Windows;
using System.Windows.Controls;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// The shop layout: add many shelves at once ("A-H" with 5 rows and 20 cabins each) or edit one shelf.
/// What is saved here fills the shelf / row / cabin drop-downs of the item form and the purchase screen.
/// </summary>
public static class ShelfSetupDialog
{
    internal static Window? Last { get; private set; }

    /// <summary>Shows the dialog; true when something was saved.</summary>
    public static bool Show(ShopShelf? edit = null) => Build(edit).ShowDialog() == true;

    internal static Window Build(ShopShelf? edit)
    {
        var res = Application.Current;
        Style S(string k) => (Style)res.FindResource(k);
        bool isEdit = edit != null;
        var win = Dialogs.NewWindow(isEdit ? "Edit shelf" : "Set up shelves", 540);
        Last = win;
        var sp = new StackPanel { Margin = new Thickness(24, 22, 24, 22) };
        sp.Children.Add(new TextBlock { Text = isEdit ? $"Edit shelf {edit!.Name}" : "Set up shelves", Style = S("Text.H2") });
        sp.Children.Add(new TextBlock
        {
            Text = isEdit
                ? "Renaming a shelf moves every item on it to the new name."
                : "Add the shelves of the shop once. Their rows and cabins then fill the drop-downs in the item form and in purchases.",
            Style = S("Text.Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 16)
        });

        sp.Children.Add(new TextBlock { Text = isEdit ? "SHELF NAME" : "SHELF NAMES", Style = S("Text.Label") });
        var names = new TextBox { Name = "NamesBox", Text = edit?.Name ?? "", Tag = isEdit ? "" : "e.g.  A-H   or   1-10   or   A, B, Oil rack, Counter" };
        sp.Children.Add(names);
        if (!isEdit)
            sp.Children.Add(new TextBlock { Text = "A-H makes shelves A, B, C … H. Separate other names with commas.", Style = S("Text.Muted"), FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });

        var grid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        TextBox Num(int col, string label, string tip, int value, string name)
        {
            var p = new StackPanel();
            Grid.SetColumn(p, col);
            p.Children.Add(new TextBlock { Text = label, Style = S("Text.Label") });
            var tb = new TextBox { Name = name, Text = value.ToString(), Style = S("Input.Number"), ToolTip = tip };
            FocusBehavior.SetSelectAll(tb, true);
            p.Children.Add(tb);
            grid.Children.Add(p);
            return tb;
        }
        var rows = Num(0, "ROWS IN EACH SHELF", "Levels from top to bottom, numbered 1, 2, 3 … (0 = no rows)", edit?.Rows ?? 5, "RowsBox");
        var cabins = Num(2, "CABINS IN EACH ROW", "Boxes or drawers in a row, numbered 1, 2, 3 … (0 = no cabins)", edit?.Cabins ?? 10, "CabinsBox");
        sp.Children.Add(grid);

        TextBox? notes = null;
        CheckBox? active = null;
        if (isEdit)
        {
            sp.Children.Add(new TextBlock { Text = "NOTES", Style = S("Text.Label"), Margin = new Thickness(0, 14, 0, 5) });
            notes = new TextBox { Text = edit!.Notes ?? "", MaxLength = 200 };
            sp.Children.Add(notes);
            active = new CheckBox { Content = "Active (shown in the drop-downs)", IsChecked = edit.IsActive, Margin = new Thickness(0, 12, 0, 0) };
            sp.Children.Add(active);
        }

        var preview = new Border { Background = (System.Windows.Media.Brush)res.FindResource("Brush.AccentSoft"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 16, 0, 0) };
        var previewText = new TextBlock { TextWrapping = TextWrapping.Wrap, Name = "PreviewText" };
        preview.Child = previewText;
        sp.Children.Add(preview);
        var error = new TextBlock { Foreground = (System.Windows.Media.Brush)res.FindResource("Brush.Danger"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        sp.Children.Add(error);

        int Int(TextBox t) => int.TryParse(t.Text.Trim(), out var v) ? v : -1;
        void Update()
        {
            try
            {
                var list = isEdit ? new List<string> { names.Text.Trim() } : ShopLocation.ParseNames(names.Text);
                var r = Int(rows);
                var c = Int(cabins);
                var shown = list.Count <= 12 ? string.Join(", ", list) : string.Join(", ", list.Take(10)) + $" … {list[^1]}";
                r = Math.Max(r, 0);
                c = Math.Max(c, 0);
                previewText.Text = list.Count == 0 || list[0].Length == 0
                    ? Loc.T("Type the shelf names above.")
                    : Loc.T((isEdit ? $"Shelf {list[0]}" : $"{list.Count} shelves: {shown}") +
                            $"\nEach with {r} rows × {c} cabins = {Math.Max(r, 1) * Math.Max(c, 1)} places.");
                error.Visibility = Visibility.Collapsed;
            }
            catch (BusinessException ex)
            {
                previewText.Text = "";
                error.Text = Loc.T(ex.Message);
                error.Visibility = Visibility.Visible;
            }
        }
        names.TextChanged += (_, _) => Update();
        rows.TextChanged += (_, _) => Update();
        cabins.TextChanged += (_, _) => Update();
        Update();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(new Button { Content = "Cancel", Style = S("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) });
        var save = new Button { Content = isEdit ? "Save shelf" : "Add shelves", Style = S("Btn.Primary"), IsDefault = true, MinWidth = 130, Name = "SaveButton" };
        save.Click += (_, _) =>
        {
            try
            {
                var r = Int(rows);
                var c = Int(cabins);
                if (r < 0) throw new BusinessException("Rows must be between 0 and 50.");
                if (c < 0) throw new BusinessException("Cabins per row must be between 0 and 200.");
                var actor = AppHost.Session.Actor;
                if (isEdit)
                    AppHost.Catalog.SaveShopShelf(actor, new ShopShelf
                    {
                        Id = edit!.Id, Name = names.Text, Rows = r, Cabins = c, Notes = notes?.Text, IsActive = active?.IsChecked == true
                    });
                else
                {
                    var (added, skipped) = AppHost.Catalog.AddShopShelves(actor, names.Text, r, c);
                    if (skipped.Count > 0)
                        Dialogs.Info($"{added} shelves added. Already there, left as they were: {string.Join(", ", skipped)}");
                }
                try { win.DialogResult = true; }
                catch (InvalidOperationException) { win.Close(); } // shown without ShowDialog (smoke test)
            }
            catch (BusinessException ex)
            {
                error.Text = Loc.T(ex.Message);
                error.Visibility = Visibility.Visible;
            }
        };
        buttons.Children.Add(save);
        sp.Children.Add(buttons);
        win.Content = sp;
        win.Loaded += (_, _) => { names.Focus(); names.SelectAll(); };
        return win;
    }
}
