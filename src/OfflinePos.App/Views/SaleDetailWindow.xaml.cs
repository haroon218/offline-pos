using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

public sealed partial class ReturnRow : ObservableObject
{
    public required SaleLine Line { get; init; }
    public decimal Discount => Line.GrossAmount - Line.LineTotal;
    public decimal Remaining => Line.Qty - Line.ReturnedQty;
    public bool CanReturn => Remaining > 0;
    [ObservableProperty] private string _returnQtyText = "";
}

public partial class SaleDetailWindow : Window
{
    private readonly Sale _sale;
    private readonly List<ReturnRow> _rows;

    public SaleDetailWindow(int saleId)
    {
        InitializeComponent();
        _sale = AppHost.Sales.GetSale(saleId) ?? throw new BusinessException("Invoice not found.");
        Title = "Invoice " + _sale.InvoiceNo;
        InvoiceText.Text = _sale.InvoiceNo;
        MetaText.Text = $"{_sale.Date:dddd, dd MMM yyyy  hh:mm tt}  ·  {_sale.BuyerName ?? "Walk-in customer"}  ·  by {_sale.User?.FullName}";
        TotalText.Text = Ui.Money(_sale.Total);
        var pays = string.Join(", ", _sale.Payments.Select(p => $"{p.Account?.Name} {p.Amount:N2}" + (p.Reference != null ? $" (Ref {p.Reference})" : "")));
        PaymentText.Text = $"Paid: {(pays.Length == 0 ? "—" : pays)}" + (_sale.CreditAmount > 0 ? $"  ·  Credit {_sale.CreditAmount:N2}" : "")
                           + (_sale.Change > 0 ? $"  ·  Change {_sale.Change:N2}" : "") + (_sale.ReturnedAmount > 0 ? $"  ·  Returned {_sale.ReturnedAmount:N2}" : "")
                           + (_sale.TotalDiscount > 0 ? $"  ·  Discount {_sale.TotalDiscount:N2}" : "")
                           + (_sale.ServiceCharge > 0 ? $"  ·  Service charges {_sale.ServiceCharge:N2}" + (_sale.ServiceNote != null ? $" ({_sale.ServiceNote})" : "") : "");
        _rows = _sale.Lines.Select(l => new ReturnRow { Line = l }).ToList();
        LinesGrid.ItemsSource = _rows;

        var serviceLeft = _sale.ServiceCharge - _sale.ReturnedServiceCharge;
        if (serviceLeft <= 0) ServiceRefundPanel.Visibility = Visibility.Collapsed;
        bool canReturn = AppHost.Session.Can(Permission.SaleReturn) && (serviceLeft > 0 || _rows.Any(r => r.CanReturn));
        if (!canReturn)
        {
            ReturnAllButton.Visibility = Visibility.Collapsed;
            ReturnPanel.Visibility = Visibility.Collapsed;
            ReturnColumn.Visibility = Visibility.Collapsed;
            ReturnHint.Visibility = Visibility.Collapsed;
        }
        if (!AppHost.Session.Can(Permission.SaleReturn) || _sale.ReturnedAmount > 0 || _sale.ReturnedServiceCharge > 0)
            EditButton.Visibility = Visibility.Collapsed;
        var accounts = AppHost.Accounts.GetAccounts();
        RefundAccount.ItemsSource = accounts;
        RefundAccount.SelectedItem = accounts.FirstOrDefault(a => a.IsSystem);
        if (_sale.Customer == null) RefundCredit.IsEnabled = false;
        else if (_sale.CreditAmount > 0) RefundCredit.IsChecked = true;
        UpdateTotal();
    }

    private void Method_Changed(object sender, RoutedEventArgs e)
    {
        if (RefundAccount != null) RefundAccount.IsEnabled = RefundCash.IsChecked == true;
    }

    private void ReturnQty_Changed(object sender, TextChangedEventArgs e) => UpdateTotal();

    private decimal EstimatedTotal()
    {
        decimal total = 0;
        foreach (var r in _rows)
        {
            if (!Ui.TryParseDecimal(r.ReturnQtyText, out var q) || q <= 0) continue;
            q = Math.Min(q, r.Remaining);
            total += q == r.Remaining ? r.Line.LineTotal - r.Line.ReturnedAmount : Core.Domain.Money.Round(r.Line.LineTotal * q / r.Line.Qty);
        }
        if (ServiceRefundBox != null && Ui.TryParseDecimal(ServiceRefundBox.Text, out var s) && s > 0) total += s;
        return total;
    }

    private void UpdateTotal()
    {
        if (ReturnTotalText != null) ReturnTotalText.Text = Loc.T("Refund") + ": " + Ui.Money(EstimatedTotal());
    }

    private void Reprint_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PrintService.PrintInvoice(_sale, null, copy: true);
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }

    private void ViewReceipt_Click(object sender, RoutedEventArgs e)
    {
        try { ReceiptPreviewWindow.Show(_sale, null, copy: true); }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }

    /// <summary>Loads the invoice back onto the till to be corrected.</summary>
    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        var sale = _sale;
        DialogResult = false;
        Dispatcher.BeginInvoke(() =>
        {
            var main = ViewModels.MainViewModel.Instance;
            main?.Navigate("pos");
            if (main?.Current is ViewModels.PosViewModel pos) pos.BeginEdit(sale);
        });
    }

    /// <summary>Fills every line with the quantity still returnable.</summary>
    private void ReturnAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows.Where(r => r.CanReturn)) r.ReturnQtyText = Ui.Qty(r.Remaining);
        UpdateTotal();
    }

    private void Return_Click(object sender, RoutedEventArgs e)
    {
        Ui.CommitEdits();
        var req = new SaleReturnRequest { SaleId = _sale.Id, Reason = ReasonBox.Text };
        foreach (var r in _rows)
        {
            if (string.IsNullOrWhiteSpace(r.ReturnQtyText)) continue;
            if (!Ui.TryParseDecimal(r.ReturnQtyText, out var q) || q < 0)
            {
                Dialogs.Error($"Invalid quantity for {r.Line.ItemName}.");
                return;
            }
            if (q > 0) req.Lines.Add(new SaleReturnLineRequest { SaleLineId = r.Line.Id, ItemId = r.Line.ItemId, Qty = q });
        }
        if (!Ui.TryParseDecimal(ServiceRefundBox.Text, out var serviceBack) || serviceBack < 0)
        {
            Dialogs.Error("Service charges: enter a valid amount.");
            return;
        }
        req.ServiceRefund = serviceBack;
        if (req.Lines.Count == 0 && serviceBack == 0)
        {
            Dialogs.Info("Enter the quantity to return in the RETURN QTY column.");
            return;
        }
        var total = EstimatedTotal();
        if (RefundCredit.IsChecked == true) req.RefundAmount = 0;
        else
        {
            req.RefundAccountId = (RefundAccount.SelectedItem as PaymentAccount)?.Id;
            req.RefundAmount = null; // full refund
        }
        var how = RefundCredit.IsChecked == true ? $"deducted from {_sale.Customer?.Name}'s balance" : $"paid back from {(RefundAccount.SelectedItem as PaymentAccount)?.Name}";
        if (!Dialogs.Confirm($"Return {req.Lines.Count} item line(s) worth {Ui.Money(total)}, {how}?\n\nStock will be added back.", "Confirm return")) return;
        try
        {
            var ret = AppHost.Sales.ReturnSale(AppHost.Session.Actor, req);
            CashDrawer.ForCash(ret.RefundAccountId, ret.RefundAmount);
            DialogResult = true;
            ShowReturnSlip(ret.Id);
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }

    /// <summary>The return slip (amount to give back, how) to print for the customer or save as PDF.</summary>
    public static void ShowReturnSlip(int returnId)
    {
        var full = AppHost.Sales.GetReturn(returnId);
        if (full != null) DocumentPreview.Show(SlipModels.FromSaleReturn(full));
    }
}
