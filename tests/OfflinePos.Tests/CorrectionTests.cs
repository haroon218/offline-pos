using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

public class CorrectionTests
{
    private static PurchaseRequest Buy(TestShop s, int item, decimal qty, decimal cost, int? supplier = null, decimal paid = -1) => new()
    {
        SupplierId = supplier, PaidAmount = paid < 0 ? qty * cost : paid, PaidAccountId = s.CashId,
        Lines = { new PurchaseLineRequest { ItemId = item, Qty = qty, UnitCost = cost } }
    };

    private static decimal Difference(TestShop s) =>
        s.Reports.ComputeProfit(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(1)).PurchaseReturnDifference;

    [Fact]
    public void A_wrong_purchase_price_is_corrected_exactly_even_with_older_stock()
    {
        using var s = new TestShop();
        var item = s.NewItem("Filter", 100, openingQty: 10, cost: 50);
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Guard" });
        var wrong = s.Purchases.CreatePurchase(s.Admin, Buy(s, item.Id, 10, 500, supplier.Id, 0));

        var right = s.Purchases.CorrectPurchase(s.Admin, wrong.Id, Buy(s, item.Id, 10, 60, supplier.Id, 0));

        Assert.Equal((20m, 1100m), (s.Item(item.Id).StockQty, s.Item(item.Id).StockValue));
        Assert.Equal(600m, s.Parties.GetParty(supplier.Id)!.Balance);
        Assert.Equal(0m, Difference(s));
        Assert.Throws<BusinessException>(() => s.Purchases.CorrectPurchase(s.Admin, wrong.Id, Buy(s, item.Id, 1, 60)));
        Assert.Equal(600m, right.Total);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Correcting_after_some_were_sold_moves_the_cost_error_to_profit_and_loss()
    {
        using var s = new TestShop();
        var item = s.NewItem("Filter", 1000);
        var wrong = s.Purchases.CreatePurchase(s.Admin, Buy(s, item.Id, 10, 500));
        s.CashSale(s.Cashier, (item.Id, 3));

        Assert.Throws<BusinessException>(() => s.Purchases.CorrectPurchase(s.Admin, wrong.Id, Buy(s, item.Id, 2, 50)));
        s.Purchases.CorrectPurchase(s.Admin, wrong.Id, Buy(s, item.Id, 10, 50));

        Assert.Equal((7m, 350m), (s.Item(item.Id).StockQty, s.Item(item.Id).StockValue));
        Assert.Equal(1350m, Difference(s));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void A_cashier_can_edit_an_invoice_but_still_cannot_return_goods()
    {
        using var s = new TestShop();
        var item = s.NewItem("Gasket", 100, openingQty: 3, cost: 60);
        var sale = s.CashSale(s.Cashier, (item.Id, 2)).Sale;
        Assert.Throws<BusinessException>(() => s.Sales.ReturnSale(s.Cashier, new SaleReturnRequest { SaleId = sale.Id }));

        var fixedSale = s.Sales.CorrectSale(s.Cashier, sale.Id, new SaleRequest
        {
            Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 1 } },
            Payments = { new PaymentRequest { AccountId = s.CashId, Amount = 100 } }
        }).Sale;

        Assert.Equal(100m, fixedSale.Total);
        Assert.Equal(2m, s.Item(item.Id).StockQty);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Editing_an_invoice_reverses_it_and_keeps_the_sold_price()
    {
        using var s = new TestShop();
        var item = s.NewItem("Gasket", 100, openingQty: 3, cost: 60);
        var sale = s.CashSale(s.Cashier, (item.Id, 3)).Sale;
        s.HandShiftTo(s.Admin);
        var cash = s.Shifts.SystemCash();
        var edit = new SaleRequest
        {
            Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 1 } },
            Payments = { new PaymentRequest { AccountId = s.CashId, Amount = 100 } }
        };

        var fixedSale = s.Sales.CorrectSale(s.Admin, sale.Id, edit).Sale;

        Assert.Equal(100m, fixedSale.Total);
        Assert.Equal(2m, s.Item(item.Id).StockQty);
        Assert.Equal(cash - 200, s.Shifts.SystemCash());
        var p = s.Reports.ComputeProfit(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(1));
        Assert.Equal((100m, 40m), (p.NetSales, p.GrossProfit));
        Assert.Throws<BusinessException>(() => s.Sales.CorrectSale(s.Admin, sale.Id, edit));
        edit.Lines[0].Qty = 99;
        Assert.Throws<BusinessException>(() => s.Sales.CorrectSale(s.Admin, fixedSale.Id, edit));
        Assert.Equal(2m, s.Item(item.Id).StockQty);
        Assert.Empty(s.Integrity.Check());
    }
}
