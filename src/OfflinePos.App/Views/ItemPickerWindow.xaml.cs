using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Views;

/// <summary>Search-and-pick dialog for items, used by POS, purchases, stock adjustments, labels and reports.</summary>
public partial class ItemPickerWindow : Window
{
    private readonly List<Item> _all;
    public Item? Selected { get; private set; }

    public ItemPickerWindow(string? initialSearch = null, bool showStock = true, bool includeInactive = false)
    {
        InitializeComponent();
        _all = AppHost.Catalog.GetItems(includeInactive: includeInactive);
        var cats = new List<Category> { new() { Id = 0, Name = "All categories" } };
        cats.AddRange(AppHost.Catalog.GetCategories());
        CategoryBox.ItemsSource = cats;
        CategoryBox.SelectedIndex = 0;
        SearchBox.Text = initialSearch ?? "";
        if (!showStock) Grid.Columns[3].Visibility = Visibility.Collapsed;
        Apply();
        Loaded += (_, _) => { SearchBox.Focus(); SearchBox.CaretIndex = SearchBox.Text.Length; };
    }

    private void Apply()
    {
        if (CountText == null) return;
        var t = SearchBox.Text.Trim();
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var cat = (CategoryBox.SelectedItem as Category)?.Id ?? 0;
        var list = _all.Where(i => (cat == 0 || i.CategoryId == cat) &&
                                   (t.Length == 0 || i.Code.Contains(t, StringComparison.OrdinalIgnoreCase)
                                    || (i.Barcode?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false)
                                    || words.All(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase))
                                    || (i.HasLocation && words.All(w => i.LocationText.Contains(w, StringComparison.OrdinalIgnoreCase)))))
            .ToList();
        Grid.ItemsSource = list;
        if (list.Count > 0) Grid.SelectedIndex = 0;
        CountText.Text = $"{list.Count} item(s)";
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => Apply();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => Apply();

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Choose();
            e.Handled = true;
        }
        else if (e.Key is Key.Down or Key.Up)
        {
            var count = Grid.Items.Count;
            if (count == 0) return;
            Grid.SelectedIndex = Math.Clamp(Grid.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, count - 1);
            Grid.ScrollIntoView(Grid.SelectedItem);
            e.Handled = true;
        }
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Choose();
            e.Handled = true;
        }
    }

    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Choose();
    private void Select_Click(object sender, RoutedEventArgs e) => Choose();

    private void Choose()
    {
        if (Grid.SelectedItem is not Item item) return;
        Selected = item;
        DialogResult = true;
    }
}
