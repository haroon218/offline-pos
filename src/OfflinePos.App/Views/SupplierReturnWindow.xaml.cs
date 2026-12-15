using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

public sealed partial class SupplierReturnRow : ObservableObject
{
    public required Item Item { get; init; }
    public string StockText => $"{Item.StockQty:0.###} {Item.Unit?.Symbol}".Trim();
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Total))] private string _qtyText = "1";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Total))] private string _priceText = "";
    public decimal Total => Ui.TryParseDecimal(QtyText, out var q) && Ui.TryParseDecimal(PriceText, out var p) ? Money.Round(q * p) : 0;
}

/// <summary>Return goods to a supplier: opens the purchase bill when there is one, otherwise items are added by hand.</summary>
public partial class SupplierReturnWindow : Window
{
    private readonly ObservableCollection<SupplierReturnRow> _rows = new();
    private Party? _supplier;

    public SupplierReturnWindow()
    {
        InitializeComponent();
        Grid.ItemsSource = _rows;
        _rows.CollectionChanged += (_, _) => UpdateTotal();
        UpdateTotal();
        Loaded += (_, _) => PurchaseNoBox.Focus();
    }

    private void UpdateTotal()
    {
        var total = _rows.Sum(r => r.Total);
        TotalText.Text = Ui.Money(total);
        Refund.SetTotal(total, _supplier != null);
    }

    private void PurchaseNoBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OpenPurchase_Click(sender, e);
    }

    private void OpenPurchase_Click(object sender, RoutedEventArgs e)
    {
        var text = PurchaseNoBox.Text.Trim();
        if (text.Length == 0) { Dialogs.Error("Type the purchase number from the bill, e.g. PUR-000012."); return; }
        // "12" or "PUR-12" are fine too.
        var number = text.All(char.IsDigit) ? $"PUR-{int.Parse(text):000000}" : text.ToUpperInvariant();
        var target = AppHost.Documents.Find(number);
        if (target == null || target.Kind != DocKind.Purchase)
        {
            Dialogs.Error($"No purchase {number} was found. Check the number, or choose the supplier and add the items.");
            return;
        }
        Close();
        Dialogs.ShowDialog(new PurchaseDetailWindow(target.Id));
    }

    private void ChooseSupplier_Click(object sender, RoutedEventArgs e)
    {
        var w = new PartyPickerWindow(PartyType.Supplier);
        if (Dialogs.ShowDialog(w) != true || w.Selected == null) return;
        _supplier = w.Selected;
        SupplierText.Text = _supplier.Name;
        SupplierInfo.Text = _supplier.Balance > 0
            ? $"{Loc.T("You owe")} {Ui.Money(_supplier.Balance)}."
            : _supplier.Balance < 0 ? $"{Loc.T("Supplier owes you")} {Ui.Money(-_supplier.Balance)}." : Loc.T("Nothing owed either way.");
        UpdateTotal();
    }

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        var w = new ItemPickerWindow();
        if (Dialogs.ShowDialog(w) != true || w.Selected == null) return;
        var item = w.Selected;
        var existing = _rows.FirstOrDefault(r => r.Item.Id == item.Id);
        if (existing != null)
        {
            existing.QtyText = Ui.TryParseDecimal(existing.QtyText, out var q) ? (q + 1).ToString("0.###") : "1";
            Grid.SelectedItem = existing;
            return;
        }
        var cost = item.AverageCost > 0 ? item.AverageCost : item.LastPurchaseCost;
        var row = new SupplierReturnRow { Item = item, PriceText = cost.ToString("0.##") };
        row.PropertyChanged += (_, _) => UpdateTotal();
        _rows.Add(row);
        Grid.SelectedItem = row;
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SupplierReturnRow r) _rows.Remove(r);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Ui.CommitEdits();
        try
        {
            if (_supplier == null) throw new BusinessException("Choose the supplier the goods are going back to, or open the purchase bill.");
            if (_rows.Count == 0) throw new BusinessException("Add the items going back.");
            var lines = new List<PurchaseReturnLineRequest>();
            foreach (var r in _rows)
            {
                var q = Ui.ParseDecimal(r.QtyText, r.Item.Name + " qty");
                if (q <= 0) throw new BusinessException($"\"{r.Item.Name}\": enter the quantity going back.");
                if (q > r.Item.StockQty) throw new BusinessException($"\"{r.Item.Name}\": only {Ui.Qty(r.Item.StockQty)} in stock.");
                lines.Add(new PurchaseReturnLineRequest { ItemId = r.Item.Id, Qty = q, UnitPrice = Ui.ParseDecimal(r.PriceText, r.Item.Name + " price") });
            }
            var total = _rows.Sum(r => r.Total);
            var (refund, accountId) = Refund.Read();
            if (!Dialogs.Confirm($"Return {lines.Count} item(s) worth {Ui.Money(total)} to {_supplier.Name}?\nReason: {Refund.Reason}" +
                                 (refund > 0 ? $"\n{Ui.Money(refund)} received back." : "") +
                                 (total - refund > 0 ? $"\n{Ui.Money(total - refund)} deducted from the supplier's balance." : ""))) return;
            var ret = AppHost.Purchases.ReturnPurchase(AppHost.Session.Actor, new PurchaseReturnRequest
            {
                SupplierId = _supplier.Id, Lines = lines, RefundAmount = refund, RefundAccountId = accountId,
                Reason = Refund.ReasonForStorage(), Notes = Refund.Note
            });
            DialogResult = true;
            var full = AppHost.Purchases.GetPurchaseReturn(ret.Id);
            if (full != null) DocumentPreview.Show(SlipModels.FromPurchaseReturn(full));
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
