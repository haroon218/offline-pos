using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.Tests;

/// <summary>Goods going back to a supplier: with and without the purchase bill, every way of settling, and the reason.</summary>
public class SupplierReturnTests
{
    private static Party Supplier(TestShop s, string name = "Punjab Tractor Parts") =>
        s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = name });

    private static decimal SupplierBalance(TestShop s, int id) => s.Parties.GetParty(id)!.Balance;

    private static Purchase Buy(TestShop s, Party sup, Item item, decimal qty, decimal cost, decimal paid) =>
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = sup.Id, Lines = { new() { ItemId = item.Id, Qty = qty, UnitCost = cost } }, PaidAmount = paid, PaidAccountId = s.CashId
        });

    private static ReportResult Run(TestShop s, ReportKind kind) =>
        s.Reports.Run(s.Admin, new ReportParameters { Kind = kind, From = s.Clock.Now.Date, To = s.Clock.Now.Date });

    [Fact]
    public void Return_against_unpaid_bill_comes_off_what_we_owe_and_keeps_the_reason()
    {
        using var s = new TestShop();
        var sup = Supplier(s);
        var filter = s.NewItem("Oil filter MF-240", 450);
        var p = Buy(s, sup, filter, 10, 300, paid: 0);
        Assert.Equal(3000m, SupplierBalance(s, sup.Id));
        var cash = s.Balance(s.CashId);

        var line = s.Purchases.GetPurchase(p.Id)!.Lines.Single();
        var ret = s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            PurchaseId = p.Id, Reason = "Damaged / defective", Notes = "  2 cracked housings  ",
            Lines = { new() { PurchaseLineId = line.Id, ItemId = filter.Id, Qty = 2, UnitPrice = 300 } }
        });

        Assert.Equal(600m, ret.Total);
        Assert.Equal(600m, ret.CreditAmount);
        Assert.Equal(2400m, SupplierBalance(s, sup.Id));
        Assert.Equal(8m, s.Item(filter.Id).StockQty);
        Assert.Equal(cash, s.Balance(s.CashId));

        var saved = s.Purchases.GetPurchaseReturn(ret.Id)!;
        Assert.Equal("Damaged / defective", saved.Reason);
        Assert.Equal("2 cracked housings", saved.Notes);
        var rep = Run(s, ReportKind.PurchaseReturns).Sections[0];
        var reasonCol = rep.Columns.FindIndex(c => c.Header == "Reason");
        Assert.Equal("Damaged / defective", rep.Rows.Single()[reasonCol]);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Return_against_paid_bill_with_money_back_into_the_bank()
    {
        using var s = new TestShop();
        var sup = Supplier(s);
        var belt = s.NewItem("Fan belt A-42", 900);
        var p = Buy(s, sup, belt, 5, 600, paid: 3000);
        Assert.Equal(0m, SupplierBalance(s, sup.Id));
        var bank = s.Balance(s.BankId);

        var line = s.Purchases.GetPurchase(p.Id)!.Lines.Single();
        s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            PurchaseId = p.Id, Reason = "Wrong item sent", RefundAmount = 1200, RefundAccountId = s.BankId,
            Lines = { new() { PurchaseLineId = line.Id, ItemId = belt.Id, Qty = 2, UnitPrice = 600 } }
        });

        Assert.Equal(bank + 1200m, s.Balance(s.BankId));
        Assert.Equal(0m, SupplierBalance(s, sup.Id));
        Assert.Equal(3m, s.Item(belt.Id).StockQty);
        // Cannot send back more than is left on the bill.
        Assert.Throws<BusinessException>(() => s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            PurchaseId = p.Id, Reason = "Other",
            Lines = { new() { PurchaseLineId = line.Id, ItemId = belt.Id, Qty = 4, UnitPrice = 600 } }
        }));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Return_without_a_bill_part_cash_part_balance()
    {
        using var s = new TestShop();
        var sup = Supplier(s);
        var bolt = s.NewItem("Wheel bolt", 120, openingQty: 20, cost: 80);
        var cash = s.Balance(s.CashId);

        var ret = s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            SupplierId = sup.Id, Reason = "Extra quantity / not ordered", RefundAmount = 100, RefundAccountId = s.CashId,
            Lines = { new() { ItemId = bolt.Id, Qty = 5, UnitPrice = 80 } }
        });

        Assert.Null(ret.PurchaseId);
        Assert.Equal(400m, ret.Total);
        Assert.Equal(300m, ret.CreditAmount);
        Assert.Equal(cash + 100m, s.Balance(s.CashId));
        Assert.Equal(-300m, SupplierBalance(s, sup.Id)); // the supplier now owes the shop
        Assert.Equal(15m, s.Item(bolt.Id).StockQty);
        Assert.Equal(400m, ret.CostTotal);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Return_cannot_take_more_than_is_in_stock_or_skip_the_refund_without_a_supplier()
    {
        using var s = new TestShop();
        var sup = Supplier(s);
        var lamp = s.NewItem("Head lamp 12V", 700, openingQty: 2, cost: 500);

        var ex = Assert.Throws<BusinessException>(() => s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            SupplierId = sup.Id, Reason = "Damaged / defective", Lines = { new() { ItemId = lamp.Id, Qty = 3, UnitPrice = 500 } }
        }));
        Assert.Contains("Not enough stock", ex.Message);

        Assert.Throws<BusinessException>(() => s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            Reason = "Other", RefundAmount = 0, Lines = { new() { ItemId = lamp.Id, Qty = 1, UnitPrice = 500 } }
        }));
        Assert.Throws<BusinessException>(() => s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            SupplierId = sup.Id, Reason = "Other", RefundAmount = 600, Lines = { new() { ItemId = lamp.Id, Qty = 1, UnitPrice = 500 } }
        }));
        Assert.Throws<BusinessException>(() => s.Purchases.ReturnPurchase(s.Cashier, new PurchaseReturnRequest
        {
            SupplierId = sup.Id, Reason = "Other", Lines = { new() { ItemId = lamp.Id, Qty = 1, UnitPrice = 500 } }
        }));
        Assert.Equal(2m, s.Item(lamp.Id).StockQty);
        Assert.Empty(s.Integrity.Check());
    }
}
