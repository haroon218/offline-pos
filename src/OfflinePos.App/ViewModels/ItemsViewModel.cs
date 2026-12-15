using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.ViewModels;

public sealed partial class ItemsViewModel : ViewModelBase
{
    private List<Item> _all = new();

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Category? _categoryFilter;
    [ObservableProperty] private bool _lowStockOnly;
    [ObservableProperty] private bool _showInactive;
    [ObservableProperty] private Item? _selected;
    [ObservableProperty] private int _tab;
    [ObservableProperty] private int _lowStockCount;
    [ObservableProperty] private decimal _stockValue;
    [ObservableProperty] private Category? _selectedCategory;
    [ObservableProperty] private Unit? _selectedUnit;

    public ObservableCollection<Item> Items { get; } = new();
    public ObservableCollection<Category> CategoryFilters { get; } = new();
    public ObservableCollection<Category> Categories { get; } = new();
    public ObservableCollection<Unit> Units { get; } = new();
    public bool ShowCost => Session.Can(Permission.ViewCostAndProfit);

    public override void OnActivated() => Reload();

    [RelayCommand]
    private void Reload()
    {
        Try(() =>
        {
            var keepCat = CategoryFilter?.Id ?? 0;
            _reloading = true;
            Categories.Clear();
            foreach (var c in AppHost.Catalog.GetCategories(includeInactive: true)) Categories.Add(c);
            Units.Clear();
            foreach (var u in AppHost.Catalog.GetUnits(includeInactive: true)) Units.Add(u);
            CategoryFilters.Clear();
            CategoryFilters.Add(new Category { Id = 0, Name = "All categories" });
            foreach (var c in Categories.Where(c => c.IsActive)) CategoryFilters.Add(c);
            _all = AppHost.Catalog.GetItems(includeInactive: true);
            LowStockCount = _all.Count(i => i.IsLowStock);
            StockValue = _all.Sum(i => i.StockValue);
            _reloading = true;
            CategoryFilter = CategoryFilters.FirstOrDefault(c => c.Id == keepCat) ?? CategoryFilters[0];
            _reloading = false;
            Apply();
        });
    }

    private void Apply()
    {
        var t = Search.Trim();
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var cat = CategoryFilter?.Id ?? 0;
        var list = _all.Where(i => (ShowInactive || i.IsActive)
                                   && (cat == 0 || i.CategoryId == cat)
                                   && (!LowStockOnly || i.IsLowStock)
                                   && (t.Length == 0 || i.Code.Contains(t, StringComparison.OrdinalIgnoreCase)
                                       || (i.Barcode?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false)
                                       || words.All(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase))));
        Items.Clear();
        foreach (var i in list) Items.Add(i);
    }

    partial void OnSearchChanged(string value) => Apply();
    private bool _reloading;
    partial void OnCategoryFilterChanged(Category? value)
    {
        if (!_reloading) Apply();
    }
    partial void OnLowStockOnlyChanged(bool value) => Apply();
    partial void OnShowInactiveChanged(bool value) => Apply();

    [RelayCommand]
    private void Import()
    {
        if (!Session.Can(Permission.ManageParties)) { Dialogs.Error("Only an administrator or manager can import from Excel."); return; }
        Dialogs.ShowDialog(new ImportWindow());
        Reload();
    }

    [RelayCommand]
    private void Add()
    {
        var w = new ItemEditorWindow(null);
        Dialogs.ShowDialog(w);
        Reload();
    }

    [RelayCommand]
    private void Edit(Item? item)
    {
        item ??= Selected;
        if (item == null) return;
        var w = new ItemEditorWindow(item.Id);
        if (Dialogs.ShowDialog(w) == true) Reload();
    }

    [RelayCommand]
    private void Labels(Item? item)
    {
        var list = item != null ? new List<Item> { item } : Items.ToList();
        if (list.Count == 0) return;
        var w = new LabelPrintWindow(list);
        Dialogs.ShowDialog(w);
    }

    [RelayCommand]
    private void Adjust(Item? item)
    {
        item ??= Selected;
        if (item == null) return;
        var w = new StockAdjustmentWindow(item);
        if (Dialogs.ShowDialog(w) == true) Reload();
    }

    [RelayCommand]
    private void Ledger(Item? item)
    {
        item ??= Selected;
        if (item == null) return;
        ReportWindow.Show(new ReportParameters { Kind = ReportKind.ItemLedger, ItemId = item.Id, From = DateTime.Today.AddMonths(-3), To = DateTime.Today });
    }

    // ---------- Categories ----------
    [RelayCommand]
    private void AddCategory()
    {
        var name = Dialogs.PromptText("New category", "Category name");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Try(() => AppHost.Catalog.SaveCategory(Session.Actor, new Category { Name = name, IsActive = true }))) Reload();
    }

    [RelayCommand]
    private void RenameCategory(Category? c)
    {
        c ??= SelectedCategory;
        if (c == null) return;
        var name = Dialogs.PromptText("Rename category", "Category name", c.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Try(() => AppHost.Catalog.SaveCategory(Session.Actor, new Category { Id = c.Id, Name = name, Description = c.Description, IsActive = c.IsActive }))) Reload();
    }

    [RelayCommand]
    private void ToggleCategory(Category? c)
    {
        c ??= SelectedCategory;
        if (c == null) return;
        if (Try(() => AppHost.Catalog.SaveCategory(Session.Actor, new Category { Id = c.Id, Name = c.Name, Description = c.Description, IsActive = !c.IsActive }))) Reload();
    }

    // ---------- Units ----------
    [RelayCommand]
    private void AddUnit() => EditUnitInternal(new Unit { IsActive = true });

    [RelayCommand]
    private void EditUnit(Unit? u)
    {
        u ??= SelectedUnit;
        if (u != null) EditUnitInternal(new Unit { Id = u.Id, Name = u.Name, Symbol = u.Symbol, AllowDecimal = u.AllowDecimal, IsActive = u.IsActive });
    }

    private void EditUnitInternal(Unit unit)
    {
        var win = Dialogs.NewWindow(unit.Id == 0 ? "New unit" : "Edit unit", 400);
        var sp = new StackPanel { Margin = new Thickness(24) };
        sp.Children.Add(new TextBlock { Text = unit.Id == 0 ? "New unit" : "Edit unit", Style = (Style)Application.Current.FindResource("Text.H2"), Margin = new Thickness(0, 0, 0, 14) });
        sp.Children.Add(new TextBlock { Text = "NAME (e.g. Kilogram)", Style = (Style)Application.Current.FindResource("Text.Label") });
        var name = new TextBox { Text = unit.Name };
        sp.Children.Add(name);
        sp.Children.Add(new TextBlock { Text = "SYMBOL (e.g. kg)", Style = (Style)Application.Current.FindResource("Text.Label"), Margin = new Thickness(0, 12, 0, 5) });
        var symbol = new TextBox { Text = unit.Symbol };
        sp.Children.Add(symbol);
        var dec = new CheckBox { Content = "Allow decimal quantities (e.g. 1.250 kg)", IsChecked = unit.AllowDecimal, Margin = new Thickness(0, 14, 0, 0) };
        sp.Children.Add(dec);
        var active = new CheckBox { Content = "Active", IsChecked = unit.IsActive, Margin = new Thickness(0, 8, 0, 0) };
        sp.Children.Add(active);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "Cancel", Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Content = "Save", Style = (Style)Application.Current.FindResource("Btn.Primary"), IsDefault = true, MinWidth = 90 };
        save.Click += (_, _) =>
        {
            unit.Name = name.Text;
            unit.Symbol = symbol.Text;
            unit.AllowDecimal = dec.IsChecked == true;
            unit.IsActive = active.IsChecked == true;
            if (Try(() => AppHost.Catalog.SaveUnit(Session.Actor, unit))) { win.DialogResult = true; }
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        sp.Children.Add(buttons);
        win.Content = sp;
        win.Loaded += (_, _) => name.Focus();
        if (win.ShowDialog() == true) Reload();
    }
}
