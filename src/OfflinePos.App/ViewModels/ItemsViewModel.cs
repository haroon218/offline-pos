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
using OfflinePos.Core.Services;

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

    // ---------- Shelves ----------
    /// <summary>Shelf filter for the items list: "All shelves", each shelf, then "Not placed".</summary>
    public ObservableCollection<ShelfSummary> ShelfFilters { get; } = new();
    [ObservableProperty] private ShelfSummary? _shelfFilter;
    public ObservableCollection<ShelfSummary> Shelves { get; } = new();
    public ObservableCollection<Item> ShelfItems { get; } = new();
    [ObservableProperty] private ShelfSummary? _selectedShelf;
    public bool HasShelves => Shelves.Count > 0;
    private static readonly ShelfSummary AllShelves = new("*", 0, 0, 0, 0, 0) { Label = "All shelves" };
    public bool ShowCost => Session.Can(Permission.ViewCostAndProfit);

    public override void OnActivated() => Reload();

    [RelayCommand]
    private void Reload()
    {
        Try(() =>
        {
            var keepCat = CategoryFilter?.Id ?? 0;
            var keepShelf = ShelfFilter?.Shelf;
            var keepSelectedShelf = SelectedShelf?.Shelf;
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
            var shelves = AppHost.Catalog.GetShelves();
            Shelves.Clear();
            foreach (var sh in shelves) Shelves.Add(sh);
            OnPropertyChanged(nameof(HasShelves));
            ShelfFilters.Clear();
            ShelfFilters.Add(AllShelves);
            foreach (var sh in shelves) ShelfFilters.Add(sh);
            ShelfFilter = ShelfFilters.FirstOrDefault(f => string.Equals(f.Shelf, keepShelf, StringComparison.OrdinalIgnoreCase)) ?? AllShelves;
            SelectedShelf = Shelves.FirstOrDefault(f => string.Equals(f.Shelf, keepSelectedShelf, StringComparison.OrdinalIgnoreCase)) ?? Shelves.FirstOrDefault();
            _reloading = false;
            LoadShelfItems();
            Apply();
        });
    }

    private void Apply()
    {
        var t = Search.Trim();
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var cat = CategoryFilter?.Id ?? 0;
        var shelf = ShelfFilter is { } f && f != AllShelves ? f.Shelf : null;
        var list = _all.Where(i => (ShowInactive || i.IsActive)
                                   && (cat == 0 || i.CategoryId == cat)
                                   && (shelf == null || string.Equals((i.Shelf ?? "").Trim(), shelf, StringComparison.OrdinalIgnoreCase))
                                   && (!LowStockOnly || i.IsLowStock)
                                   && (t.Length == 0 || i.Code.Contains(t, StringComparison.OrdinalIgnoreCase)
                                       || (i.Barcode?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false)
                                       || words.All(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase))
                                       || (i.HasLocation && words.All(w => i.LocationText.Contains(w, StringComparison.OrdinalIgnoreCase)))));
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
    partial void OnShelfFilterChanged(ShelfSummary? value)
    {
        if (!_reloading) Apply();
    }

    partial void OnSelectedShelfChanged(ShelfSummary? value)
    {
        OnPropertyChanged(nameof(CanEditShelf));
        if (!_reloading) LoadShelfItems();
    }

    public bool CanEditShelf => SelectedShelf is { IsUnplaced: false };

    [RelayCommand]
    private void SetupShelves()
    {
        if (!Session.Can(Permission.ManageItems)) { Dialogs.Error("Only an administrator or manager can set up shelves."); return; }
        if (ShelfSetupDialog.Show()) Reload();
    }

    [RelayCommand]
    private void EditShelf()
    {
        if (SelectedShelf is not { IsUnplaced: false } sel) return;
        if (!Session.Can(Permission.ManageItems)) { Dialogs.Error("Only an administrator or manager can change shelves."); return; }
        // A shelf typed on items but not in the layout yet is added to the layout when saved.
        var def = AppHost.Catalog.GetShopShelves(includeInactive: true).FirstOrDefault(x => x.Id == sel.LayoutId)
                  ?? new ShopShelf { Name = sel.Shelf, Rows = sel.Rows, Cabins = sel.Cabins, IsActive = true };
        if (!ShelfSetupDialog.Show(def)) return;
        var renamedTo = def.Id == 0 ? sel.Shelf : AppHost.Catalog.GetShopShelves(includeInactive: true).FirstOrDefault(x => x.Id == def.Id)?.Name;
        Reload();
        SelectedShelf = Shelves.FirstOrDefault(x => string.Equals(x.Shelf, renamedTo, StringComparison.OrdinalIgnoreCase)) ?? SelectedShelf;
    }

    private void LoadShelfItems()
    {
        ShelfItems.Clear();
        if (SelectedShelf == null) return;
        foreach (var i in AppHost.Catalog.GetItemsOnShelf(SelectedShelf.Shelf)) ShelfItems.Add(i);
    }

    [RelayCommand]
    private void PrintShelf()
    {
        if (SelectedShelf == null) return;
        ReportWindow.Show(new ReportParameters
        {
            Kind = ReportKind.ShelfCountSheet,
            Shelf = SelectedShelf.IsUnplaced ? Core.Reports.ReportService.NotPlaced : SelectedShelf.Shelf
        });
    }

    [RelayCommand]
    private void ShelfLabels()
    {
        if (ShelfItems.Count == 0) return;
        Dialogs.ShowDialog(new LabelPrintWindow(ShelfItems.ToList()));
    }
    partial void OnShowInactiveChanged(bool value) => Apply();

    public bool CanSetPrices => Session.Can(Permission.ManageItems) && Session.Can(Permission.ViewCostAndProfit);

    [RelayCommand]
    private void SetPrices()
    {
        if (!CanSetPrices) return;
        var w = new Views.BulkPriceWindow();
        Dialogs.ShowDialog(w);
        if (w.Saved) Reload();
    }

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
