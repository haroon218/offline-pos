using System.Windows;
using System.Windows.Controls;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

public partial class ItemEditorWindow : Window
{
    private Item? _item;
    private readonly PlaceInputs _place;
    private readonly bool _forPurchase;

    /// <summary>Id of the item that was saved last (for callers that add it straight to a bill).</summary>
    public int? SavedId { get; private set; }

    /// <param name="forPurchase">Created from a purchase: the stock comes from the purchase, so no opening stock is asked.</param>
    /// <param name="newText">Added from the till: what was searched for, used as the name or barcode.</param>
    public ItemEditorWindow(int? itemId, bool forPurchase = false, string? newText = null)
    {
        _forPurchase = forPurchase;
        InitializeComponent();
        CategoryBox.ItemsSource = AppHost.Catalog.GetCategories();
        UnitBox.ItemsSource = AppHost.Catalog.GetUnits();
        if (itemId != null) _item = AppHost.Catalog.GetItem(itemId.Value);
        _place = new PlaceInputs(ShelfBox, RowBox, CabinBox);
        _place.Changed += UpdatePlacePreview;
        PlaceHint.Visibility = _place.HasLayout ? Visibility.Collapsed : Visibility.Visible;
        bool showCost = AppHost.Session.Can(Permission.ViewCostAndProfit);
        if (!showCost) CostBox.IsEnabled = false;
        LoadForm();
        if (itemId == null && newText != null)
        {
            // A long number with no spaces is a scanned barcode, anything else is the name.
            if (newText.Length >= 6 && newText.All(char.IsDigit)) BarcodeBox.Text = newText;
            else NameBox.Text = newText;
            OpeningLabel.Text = Loc.T("STOCK IN THE SHOP NOW");
            AddAnotherCheck.IsChecked = false;
            AddAnotherCheck.Visibility = Visibility.Collapsed;
        }
        Loaded += (_, _) => NameBox.Focus();
    }

    private void LoadForm()
    {
        if (_item == null)
        {
            Title = TitleText.Text = "New item";
            CodeBox.Text = AppHost.Catalog.SuggestCode();
            BarcodeBox.Text = NameBox.Text = NotesBox.Text = "";
            // The place is kept for "Add another": items are usually entered shelf by shelf.
            PriceBox.Text = CostBox.Text = DiscValueBox.Text = ReorderBox.Text = OpeningBox.Text = "";
            DiscTypeBox.SelectedIndex = (int)DiscountType.Unlimited;
            ActiveCheck.IsChecked = true;
            if (CategoryBox.SelectedIndex < 0) CategoryBox.SelectedIndex = 0;
            if (UnitBox.SelectedIndex < 0) UnitBox.SelectedIndex = 0;
            OpeningPanel.Visibility = _forPurchase ? Visibility.Collapsed : Visibility.Visible;
            StockBadge.Visibility = Visibility.Collapsed;
            AddAnotherCheck.Visibility = _forPurchase ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            Title = TitleText.Text = "Edit item";
            CodeBox.Text = _item.Code;
            BarcodeBox.Text = _item.Barcode ?? "";
            NameBox.Text = _item.Name;
            NotesBox.Text = _item.Notes ?? "";
            _place.Set(_item.Shelf, _item.Row, _item.Cabin);
            CategoryBox.SelectedItem = ((IEnumerable<Category>)CategoryBox.ItemsSource).FirstOrDefault(c => c.Id == _item.CategoryId);
            UnitBox.SelectedItem = ((IEnumerable<Unit>)UnitBox.ItemsSource).FirstOrDefault(u => u.Id == _item.UnitId);
            PriceBox.Text = _item.SalePrice.ToString("0.##");
            CostBox.Text = _item.AverageCost.ToString("0.####");
            DiscTypeBox.SelectedIndex = (int)_item.MaxDiscountType;
            DiscValueBox.Text = _item.MaxDiscountValue == 0 ? "" : _item.MaxDiscountValue.ToString("0.##");
            ReorderBox.Text = _item.ReorderLevel == 0 ? "" : _item.ReorderLevel.ToString("0.###");
            ActiveCheck.IsChecked = _item.IsActive;
            OpeningPanel.Visibility = Visibility.Collapsed;
            AddAnotherCheck.Visibility = Visibility.Collapsed;
            StockBadge.Visibility = Visibility.Visible;
            StockText.Text = $"{Ui.Qty(_item.StockQty)} {_item.Unit?.Symbol}";
            if (_item.StockQty > 0)
            {
                // Cost comes from purchases once there is stock.
                CostBox.IsEnabled = false;
                CostLabel.Text = "AVERAGE COST (from purchases)";
            }
        }
        UpdatePricing();
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            BarcodeBox.Text = AppHost.Catalog.GenerateBarcode();
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }

    private void UpdatePlacePreview()
    {
        if (PlacePreview == null) return;
        PlacePreview.Shelf = ShelfBox.Text;
        PlacePreview.Row = RowBox.Text;
        PlacePreview.Cabin = CabinBox.Text;
    }

    private void Pricing_Changed(object sender, TextChangedEventArgs e) => UpdatePricing();
    private void DiscType_Changed(object sender, SelectionChangedEventArgs e) => UpdatePricing();

    private void UpdatePricing()
    {
        if (MinPriceText == null || DiscTypeBox == null) return;
        DiscValueBox.IsEnabled = DiscTypeBox.SelectedIndex is (int)DiscountType.Fixed or (int)DiscountType.Percent;
        Ui.TryParseDecimal(PriceBox.Text, out var price);
        Ui.TryParseDecimal(CostBox.Text, out var cost);
        Ui.TryParseDecimal(DiscValueBox.Text, out var dv);
        var type = (DiscountType)Math.Max(0, DiscTypeBox.SelectedIndex);
        var max = Pricing.MaxDiscountPerUnit(price, type, dv);
        var min = price - max;
        MinPriceText.Text = price == 0
            ? "No price yet: it is asked the first time the item is sold."
            : type == DiscountType.Unlimited
            ? "Any discount can be given on this item."
            : type == DiscountType.None || dv == 0
            ? "Cashiers cannot give any discount on this item."
            : $"Cashiers can sell down to {Ui.Money(min)} (max {max:N2} off per unit).";
        if (cost > 0 && price > 0 && AppHost.Session.Can(Permission.ViewCostAndProfit))
        {
            var marginAtMin = min - cost;
            MarginText.Text = $"Profit at full price: {price - cost:N2} ({(price - cost) / price * 100:0.#}%)  ·  at minimum price: {marginAtMin:N2}";
            MarginText.Foreground = (System.Windows.Media.Brush)FindResource(marginAtMin < 0 ? "Brush.Danger" : "Brush.TextMuted");
        }
        else MarginText.Text = "";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            var input = new ItemInput
            {
                Id = _item?.Id ?? 0,
                Code = CodeBox.Text,
                Barcode = BarcodeBox.Text,
                Name = NameBox.Text,
                CategoryId = (CategoryBox.SelectedItem as Category)?.Id ?? 0,
                UnitId = (UnitBox.SelectedItem as Unit)?.Id ?? 0,
                SalePrice = Ui.ParseDecimal(PriceBox.Text, "Sale price"),
                CostPrice = Ui.ParseDecimal(CostBox.Text, "Cost price"),
                MaxDiscountType = (DiscountType)Math.Max(0, DiscTypeBox.SelectedIndex),
                MaxDiscountValue = Ui.ParseDecimal(DiscValueBox.Text, "Maximum discount"),
                ReorderLevel = Ui.ParseDecimal(ReorderBox.Text, "Reorder level"),
                OpeningQty = _item == null && !_forPurchase ? Ui.ParseDecimal(OpeningBox.Text, "Opening stock") : 0,
                IsActive = ActiveCheck.IsChecked == true,
                Notes = NotesBox.Text,
                Shelf = ShelfBox.Text,
                Row = RowBox.Text,
                Cabin = CabinBox.Text
            };
            // Changing the unit of an item that already has stock or history: ask how to convert the stock.
            if (_item != null && input.UnitId != _item.UnitId && UnitBox.SelectedItem is Unit newUnit && AppHost.Catalog.HasHistory(_item.Id))
            {
                var oldSym = _item.Unit?.Symbol ?? "";
                var f = Dialogs.PromptNumber("Change unit",
                    $"1 {oldSym} = how many {newUnit.Symbol}?", 1,
                    $"Current stock {Ui.Qty(_item.StockQty)} {oldSym} will be converted. Enter 1 if you are only correcting a wrong unit. " +
                    "Remember to set the sale price and reorder level for the new unit. Old invoices keep their unit and can still be returned.");
                if (f == null) return;
                input.UnitFactor = f.Value;
                if (f.Value != 1 && input.SalePrice == _item.SalePrice &&
                    !Dialogs.Confirm($"The sale price is still {input.SalePrice:N2} per {newUnit.Symbol}. Is that correct for the new unit?", "Check the price", "Yes, save", "No, let me fix it")) return;
            }
            if (input.SalePrice > 0 && input.CostPrice > input.SalePrice &&
                !Dialogs.Confirm("The cost price is higher than the sale price. Save anyway?")) return;
            if (input.OpeningQty > 0 && input.CostPrice == 0 && AppHost.Session.Can(Permission.ViewCostAndProfit) &&
                !Dialogs.Confirm("Opening stock has no cost price, so its value and profit will be wrong. Save anyway?")) return;
            SavedId = AppHost.Catalog.SaveItem(AppHost.Session.Actor, input).Id;
            if (_item == null && !_forPurchase && AddAnotherCheck.IsChecked == true)
            {
                var keepCat = CategoryBox.SelectedItem;
                var keepUnit = UnitBox.SelectedItem;
                LoadForm();
                CategoryBox.SelectedItem = keepCat;
                UnitBox.SelectedItem = keepUnit;
                NameBox.Focus();
                return;
            }
            DialogResult = true;
        }
        catch (BusinessException ex)
        {
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
