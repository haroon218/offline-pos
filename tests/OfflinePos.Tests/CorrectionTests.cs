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
    public void A_credit_invoice_is_edited_within_the_limit_and_can_move_to_another_customer()
    {
        using var s = new TestShop();
        var item = s.NewItem("Pump", 100, openingQty: 10, cost: 60, discType: DiscountType.Unlimited);
        var a = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Akram", CreditLimit = 500 });
        var b = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Bilal" });
        SaleRequest Credit(int customer, decimal qty, decimal service = 0) => new()
        {
            CustomerId = customer, ServiceCharge = service, WalkInName = "Driver",
            Lines = { new SaleLineRequest { ItemId = item.Id, Qty = qty, DiscountPerUnit = 10 } }
        };
        var first = s.Sales.CompleteSale(s.Cashier, Credit(a.Id, 5, 50)).Sale;

        var second = s.Sales.CorrectSale(s.Cashier, first.Id, Credit(a.Id, 4, 100)).Sale;
        Assert.Equal(460m, s.Parties.GetParty(a.Id)!.Balance);
        Assert.Equal(6m, s.Item(item.Id).StockQty);

        Assert.Throws<BusinessException>(() => s.Sales.CorrectSale(s.Cashier, second.Id, Credit(a.Id, 6)));
        Assert.Equal(460m, s.Parties.GetParty(a.Id)!.Balance);

        s.Sales.CorrectSale(s.Cashier, second.Id, Credit(b.Id, 2));
        Assert.Equal(0m, s.Parties.GetParty(a.Id)!.Balance);
        Assert.Equal(180m, s.Parties.GetParty(b.Id)!.Balance);
        Assert.Equal(8m, s.Item(item.Id).StockQty);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void A_purchase_edit_can_change_supplier_lines_and_payment()
    {
        using var s = new TestShop();
        var x = s.NewItem("X", 100);
        var y = s.NewItem("Y", 100);
        var one = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "One" });
        var two = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Two" });
        s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "c" });
        s.CashSale(s.Cashier, (s.NewItem("Z", 5000, openingQty: 1, cost: 1).Id, 1));
        var cash = s.Shifts.SystemCash();
        var wrong = s.Purchases.CreatePurchase(s.Admin, Buy(s, x.Id, 10, 20, one.Id, 200));

        s.Purchases.CorrectPurchase(s.Admin, wrong.Id, Buy(s, y.Id, 5, 30, two.Id, 50));

        Assert.Equal((0m, 0m), (s.Item(x.Id).StockQty, s.Item(x.Id).StockValue));
        Assert.Equal((5m, 150m), (s.Item(y.Id).StockQty, s.Item(y.Id).StockValue));
        Assert.Equal(0m, s.Parties.GetParty(one.Id)!.Balance);
        Assert.Equal(100m, s.Parties.GetParty(two.Id)!.Balance);
        Assert.Equal(cash - 50, s.Shifts.SystemCash());
        Assert.Equal(0m, Difference(s));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Correcting_a_zero_cost_purchase_does_not_add_the_cost_twice()
    {
        using var s = new TestShop();
        var item = s.NewItem("Seal", 100);
        var wrong = s.Purchases.CreatePurchase(s.Admin, Buy(s, item.Id, 10, 0));
        s.Catalog.SetMissingCost(s.Cashier, item.Id, 60);

        s.Purchases.CorrectPurchase(s.Admin, wrong.Id, Buy(s, item.Id, 10, 60));

        Assert.Equal((10m, 600m), (s.Item(item.Id).StockQty, s.Item(item.Id).StockValue));
        Assert.Equal(0m, Difference(s));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Missing_prices_are_filled_in_bulk_without_touching_existing_ones()
    {
        using var s = new TestShop();
        var none = s.NewItem("None", 0, openingQty: 4, cost: 0);
        var priced = s.NewItem("Priced", 90, openingQty: 2, cost: 40);
        var empty = s.NewItem("Empty", 0);
        Assert.Equal(2, s.Catalog.GetItemsMissingPrices().Count);
        Assert.Throws<BusinessException>(() => s.Catalog.SetMissingPrices(s.Cashier, new[] { (none.Id, (decimal?)50, (decimal?)80) }));

        var n = s.Catalog.SetMissingPrices(s.Admin, new[]
        {
            (none.Id, (decimal?)50, (decimal?)80), (priced.Id, (decimal?)1, (decimal?)1), (empty.Id, (decimal?)30, (decimal?)null)
        });

        Assert.Equal(2, n);
        Assert.Equal((80m, 200m), (s.Item(none.Id).SalePrice, s.Item(none.Id).StockValue));
        Assert.Equal((90m, 80m), (s.Item(priced.Id).SalePrice, s.Item(priced.Id).StockValue));
        Assert.Equal(30m, s.Item(empty.Id).AverageCost);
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
