using System.Windows;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

public partial class ReturnWithoutInvoiceWindow : Window
{
    private Item? _item;
    private Party? _customer;

    public ReturnWithoutInvoiceWindow()
    {
        InitializeComponent();
        var accounts = AppHost.Accounts.GetAccounts();
        AccountBox.ItemsSource = accounts;
        AccountBox.SelectedItem = accounts.FirstOrDefault(a => a.IsSystem);
    }

    private void ChooseItem_Click(object sender, RoutedEventArgs e)
    {
        var w = new ItemPickerWindow();
        if (Dialogs.ShowDialog(w) != true || w.Selected == null) return;
        _item = w.Selected;
        ItemText.Text = $"{_item.Name} ({_item.Code})";
        PriceBox.Text = _item.SalePrice.ToString("0.##");
    }

    private void ChooseCustomer_Click(object sender, RoutedEventArgs e)
    {
        var w = new PartyPickerWindow(PartyType.Customer);
        if (Dialogs.ShowDialog(w) != true || w.Selected == null) return;
        _customer = w.Selected;
        CustomerText.Text = _customer.Name;
        RefundCredit.IsEnabled = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_item == null) throw new Core.Common.BusinessException("Choose the item being returned.");
            var qty = Ui.ParseDecimal(QtyBox.Text, "Quantity");
            var price = Ui.ParseDecimal(PriceBox.Text, "Refund price");
            var req = new SaleReturnRequest
            {
                CustomerId = _customer?.Id, Reason = ReasonBox.Text,
                Lines = { new SaleReturnLineRequest { ItemId = _item.Id, Qty = qty, UnitPrice = price } }
            };
            if (RefundCredit.IsChecked == true) req.RefundAmount = 0;
            else req.RefundAccountId = (AccountBox.SelectedItem as PaymentAccount)?.Id;
            if (!Dialogs.Confirm($"Return {Ui.Qty(qty)} × {_item.Name} for {Ui.Money(Core.Domain.Money.Round(qty * price))}?")) return;
            var ret = AppHost.Sales.ReturnSale(AppHost.Session.Actor, req);
            CashDrawer.ForCash(ret.RefundAccountId, ret.RefundAmount);
            Dialogs.Success($"Return {ret.ReturnNo} saved.");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
