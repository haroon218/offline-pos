using OfflinePos.App.Printing;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

public sealed partial class PurchaseReturnRow : ObservableObject
{
    public required PurchaseLine Line { get; init; }
    [ObservableProperty] private string _qtyText = "";
    [ObservableProperty] private string _priceText = "";
    public decimal Remaining => Line.Qty - Line.ReturnedQty;
    public bool CanReturn => Remaining > 0;
}

public partial class PurchaseDetailWindow : Window
{
    private readonly Purchase _purchase;
    private readonly List<PurchaseReturnRow> _rows;

    public PurchaseDetailWindow(int purchaseId)
    {
        InitializeComponent();
        _purchase = AppHost.Purchases.GetPurchase(purchaseId) ?? throw new BusinessException("Purchase not found.");
        var p = _purchase;
        Title = p.PurchaseNo;
        Heading.Text = $"{p.PurchaseNo}  ·  {p.Supplier?.Name ?? "No supplier"}";
        SubHeading.Text = $"{p.Date:dd MMM yyyy hh:mm tt} · by {p.User?.FullName}" +
                          (string.IsNullOrWhiteSpace(p.SupplierInvoiceNo) ? "" : $" · bill {p.SupplierInvoiceNo}") +
                          $" · items {p.SubTotal:N2} − discount {p.Discount:N2} + charges {p.OtherCharges:N2}" +
                          (string.IsNullOrWhiteSpace(p.Notes) ? "" : $" · {p.Notes}");
        TotalText.Text = Ui.Money(p.Total);
        PayText.Text = $"Paid {p.PaidAmount:N2}{(p.PaidAccount != null ? " from " + p.PaidAccount.Name : "")} · credit {p.CreditAmount:N2}";

        _rows = p.Lines.Select(l => new PurchaseReturnRow { Line = l, PriceText = l.LandedUnitCost.ToString("0.####") }).ToList();
        foreach (var r in _rows) r.PropertyChanged += (_, _) => UpdateReturn();
        Grid.ItemsSource = _rows;

        Refund.PreferAccount(p.PaidAccountId);
        if (!AppHost.Session.Can(Permission.ManagePurchases) || p.Lines.Any(l => l.ReturnedQty > 0))
            EditButton.Visibility = Visibility.Collapsed;
        if (!_rows.Any(r => r.CanReturn) || !AppHost.Session.Can(Permission.ManagePurchases))
        {
            ReturnButton.IsEnabled = false;
            Refund.SetEnabled(false);
            ReturnHint.Text = !_rows.Any(r => r.CanReturn)
                ? Loc.T("Everything on this purchase has already been returned.")
                : Loc.T("You do not have permission to return goods to suppliers.");
        }
        UpdateReturn();
    }

    private decimal ReturnTotal => _rows.Sum(r =>
        Ui.TryParseDecimal(r.QtyText, out var q) && Ui.TryParseDecimal(r.PriceText, out var pr) ? Money.Round(q * pr) : 0);

    private void UpdateReturn()
    {
        ReturnTotalText.Text = Ui.Money(ReturnTotal);
        Refund.SetTotal(ReturnTotal, _purchase.SupplierId != null);
    }

    /// <summary>Opens the purchase again, filled in, to correct it.</summary>
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        var w = new PurchaseEntryWindow(_purchase);
        if (Dialogs.ShowDialog(w) == true) DialogResult = true;
    }

    private void Return_Click(object sender, RoutedEventArgs e)
    {
        Ui.CommitEdits();
        try
        {
            var lines = new List<PurchaseReturnLineRequest>();
            foreach (var r in _rows.Where(r => !string.IsNullOrWhiteSpace(r.QtyText)))
            {
                var q = Ui.ParseDecimal(r.QtyText, r.Line.ItemName + " qty");
                if (q == 0) continue;
                if (q < 0 || q > r.Remaining) throw new BusinessException($"\"{r.Line.ItemName}\": return between 0 and {Ui.Qty(r.Remaining)}.");
                lines.Add(new PurchaseReturnLineRequest
                {
                    PurchaseLineId = r.Line.Id, ItemId = r.Line.ItemId, Qty = q,
                    UnitPrice = Ui.ParseDecimal(r.PriceText, r.Line.ItemName + " price")
                });
            }
            if (lines.Count == 0) throw new BusinessException("Enter the quantity to return in the RETURN QTY column.");
            var (refund, accountId) = Refund.Read();
            if (!Dialogs.Confirm($"Return {lines.Count} item(s) worth {Ui.Money(ReturnTotal)} to the supplier?\nReason: {Refund.Reason}" +
                                 (refund > 0 ? $"\n{Ui.Money(refund)} received back." : "") +
                                 (ReturnTotal - refund > 0 ? $"\n{Ui.Money(ReturnTotal - refund)} deducted from the supplier's balance." : ""))) return;
            var ret = AppHost.Purchases.ReturnPurchase(AppHost.Session.Actor, new PurchaseReturnRequest
            {
                PurchaseId = _purchase.Id, Lines = lines, RefundAmount = refund, RefundAccountId = accountId,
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

    private void PutAway_Click(object sender, RoutedEventArgs e) =>
        ReportWindow.Show(new Core.Reports.ReportParameters { Kind = Core.Reports.ReportKind.PutAwayList, PurchaseId = _purchase.Id });

    private void View_Click(object sender, RoutedEventArgs e)
    {
        try { DocumentPreview.Show(SlipModels.FromPurchase(_purchase)); }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }
}
