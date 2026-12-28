using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

public sealed partial class PurchaseEntryLine : ObservableObject
{
    public required Item Item { get; init; }
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LineTotal))] private string _qtyText = "1";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LineTotal), nameof(MarginText))] private string _costText = "0";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(MarginText))] private string _salePriceText = "0";

    public decimal Qty => Ui.TryParseDecimal(QtyText, out var v) ? v : 0;
    public decimal Cost => Ui.TryParseDecimal(CostText, out var v) ? v : 0;
    public decimal SalePrice => Ui.TryParseDecimal(SalePriceText, out var v) ? v : 0;
    public decimal LineTotal => Money.Round(Qty * Cost);

    // Place in the shop: starts as the item's place; a new one is saved with the purchase.
    [ObservableProperty] private string? _shelf;
    [ObservableProperty] private string? _row;
    [ObservableProperty] private string? _cabin;
    [ObservableProperty] private bool _placeChanged;

    public void InitPlace()
    {
        Shelf = Item.Shelf;
        Row = Item.Row;
        Cabin = Item.Cabin;
        PlaceChanged = false;
    }

    public void SetPlace(ItemPlace place)
    {
        Shelf = place.Shelf;
        Row = place.Row;
        Cabin = place.Cabin;
        PlaceChanged = !string.Equals(Shelf ?? "", Item.Shelf ?? "", StringComparison.Ordinal)
                       || !string.Equals(Row ?? "", Item.Row ?? "", StringComparison.Ordinal)
                       || !string.Equals(Cabin ?? "", Item.Cabin ?? "", StringComparison.Ordinal);
    }
    public string MarginText => SalePrice > 0 ? $"{(SalePrice - Cost) / SalePrice * 100:0.#}%" : "";
}

public partial class PurchaseEntryWindow : Window
{
    private readonly ObservableCollection<PurchaseEntryLine> _lines = new();
    internal IReadOnlyList<PurchaseEntryLine> Lines => _lines;
    public int? SavedPurchaseId { get; private set; }
    public bool WantsPutAwayList { get; private set; }
    private Party? _supplier;
    /// <summary>The paid amount follows the bill total until the user types their own.</summary>
    private bool _paidTyped;
    private bool _settingPaid;

    private readonly Purchase? _correcting;

    public PurchaseEntryWindow(Purchase? correcting = null)
    {
        InitializeComponent();
        Grid.ItemsSource = _lines;
        _lines.CollectionChanged += (_, _) => UpdateTotals();
        var accounts = AppHost.Accounts.GetAccounts();
        AccountBox.ItemsSource = accounts;
        AccountBox.SelectedItem = accounts.FirstOrDefault(a => a.IsSystem) ?? accounts.FirstOrDefault();
        PreviewKeyDown += Window_PreviewKeyDown;
        Closing += (_, e) =>
        {
            if (DialogResult != true && _lines.Count > 0 && !Dialogs.Headless && !Dialogs.Confirm("Discard this purchase?", "Close", "Discard", "Keep editing"))
                e.Cancel = true;
        };
        _correcting = correcting;
        if (correcting != null) Fill(correcting);
        UpdateTotals();
    }

    private void Fill(Purchase p)
    {
        Title = HeadingText.Text = Loc.T($"Edit purchase {p.PurchaseNo}");
        if (p.Supplier != null)
        {
            _supplier = AppHost.Parties.GetParty(p.Supplier.Id) ?? p.Supplier;
            SupplierText.Text = $"{_supplier.Name}  ·  balance {_supplier.Balance:N2}";
            ClearSupplier.Visibility = Visibility.Visible;
        }
        BillBox.Text = p.SupplierInvoiceNo ?? "";
        NotesBox.Text = p.Notes ?? "";
        DiscountBox.Text = p.Discount.ToString("0.##");
        ChargesBox.Text = p.OtherCharges.ToString("0.##");
        foreach (var l in p.Lines)
        {
            var item = AppHost.Catalog.GetItem(l.ItemId);
            if (item == null) continue;
            var line = new PurchaseEntryLine
            {
                Item = item, QtyText = Ui.Qty(l.Qty), CostText = l.UnitCost.ToString("0.####"), SalePriceText = item.SalePrice.ToString("0.##")
            };
            line.InitPlace();
            line.PropertyChanged += (_, _) => UpdateTotals();
            _lines.Add(line);
        }
        if (p.PaidAccountId != null)
            AccountBox.SelectedItem = ((IEnumerable<PaymentAccount>)AccountBox.ItemsSource).FirstOrDefault(a => a.Id == p.PaidAccountId);
        _paidTyped = true;
        SetPaid(p.PaidAmount);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F3: Find_Click(this, e); e.Handled = true; break;
            case Key.F4: Supplier_Click(this, e); e.Handled = true; break;
            case Key.F12: Save_Click(this, e); e.Handled = true; break;
        }
    }

    private void ScanBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var text = ScanBox.Text.Trim();
        if (text.Length == 0) return;
        // "50*FL03": quantity, star, then the code, barcode or name.
        decimal? qty = null;
        var star = System.Text.RegularExpressions.Regex.Match(text, @"^\s*(\d+(?:[.,]\d+)?)\s*\*\s*(.+)$");
        if (star.Success && Ui.TryParseDecimal(star.Groups[1].Value, out var q) && q > 0)
        {
            qty = q;
            text = star.Groups[2].Value.Trim();
        }
        var item = AppHost.Catalog.FindByScan(text);
        if (item == null)
        {
            var w = new ItemPickerWindow(text);
            if (Dialogs.ShowDialog(w) != true || w.Selected == null) return;
            item = AppHost.Catalog.GetItem(w.Selected.Id);
        }
        ScanBox.Clear();
        if (item != null) AddItem(item, qty); else ScanBox.Focus();
    }

    private void NewItem_Click(object sender, RoutedEventArgs e)
    {
        var w = new ItemEditorWindow(null, forPurchase: true);
        ScanBox.Clear();
        if (Dialogs.ShowDialog(w) == true && w.SavedId is { } id && AppHost.Catalog.GetItem(id) is { } item) AddItem(item);
        else ScanBox.Focus();
    }

    private void Find_Click(object sender, RoutedEventArgs e)
    {
        var w = new ItemPickerWindow(ScanBox.Text.Trim());
        ScanBox.Clear();
        if (Dialogs.ShowDialog(w) == true && w.Selected != null && AppHost.Catalog.GetItem(w.Selected.Id) is { } item) AddItem(item);
        else ScanBox.Focus();
    }

    /// <summary>Used by the self-test to fill the bill.</summary>
    internal void AddForCheck(Item item) => AddItem(item);

    /// <summary>
    /// Adds an item to the bill. A new line takes the cursor to its quantity box (then Enter → unit cost → sale price → scan).
    /// Scanning an item already on the bill adds one more (or the typed quantity) and stays ready for the next scan.
    /// </summary>
    private void AddItem(Item item, decimal? qty = null)
    {
        if (!item.IsActive)
        {
            Dialogs.Warning($"\"{item.Name}\" is inactive. Activate it in Items first.");
            ScanBox.Focus();
            return;
        }
        var existing = _lines.FirstOrDefault(l => l.Item.Id == item.Id);
        if (existing != null)
        {
            existing.QtyText = Ui.Qty(existing.Qty + (qty ?? 1));
            Grid.SelectedItem = existing;
            Grid.ScrollIntoView(existing);
            ScanBox.Focus();
            return;
        }
        var line = new PurchaseEntryLine
        {
            Item = item,
            QtyText = Ui.Qty(qty ?? 1),
            CostText = (item.LastPurchaseCost > 0 ? item.LastPurchaseCost : item.AverageCost).ToString("0.####"),
            SalePriceText = item.SalePrice.ToString("0.##")
        };
        line.InitPlace();
        line.PropertyChanged += (_, _) => UpdateTotals();
        _lines.Add(line);
        Grid.SelectedItem = line;
        Grid.ScrollIntoView(line);
        // A quantity typed with the code is already known: go straight to the rate.
        FocusCell(line, qty == null ? "QtyBox" : "CostBox");
    }

    private void FocusCell(PurchaseEntryLine line, string box)
    {
        Dispatcher.BeginInvoke(() =>
        {
            Grid.UpdateLayout();
            Grid.ScrollIntoView(line);
            if (Grid.ItemContainerGenerator.ContainerFromItem(line) is DataGridRow row && Ui.FindChild<TextBox>(row, box) is { } tb)
            {
                tb.Focus();
                Keyboard.Focus(tb);
                tb.SelectAll();
            }
            else ScanBox.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private string _qtyBefore = "";
    private void Qty_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => _qtyBefore = ((TextBox)sender).Text;

    /// <summary>Enter moves quantity → unit cost → sale price → back to scanning.</summary>
    private void Cell_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox tb || tb.DataContext is not PurchaseEntryLine line) return;
        e.Handled = true;
        if (tb.Name == "QtyBox")
        {
            // A barcode scanned while the cursor is in the quantity box: treat it as a scan, not as a quantity.
            var text = tb.Text.Trim();
            if (text.Length >= 8 && text.All(char.IsDigit) && AppHost.Catalog.FindByScan(text) is { } scanned)
            {
                line.QtyText = _qtyBefore;
                AddItem(scanned);
                return;
            }
            FocusCell(line, "CostBox");
        }
        else if (tb.Name == "CostBox") FocusCell(line, "PriceBox");
        else ScanBox.Focus();
    }

    /// <summary>Give the item a place in the shop (or change it) while receiving the goods.</summary>
    private void Place_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PurchaseEntryLine l) return;
        var place = PlaceDialog.Ask(l.Item.Name, l.Shelf, l.Row, l.Cabin);
        if (place != null) l.SetPlace(place);
        ScanBox.Focus();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PurchaseEntryLine l) _lines.Remove(l);
    }

    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && Grid.SelectedItem is PurchaseEntryLine l && Keyboard.FocusedElement is not TextBox)
        {
            _lines.Remove(l);
            e.Handled = true;
        }
    }

    private void Supplier_Click(object sender, RoutedEventArgs e)
    {
        var w = new PartyPickerWindow(PartyType.Supplier);
        if (Dialogs.ShowDialog(w) != true || w.Selected == null) return;
        _supplier = w.Selected;
        SupplierText.Text = $"{_supplier.Name}  ·  balance {_supplier.Balance:N2}";
        ClearSupplier.Visibility = Visibility.Visible;
        UpdateTotals();
    }

    private void ClearSupplier_Click(object sender, RoutedEventArgs e)
    {
        _supplier = null;
        SupplierText.Text = "Choose supplier";
        ClearSupplier.Visibility = Visibility.Collapsed;
        UpdateTotals();
    }

    private decimal SubTotal => _lines.Sum(l => l.LineTotal);
    private decimal Discount => Ui.TryParseDecimal(DiscountBox.Text, out var v) ? Money.Round(v) : 0;
    private decimal Charges => Ui.TryParseDecimal(ChargesBox.Text, out var v) ? Money.Round(v) : 0;
    private decimal Total => SubTotal - Discount + Charges;
    private decimal Paid => Ui.TryParseDecimal(PaidBox.Text, out var v) ? Money.Round(v) : 0;

    private void Totals_Changed(object sender, TextChangedEventArgs e) => UpdateTotals();

    private void Paid_Changed(object sender, TextChangedEventArgs e)
    {
        // The "0" set while the window is built is not something the user typed.
        if (!_settingPaid && IsLoaded) _paidTyped = true;
        UpdateTotals();
    }

    private void SetPaid(decimal amount)
    {
        _settingPaid = true;
        PaidBox.Text = Math.Max(0, amount).ToString("0.##");
        _settingPaid = false;
    }

    private void UpdateTotals()
    {
        if (CreditText == null || SubTotalText == null || TotalText == null || PaidBox == null) return;
        // Until the user types an amount: no supplier → paid in full (it must be); supplier → on credit, as before.
        if (!_paidTyped)
        {
            var target = _supplier == null ? Total : 0;
            if (Paid != target) SetPaid(target);
        }
        SubTotalText.Text = SubTotal.ToString("N2");
        TotalText.Text = Ui.Money(Total);
        var credit = Total - Paid;
        CreditText.Text = credit.ToString("N2");
        CreditText.Foreground = (System.Windows.Media.Brush)FindResource(credit < 0 || credit > 0 && _supplier == null ? "Brush.Danger" : "Brush.Text");
        CreditHint.Text = credit < 0 ? Loc.T("Paid is more than the bill total.")
            : credit > 0 && _supplier == null ? Loc.T("Choose a supplier to buy on credit, or pay the full amount.")
            : credit > 0 ? Loc.T($"{Ui.Money(credit)} will be added to what you owe {_supplier!.Name}.")
            : "";
        if (EmptyHint != null) EmptyHint.Visibility = _lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void PayFull_Click(object sender, RoutedEventArgs e)
    {
        _paidTyped = true;
        SetPaid(Total);
        UpdateTotals();
    }

    private void PayNone_Click(object sender, RoutedEventArgs e)
    {
        _paidTyped = true;
        SetPaid(0);
        UpdateTotals();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Ui.CommitEdits();
        try
        {
            if (_lines.Count == 0) throw new BusinessException("Add at least one item.");
            foreach (var l in _lines)
            {
                if (!Ui.TryParseDecimal(l.QtyText, out var q) || q <= 0) throw new BusinessException($"\"{l.Item.Name}\": enter a quantity greater than zero.");
                if (!Ui.TryParseDecimal(l.CostText, out var c) || c < 0) throw new BusinessException($"\"{l.Item.Name}\": enter a valid cost.");
                if (!Ui.TryParseDecimal(l.SalePriceText, out var sp) || sp < 0) throw new BusinessException($"\"{l.Item.Name}\": enter a valid sale price.");
                if (sp > 0 && sp < c &&
                    !Dialogs.Confirm($"\"{l.Item.Name}\" sale price {sp:N2} is below its cost {c:N2}. Continue anyway?")) return;
            }
            var req = new PurchaseRequest
            {
                SupplierId = _supplier?.Id,
                SupplierInvoiceNo = BillBox.Text.Trim(),
                Discount = Ui.ParseDecimal(DiscountBox.Text, "Discount"),
                OtherCharges = Ui.ParseDecimal(ChargesBox.Text, "Charges"),
                PaidAmount = Ui.ParseDecimal(PaidBox.Text, "Paid"),
                PaidAccountId = (AccountBox.SelectedItem as PaymentAccount)?.Id,
                Notes = NotesBox.Text.Trim(),
                Lines = _lines.Select(l => new PurchaseLineRequest
                {
                    ItemId = l.Item.Id, Qty = l.Qty, UnitCost = l.Cost,
                    NewSalePrice = l.SalePrice != l.Item.SalePrice ? l.SalePrice : null,
                    SetPlace = l.PlaceChanged, Shelf = l.Shelf, Row = l.Row, Cabin = l.Cabin
                }).ToList()
            };
            var p = _correcting == null
                ? AppHost.Purchases.CreatePurchase(AppHost.Session.Actor, req)
                : AppHost.Purchases.CorrectPurchase(AppHost.Session.Actor, _correcting.Id, req);
            SavedPurchaseId = p.Id;
            var unplaced = _lines.Count(l => string.IsNullOrWhiteSpace(l.Shelf) && string.IsNullOrWhiteSpace(l.Row) && string.IsNullOrWhiteSpace(l.Cabin));
            var msg = $"{p.PurchaseNo} saved. {p.Lines.Count} item(s), total {Ui.Money(p.Total)}." +
                      (p.CreditAmount > 0 ? $"\n{Ui.Money(p.CreditAmount)} added to the supplier's balance." : "") +
                      "\n\nPrint the put-away list to show where each item goes on the shelves." +
                      (unplaced > 0 ? $"\n{unplaced} item(s) have no place yet." : "");
            // Opened by the caller once this window is closed (a window owned by this one would close with it).
            WantsPutAwayList = Dialogs.Choose("Purchase saved", msg, "Close", "Print put-away list") == 0;
            try { DialogResult = true; }
            catch (InvalidOperationException) { Close(); } // shown without ShowDialog (smoke test)
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
