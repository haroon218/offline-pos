using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.ViewModels;

public sealed partial class CartLine : ObservableObject
{
    public CartLine(Item item, decimal qty)
    {
        Item = item;
        _qty = qty;
    }

    public Item Item { get; }
    public string Name => Item.Name;
    public string Code => Item.Code;
    public string Unit => Item.Unit?.Symbol ?? "";
    public decimal Price => Item.SalePrice;
    public decimal MaxDiscount => Item.MaxDiscountPerUnit;
    public bool AllowDecimal => Item.Unit?.AllowDecimal == true;
    public decimal StockQty => Item.StockQty;
    /// <summary>How much + and − change the quantity: half for weighed or measured goods, one otherwise.</summary>
    public decimal Step => AllowDecimal && Unit != "g" ? 0.5m : 1m;
    /// <summary>Two letters for the round badge on the bill line.</summary>
    public string Initials
    {
        get
        {
            var words = Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).ToList();
            var s = words.Count >= 2 ? $"{words[0][0]}{words[1][0]}" : Name.Length >= 2 ? Name[..2] : Name;
            return s.ToUpperInvariant();
        }
    }
    public string PriceLine => DiscountPerUnit > 0 ? $"{Price:N2} × {Qty:0.###}  ·  less {DiscountPerUnit:N2} each" : $"{Price:N2} × {Qty:0.###}";

    [ObservableProperty] private int _index;
    [ObservableProperty] private decimal _qty;
    [ObservableProperty] private decimal _discountPerUnit;
    [ObservableProperty] private decimal _lineTotal;
    [ObservableProperty] private decimal _billShare;
    [ObservableProperty] private string? _warning;

    public decimal Gross => Money.Round(Qty * Price);
    public decimal TotalDiscount => Gross - LineTotal;
    public bool HasWarning => !string.IsNullOrEmpty(Warning);
    public string DiscountText => DiscountPerUnit > 0 ? $"−{DiscountPerUnit:N2}" : Item.MaxDiscountType == DiscountType.Unlimited ? "—" : MaxDiscount > 0 ? $"max {MaxDiscount:N2}" : "—";

    partial void OnQtyChanged(decimal value)
    {
        OnPropertyChanged(nameof(Gross));
        OnPropertyChanged(nameof(TotalDiscount));
        OnPropertyChanged(nameof(PriceLine));
    }

    partial void OnDiscountPerUnitChanged(decimal value)
    {
        OnPropertyChanged(nameof(DiscountText));
        OnPropertyChanged(nameof(PriceLine));
    }
    partial void OnLineTotalChanged(decimal value) => OnPropertyChanged(nameof(TotalDiscount));
    partial void OnWarningChanged(string? value) => OnPropertyChanged(nameof(HasWarning));
}

public sealed record HeldBill(DateTime At, Party? Customer, decimal BillDiscount, List<(Item Item, decimal Qty, decimal Discount)> Lines)
{
    public string WalkInName { get; init; } = "";
    public string ServiceText { get; init; } = "";
    public string ServiceNote { get; init; } = "";
    public string Title => $"{At:hh:mm tt} · {Lines.Count} item(s)" + (Customer != null ? $" · {Customer.Name}" : WalkInName.Length > 0 ? $" · {WalkInName}" : "");
    public decimal Amount => Lines.Sum(l => Money.Round(l.Qty * (l.Item.SalePrice - l.Discount))) - BillDiscount + (Ui.TryParseDecimal(ServiceText, out var s) ? s : 0);
}

public enum BannerKind { None, Info, Success, Warning, Error }

public sealed partial class PosViewModel : ViewModelBase
{
    private List<Item> _items = new();
    private Dictionary<string, Item> _byScan = new(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<CartLine> Lines { get; } = new();
    public ObservableCollection<Item> SearchResults { get; } = new();
    public ObservableCollection<HeldBill> HeldBills { get; } = new();

    [ObservableProperty] private string _searchText = "";

    /// <summary>What was searched or scanned and not found; offers to add it as a new item.</summary>
    [ObservableProperty] private string? _missingText;
    [ObservableProperty] private string? _missingMessage;

    private void OfferNewItem(string? text)
    {
        if (text != null && !Session.Can(Permission.AddItem)) text = null;
        MissingText = text;
        MissingMessage = text == null ? null : Loc.T($"No item found for \"{text}\".");
    }

    /// <summary>Adds an item without leaving the till, then puts it on the bill.</summary>
    [RelayCommand]
    private void AddNewItem()
    {
        var text = MissingText;
        if (text == null || !Session.Can(Permission.AddItem)) return;
        SearchText = "";
        var editor = new ItemEditorWindow(null, newText: text);
        if (Dialogs.ShowDialog(editor) == true && editor.SavedId is { } id)
        {
            ReloadItems();
            var item = _items.FirstOrDefault(i => i.Id == id);
            if (item is { StockQty: > 0 }) AddItem(item, 1);
            else if (item != null)
                ShowBanner($"\"{item.Name}\" was saved without stock. Add its stock before selling it.", BannerKind.Warning);
        }
        OfferNewItem(null);
        RequestFocus();
    }
    [ObservableProperty] private bool _isSearchOpen;
    [ObservableProperty] private Item? _selectedResult;
    [ObservableProperty] private CartLine? _selectedLine;
    [ObservableProperty] private Party? _customer;
    [ObservableProperty] private string _walkInName = "";
    public string NameHint => Loc.T(Customer == null ? "Customer name for the bill (optional)" : "Taken by (person sent, optional)");
    [ObservableProperty] private string _serviceText = "";
    [ObservableProperty] private string _serviceNote = "";

    public decimal ServiceCharge => Ui.TryParseDecimal(ServiceText, out var v) && v > 0 ? Money.Round(v) : 0;
    /// <summary>A bill can be items, service charges, or both.</summary>
    public bool HasBill => HasItems || ServiceCharge > 0;
    partial void OnServiceTextChanged(string value) => Recalculate();
    [ObservableProperty] private decimal _billDiscount;

    [ObservableProperty] private decimal _gross;
    [ObservableProperty] private decimal _lineDiscount;
    [ObservableProperty] private decimal _appliedBillDiscount;
    [ObservableProperty] private decimal _total;
    [ObservableProperty] private decimal _maxBillDiscount;
    [ObservableProperty] private decimal _qtyCount;
    [ObservableProperty] private string? _violations;

    [ObservableProperty] private string? _banner;
    [ObservableProperty] private BannerKind _bannerKind;

    [ObservableProperty] private Sale? _lastSale;
    [ObservableProperty] private bool _shiftOpen;
    [ObservableProperty] private string _shiftButtonText = "Open shift";

    public bool HasItems => Lines.Count > 0;
    public bool IsAdmin => Session.Can(Permission.OverrideDiscount);

    /// <summary>The "Open drawer" button shows only for admin and manager, and only when a cash drawer is set up.</summary>
    public bool CanOpenDrawer => Session.Can(Permission.OpenDrawer) && CashDrawer.Enabled;

    [RelayCommand]
    private void OpenDrawer()
    {
        var reason = Dialogs.PromptText(Loc.T("Open drawer"), Loc.T("Reason (for example: change for the customer)"));
        if (reason == null) return;
        try
        {
            AppHost.Audit.LogDrawerOpen(Session.Actor, reason);
            CashDrawer.OpenNow();
        }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }
    public string CustomerName => Customer?.Name ?? "Walk-in customer";
    public string? CustomerInfo => Customer == null ? "Cash sale" :
        $"{Customer.Phone}  ·  Balance {Customer.Balance:N2}" + (Customer.CreditLimit > 0 ? $" / limit {Customer.CreditLimit:N2}" : "");

    /// <summary>Raised when the view should put the cursor back in the scan box.</summary>
    public event EventHandler? FocusSearchRequested;
    /// <summary>Raised when the view should move focus into the search results.</summary>
    public event EventHandler? FocusResultsRequested;

    public PosViewModel()
    {
        Lines.CollectionChanged += (_, _) =>
        {
            for (int i = 0; i < Lines.Count; i++) Lines[i].Index = i + 1;
            OnPropertyChanged(nameof(HasItems));
            Recalculate();
        };
    }

    public override void OnActivated()
    {
        Session.RefreshShift();
        var requireShift = !string.Equals(Session.Setting(SettingKeys.RequireShiftForSales), "false", StringComparison.OrdinalIgnoreCase);
        ShiftOpen = Session.IsMyShift || !requireShift;
        ShiftButtonText = Session.OpenShift == null ? "Open shift" : "Take over shift";
        ReloadItems();
        if (!ShiftOpen)
        {
            ShowBanner(Session.OpenShift == null
                ? "No shift is open. Open a shift to start selling (Shift / Day Close)."
                : $"The shift is open in the name of {Session.OtherShiftOwner}. Take over the shift to start selling.", BannerKind.Warning);
            _shiftBanner = true;
        }
        else if (_shiftBanner || (Banner != null && BannerKind is BannerKind.Warning or BannerKind.Error && !HasItems))
        {
            // The shift was opened on another page: the old message no longer applies.
            ShowBanner(null, BannerKind.None);
            _shiftBanner = false;
        }
        // Customer balances may have changed (payments, other sales) while away from the till.
        if (Customer != null) Customer = AppHost.Parties.GetParty(Customer.Id);
        RequestFocus();
    }

    private void ReloadItems()
    {
        try
        {
            _items = AppHost.Catalog.GetItems();
            ApplyEdit();
            var map = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in _items)
            {
                map[i.Code] = i;
                if (!string.IsNullOrEmpty(i.Barcode)) map[i.Barcode] = i;
            }
            _byScan = map;
            // Refresh stock on lines already in the cart.
            foreach (var line in Lines)
            {
                var fresh = _items.FirstOrDefault(x => x.Id == line.Item.Id);
                if (fresh != null)
                {
                    line.Item.StockQty = fresh.StockQty;
                    line.Item.SalePrice = fresh.SalePrice;
                    line.Item.MaxDiscountType = fresh.MaxDiscountType;
                    line.Item.MaxDiscountValue = fresh.MaxDiscountValue;
                }
            }
            Recalculate();
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }

    private void RequestFocus() => FocusSearchRequested?.Invoke(this, EventArgs.Empty);

    private bool _shiftBanner;

    private void ShowBanner(string? text, BannerKind kind)
    {
        _shiftBanner = false;
        Banner = text == null ? null : Loc.T(text);
        BannerKind = text == null ? BannerKind.None : kind;
        if (kind == BannerKind.Error) SystemSounds.Beep.Play();
    }

    // ------------------------------------------------------------------
    // Search & scan
    // ------------------------------------------------------------------
    partial void OnSearchTextChanged(string value)
    {
        var t = value.Trim();
        // Clearing the box (after a scan) keeps the offer; typing something else replaces it.
        if (t.Length > 0) OfferNewItem(null);
        if (t.Length < 2 || t.Contains('*') && t.Split('*', 2)[1].Length < 2)
        {
            SearchResults.Clear();
            IsSearchOpen = false;
            return;
        }
        if (t.Contains('*')) t = t.Split('*', 2)[1].Trim();
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matches = _items
            .Where(i => i.Code.StartsWith(t, StringComparison.OrdinalIgnoreCase)
                        || (i.Barcode != null && i.Barcode.StartsWith(t, StringComparison.OrdinalIgnoreCase))
                        || words.All(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(i => i.Name.StartsWith(t, StringComparison.OrdinalIgnoreCase))
            .ThenBy(i => i.Name)
            .Take(40).ToList();
        SearchResults.Clear();
        foreach (var m in matches) SearchResults.Add(m);
        SelectedResult = SearchResults.FirstOrDefault();
        IsSearchOpen = SearchResults.Count > 0;
        if (SearchResults.Count == 0) OfferNewItem(t);
    }

    /// <summary>Enter in the scan box: exact barcode/code first, then the single/first search match.</summary>
    [RelayCommand]
    private void Submit()
    {
        var raw = SearchText.Trim();
        if (raw.Length == 0)
        {
            if (HasBill) Pay(null);
            return;
        }
        decimal qty = 1;
        var code = raw;
        var star = raw.IndexOf('*');
        if (star > 0 && Ui.TryParseDecimal(raw[..star], out var q) && q > 0)
        {
            qty = q;
            code = raw[(star + 1)..].Trim();
        }
        if (_byScan.TryGetValue(code, out var item))
        {
            AddItem(item, qty);
            return;
        }
        if (SearchResults.Count == 1)
        {
            AddItem(SearchResults[0], qty);
            return;
        }
        if (SearchResults.Count > 1)
        {
            IsSearchOpen = true;
            FocusResultsRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        // A scanned receipt (QR code or barcode of the invoice number) opens that invoice for returns.
        var sale = AppHost.Sales.FindByInvoiceNo(code);
        if (sale != null)
        {
            SearchText = "";
            if (Dialogs.Headless) return;
            if (Dialogs.ShowDialog(new Views.SaleDetailWindow(sale.Id)) == true)
            {
                ReloadItems();
                ShowBanner($"Return saved for {sale.InvoiceNo}. Stock updated.", BannerKind.Success);
            }
            RequestFocus();
            return;
        }
        SearchText = "";
        if (Session.Can(Permission.AddItem))
        {
            System.Media.SystemSounds.Beep.Play();
            OfferNewItem(code);
        }
        else ShowBanner($"No item found for \"{code}\".", BannerKind.Error);
    }

    public void PickResult(Item? item)
    {
        if (item == null) return;
        var raw = SearchText.Trim();
        decimal qty = 1;
        var star = raw.IndexOf('*');
        if (star > 0 && Ui.TryParseDecimal(raw[..star], out var q) && q > 0) qty = q;
        AddItem(item, qty);
    }

    [RelayCommand]
    private void CloseSearch()
    {
        IsSearchOpen = false;
        RequestFocus();
    }

    [RelayCommand]
    private void BrowseItems()
    {
        var picker = new ItemPickerWindow(SearchText, showStock: true);
        if (Dialogs.ShowDialog(picker) == true && picker.Selected != null)
        {
            var fresh = _items.FirstOrDefault(i => i.Id == picker.Selected.Id) ?? picker.Selected;
            AddItem(fresh, 1);
        }
        RequestFocus();
    }

    /// <summary>An item that was added without a price gets it the first time it is sold.</summary>
    private bool AskFirstPrice(Item item)
    {
        var price = Dialogs.PromptNumber("Set sale price", $"{item.Name} — price per {item.Unit?.Symbol}", null,
            "This item has no price yet. The price you enter is saved for next time.");
        if (price is not > 0)
        {
            ShowBanner($"\"{item.Name}\" has no sale price.", BannerKind.Error);
            return false;
        }
        try
        {
            AppHost.Catalog.SetFirstSalePrice(AppHost.Session.Actor, item.Id, price.Value);
            item.SalePrice = Money.Round(price.Value);
            return true;
        }
        catch (BusinessException ex)
        {
            // Priced on another screen meanwhile: take the saved price.
            var fresh = AppHost.Catalog.GetItem(item.Id);
            if (fresh is { SalePrice: > 0 })
            {
                item.SalePrice = fresh.SalePrice;
                return true;
            }
            ShowBanner(ex.Message, BannerKind.Error);
            return false;
        }
    }

    /// <summary>
    /// Stock entered with a zero cost gets its cost when it is sold. It can be skipped, so a customer is never kept
    /// waiting by someone who does not know the cost.
    /// </summary>
    private void AskMissingCost(Item item)
    {
        if (_editing != null || item.StockQty <= 0 || item.StockValue != 0) return;
        var cost = Dialogs.PromptNumber("Set cost price", $"{item.Name} — cost per {item.Unit?.Symbol}", null,
            "This stock has no cost price, so profit would be wrong. Enter what the shop paid, or press Cancel if you do not know.");
        if (cost is not > 0) return;
        if (cost > item.SalePrice &&
            !Dialogs.Confirm($"\"{item.Name}\" sale price {item.SalePrice:N2} is below its cost {cost:N2}. Continue anyway?")) return;
        try
        {
            AppHost.Catalog.SetMissingCost(Session.Actor, item.Id, cost.Value);
            item.StockValue = Money.Round(item.StockQty * cost.Value);
        }
        catch (BusinessException ex)
        {
            ShowBanner(ex.Message, BannerKind.Error);
        }
    }

    public void AddItem(Item item, decimal qty)
    {
        OfferNewItem(null);
        SearchText = "";
        IsSearchOpen = false;
        if (!ShiftOpen)
        {
            ShowBanner(Session.OpenShift == null ? "Open a shift before selling." : $"The shift is open in the name of {Session.OtherShiftOwner}. Take over the shift to start selling.", BannerKind.Error);
            RequestFocus();
            return;
        }
        if (item.Unit?.AllowDecimal != true && qty != decimal.Truncate(qty))
        {
            ShowBanner($"{item.Name} is sold in whole {item.Unit?.Name ?? "units"}.", BannerKind.Error);
            RequestFocus();
            return;
        }
        qty = Money.RoundQty(qty);
        // Less than one kg (litre, metre) left: put what is left on the bill instead of refusing.
        if (qty == 1 && item.Unit?.AllowDecimal == true && item.StockQty is > 0 and < 1 && Lines.All(l => l.Item.Id != item.Id))
            qty = item.StockQty;
        if (item.SalePrice <= 0 && !AskFirstPrice(item))
        {
            RequestFocus();
            return;
        }
        var existing = Lines.FirstOrDefault(l => l.Item.Id == item.Id);
        var inCart = existing?.Qty ?? 0;
        if (inCart + qty > item.StockQty)
        {
            ShowBanner(item.StockQty <= 0
                ? $"\"{item.Name}\" is out of stock."
                : $"Only {Ui.Qty(item.StockQty)} {item.Unit?.Symbol} of \"{item.Name}\" in stock ({Ui.Qty(inCart)} already in bill).", BannerKind.Error);
            RequestFocus();
            return;
        }
        if (existing == null) AskMissingCost(item);
        if (existing != null)
        {
            existing.Qty += qty;
            SelectedLine = existing;
            Lines.Move(Lines.IndexOf(existing), Lines.Count - 1);
        }
        else
        {
            var line = new CartLine(item, qty);
            line.PropertyChanged += LineChanged;
            Lines.Add(line);
            SelectedLine = line;
        }
        Recalculate();
        var remaining = item.StockQty - inCart - qty;
        if (item.ReorderLevel > 0 && remaining <= item.ReorderLevel)
            ShowBanner($"Low stock: {item.Name} will have {Ui.Qty(remaining)} {item.Unit?.Symbol} left (reorder level {Ui.Qty(item.ReorderLevel)}).", BannerKind.Warning);
        else
            ShowBanner(null, BannerKind.None);
        RequestFocus();
    }

    private void LineChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CartLine.Qty) or nameof(CartLine.DiscountPerUnit)) Recalculate();
    }

    // ------------------------------------------------------------------
    // Calculation
    // ------------------------------------------------------------------
    private bool _recalculating;

    private void Recalculate()
    {
        if (_recalculating) return;
        _recalculating = true;
        try
        {
            var inputs = Lines.Select(l => new CalcLineInput(l.Qty, l.Price, l.MaxDiscount, l.DiscountPerUnit, l.Name)).ToList();
            var r = SaleCalculator.Calculate(inputs, BillDiscount, overrideLimits: false);
            var problems = new List<string>(r.Violations);
            for (int i = 0; i < Lines.Count; i++)
            {
                var l = Lines[i];
                l.LineTotal = r.Lines[i].LineTotal;
                l.BillShare = r.Lines[i].BillShare;
                var stockQty = l.Item.StockQty;
                if (l.Qty <= 0) l.Warning = Loc.T("Quantity must be more than zero");
                else if (!l.AllowDecimal && l.Qty != decimal.Truncate(l.Qty)) l.Warning = Loc.T("Whole numbers only");
                else if (l.Qty > stockQty) l.Warning = Loc.T($"Only {Ui.Qty(stockQty)} in stock");
                else if (r.Lines[i].ExceedsLimit) l.Warning = Loc.T($"Max discount {l.MaxDiscount:N2}/unit");
                else l.Warning = null;
                if (l.Warning != null && !r.Lines[i].ExceedsLimit) problems.Add($"{l.Name}: {l.Warning}");
            }
            Gross = r.Gross;
            LineDiscount = r.LineDiscount;
            AppliedBillDiscount = r.BillDiscount;
            MaxBillDiscount = r.MaxBillDiscount;
            Total = r.Total + ServiceCharge;
            QtyCount = Lines.Sum(l => l.Qty);
            Violations = problems.Count == 0 ? null : string.Join("\n", problems.Distinct());
        }
        finally
        {
            _recalculating = false;
        }
    }

    partial void OnBillDiscountChanged(decimal value) => Recalculate();

    partial void OnCustomerChanged(Party? value)
    {
        OnPropertyChanged(nameof(CustomerName));
        OnPropertyChanged(nameof(CustomerInfo));
        OnPropertyChanged(nameof(NameHint));
    }

    // ------------------------------------------------------------------
    // Line commands
    // ------------------------------------------------------------------
    [RelayCommand]
    private void Increase(CartLine? line)
    {
        line ??= SelectedLine;
        if (line == null) return;
        if (line.Qty + line.Step > line.Item.StockQty)
        {
            ShowBanner($"Only {Ui.Qty(line.Item.StockQty)} of \"{line.Name}\" in stock.", BannerKind.Error);
            return;
        }
        line.Qty += line.Step;
        RequestFocus();
    }

    [RelayCommand]
    private void Decrease(CartLine? line)
    {
        line ??= SelectedLine;
        if (line == null) return;
        if (line.Qty <= line.Step) Remove(line);
        else line.Qty -= line.Step;
        RequestFocus();
    }

    [RelayCommand]
    private void Remove(CartLine? line)
    {
        line ??= SelectedLine;
        if (line == null) return;
        var idx = Lines.IndexOf(line);
        line.PropertyChanged -= LineChanged;
        Lines.Remove(line);
        SelectedLine = Lines.Count == 0 ? null : Lines[Math.Min(idx, Lines.Count - 1)];
        RequestFocus();
    }

    [RelayCommand]
    private void EditQty()
    {
        var line = SelectedLine;
        if (line == null) return;
        var v = Dialogs.PromptNumber("Quantity", $"{line.Name} ({line.Unit}) — in stock {Ui.Qty(line.Item.StockQty)}", line.Qty);
        if (v is > 0) line.Qty = Money.RoundQty(v.Value);
        RequestFocus();
    }

    [RelayCommand]
    private void EditLineDiscount()
    {
        var line = SelectedLine;
        if (line == null) return;
        if (line.MaxDiscount <= 0 && !IsAdmin)
        {
            ShowBanner($"\"{line.Name}\" cannot be discounted.", BannerKind.Error);
            RequestFocus();
            return;
        }
        var text = Dialogs.PromptText("Line discount",
            $"Discount per unit for {line.Name}. Price {line.Price:N2}, maximum {line.MaxDiscount:N2}.\nType an amount (e.g. 20) or a percent (e.g. 5%).",
            line.DiscountPerUnit > 0 ? line.DiscountPerUnit.ToString("0.##") : "");
        if (text == null)
        {
            RequestFocus();
            return;
        }
        if (!TryParseDiscount(text, line.Price, out var perUnit))
        {
            ShowBanner("Invalid discount.", BannerKind.Error);
        }
        else
        {
            line.DiscountPerUnit = Money.Round(perUnit);
            if (perUnit > line.MaxDiscount)
                ShowBanner($"Discount on \"{line.Name}\" is above the allowed maximum of {line.MaxDiscount:N2}.", BannerKind.Error);
        }
        RequestFocus();
    }

    [RelayCommand]
    private void EditBillDiscount()
    {
        if (!HasItems) return;
        var baseAmount = Gross - LineDiscount;
        var text = Dialogs.PromptText("Bill discount",
            $"Discount on the whole bill ({baseAmount:N2}). Maximum allowed: {MaxBillDiscount:N2}.\nType an amount (e.g. 50) or a percent (e.g. 2%).",
            BillDiscount > 0 ? BillDiscount.ToString("0.##") : "");
        if (text == null)
        {
            RequestFocus();
            return;
        }
        if (!TryParseDiscount(text, baseAmount, out var amount)) ShowBanner("Invalid discount.", BannerKind.Error);
        else
        {
            BillDiscount = Money.Round(amount);
            if (BillDiscount > MaxBillDiscount)
                ShowBanner($"Bill discount is above the allowed maximum of {MaxBillDiscount:N2}.", BannerKind.Error);
        }
        RequestFocus();
    }

    private static bool TryParseDiscount(string text, decimal basis, out decimal amount)
    {
        amount = 0;
        text = text.Trim();
        if (text.EndsWith('%'))
        {
            if (!Ui.TryParseDecimal(text.TrimEnd('%'), out var pct) || pct < 0 || pct > 100) return false;
            amount = Money.Round(basis * pct / 100m);
            return true;
        }
        return Ui.TryParseDecimal(text, out amount) && amount >= 0;
    }

    // ------------------------------------------------------------------
    // Customer, hold, clear
    // ------------------------------------------------------------------
    [RelayCommand]
    private void ChooseCustomer()
    {
        var w = new PartyPickerWindow(PartyType.Customer);
        if (Dialogs.ShowDialog(w) == true) Customer = w.Selected;
        RequestFocus();
    }

    [RelayCommand]
    private void ClearCustomer()
    {
        Customer = null;
        RequestFocus();
    }

    [RelayCommand]
    private void Hold()
    {
        if (!HasBill || _editing != null) return;
        HeldBills.Add(CurrentAsHeld());
        ResetCart();
        ShowBanner("Bill put on hold. Use Recall to bring it back.", BannerKind.Info);
    }

    [RelayCommand]
    private void Recall(HeldBill? bill)
    {
        if (_editing != null)
        {
            ShowBanner("Save or cancel the invoice edit first.", BannerKind.Warning);
            return;
        }
        bill ??= HeldBills.LastOrDefault();
        if (bill == null)
        {
            ShowBanner("No bills on hold.", BannerKind.Info);
            return;
        }
        if (HasBill)
        {
            if (!Dialogs.Confirm("Put the current bill on hold and recall the selected one?")) return;
            HeldBills.Add(CurrentAsHeld());
        }
        HeldBills.Remove(bill);
        ResetCart();
        Customer = bill.Customer;
        foreach (var (item, qty, disc) in bill.Lines)
        {
            var fresh = _items.FirstOrDefault(i => i.Id == item.Id) ?? item;
            var line = new CartLine(fresh, qty) { DiscountPerUnit = disc };
            line.PropertyChanged += LineChanged;
            Lines.Add(line);
        }
        BillDiscount = bill.BillDiscount;
        WalkInName = bill.WalkInName;
        ServiceText = bill.ServiceText;
        ServiceNote = bill.ServiceNote;
        Recalculate();
        ShowBanner(null, BannerKind.None);
        RequestFocus();
    }

    [RelayCommand]
    private void ClearBill()
    {
        if (HasBill && !Dialogs.Confirm("Remove all items from this bill?")) return;
        ResetCart();
        RequestFocus();
    }

    private HeldBill CurrentAsHeld() =>
        new(DateTime.Now, Customer, BillDiscount, Lines.Select(l => (l.Item, l.Qty, l.DiscountPerUnit)).ToList())
        { WalkInName = WalkInName, ServiceText = ServiceText, ServiceNote = ServiceNote };

    private void ResetCart()
    {
        foreach (var l in Lines) l.PropertyChanged -= LineChanged;
        Lines.Clear();
        Customer = null;
        BillDiscount = 0;
        WalkInName = ServiceText = ServiceNote = "";
        SearchText = "";
        Recalculate();
        EndEdit();
    }

    // ------------------------------------------------------------------
    // Payment
    // ------------------------------------------------------------------
    /// <param name="mode">"Cash", "Online" or "Credit" from the quick payment buttons; null opens on Cash.</param>
    [RelayCommand]
    private void Pay(string? mode)
    {
        Ui.CommitEdits();
        if (ServiceText.Trim().Length > 0 && (!Ui.TryParseDecimal(ServiceText, out var typed) || typed < 0))
        {
            ShowBanner("Service charges: enter a valid amount.", BannerKind.Error);
            return;
        }
        if (!HasBill)
        {
            ShowBanner("Scan an item first.", BannerKind.Info);
            RequestFocus();
            return;
        }
        Recalculate();
        bool overrideLimits = false;
        var stockProblem = Lines.FirstOrDefault(l => l.HasWarning && !l.Warning!.StartsWith("Max discount"));
        if (stockProblem != null)
        {
            ShowBanner($"{stockProblem.Name}: {stockProblem.Warning}", BannerKind.Error);
            RequestFocus();
            return;
        }
        if (Violations != null)
        {
            if (!IsAdmin)
            {
                Dialogs.Error(Violations, "Discount not allowed");
                RequestFocus();
                return;
            }
            if (!Dialogs.Confirm(Violations + "\n\nAs administrator you can override the discount limits. This will be recorded in the audit log.",
                    "Override discount limits?", "Override", "Cancel"))
            {
                RequestFocus();
                return;
            }
            overrideLimits = true;
        }

        // Totals with override recalculated the same way the service will.
        var calc = SaleCalculator.Calculate(Lines.Select(l => new CalcLineInput(l.Qty, l.Price, l.MaxDiscount, l.DiscountPerUnit, l.Name)).ToList(),
            BillDiscount, overrideLimits);
        if (!calc.IsValid)
        {
            Dialogs.Error(string.Join("\n", calc.Violations));
            return;
        }

        var payMode = Enum.TryParse<PayMode>(mode, out var pm) ? pm : PayMode.Cash;
        if (payMode == PayMode.Credit && Customer == null)
        {
            ShowBanner("Choose the customer first to sell on credit.", BannerKind.Warning);
            ChooseCustomer();
            if (Customer == null) { RequestFocus(); return; }
        }
        var payCustomer = CustomerForPayment();
        var payWin = new PaymentWindow(calc.Total + ServiceCharge, payCustomer, payMode);
        if (mode == null) PrefillEditPayment(payWin);
        if (Dialogs.ShowDialog(payWin) != true)
        {
            RequestFocus();
            return;
        }

        var req = new SaleRequest
        {
            CustomerId = Customer?.Id,
            BillDiscount = BillDiscount,
            OverrideDiscountLimit = overrideLimits,
            Lines = Lines.Select(l => new SaleLineRequest { ItemId = l.Item.Id, Qty = l.Qty, DiscountPerUnit = l.DiscountPerUnit }).ToList(),
            Payments = payWin.Payments,
            WalkInName = WalkInName, ServiceCharge = ServiceCharge, ServiceNote = ServiceNote
        };
        var previousBalance = payCustomer?.Balance;
        SaleResult? result = null;
        if (!Try(() => result = _editing == null ? AppHost.Sales.CompleteSale(Session.Actor, req)
                                                 : AppHost.Sales.CorrectSale(Session.Actor, _editing.Id, req)) || result == null)
        {
            ReloadItems();
            RequestFocus();
            return;
        }

        var sale = AppHost.Sales.GetSale(result.Sale.Id)!;
        CashDrawer.ForSale(sale);
        LastSale = sale;
        ResetCart();
        ReloadItems();

        if (payWin.PrintReceipt)
        {
            try
            {
                PrintService.PrintInvoice(sale, previousBalance, ask: false); // straight to the printer: the customer is waiting
            }
            catch (Exception ex)
            {
                Ui.LogError(ex);
                Dialogs.Warning("The sale was saved, but the receipt could not be printed:\n" + ex.Message +
                                "\n\nYou can reprint it from Sales & Returns.", "Printer problem");
            }
        }

        if (result.LowStockItems.Count > 0)
            ShowBanner("Low stock: " + string.Join(", ", result.LowStockItems.Select(i => $"{i.Name} ({Ui.Qty(i.StockQty)} left)")), BannerKind.Warning);
        else
            ShowBanner(sale.Change > 0 ? $"{sale.InvoiceNo} saved. Give change: {Ui.Money(sale.Change)}" : $"{sale.InvoiceNo} saved.", BannerKind.Success);
        RequestFocus();
    }

    [RelayCommand]
    private void ReprintLast()
    {
        if (LastSale == null) return;
        try
        {
            PrintService.PrintInvoice(LastSale, null, copy: true);
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
        RequestFocus();
    }

    [RelayCommand]
    private void OpenShift() => MainViewModel.Instance?.Navigate("shift");
}
