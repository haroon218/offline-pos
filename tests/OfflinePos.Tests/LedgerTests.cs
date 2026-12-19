using OfflinePos.Core.Data;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.Tests;

public class MoneyTests
{
    [Fact]
    public void Allocate_always_sums_to_total()
    {
        var parts = Money.Allocate(10m, new[] { 1m, 1m, 1m });
        Assert.Equal(10m, parts.Sum());
        Assert.All(parts, p => Assert.InRange(p, 3.33m, 3.34m));
    }

    [Fact]
    public void Allocate_with_caps_never_exceeds_weight()
    {
        var weights = new[] { 0.01m, 5m, 0.02m, 100m };
        var parts = Money.Allocate(50m, weights, capByWeight: true);
        Assert.Equal(50m, parts.Sum());
        for (int i = 0; i < weights.Length; i++) Assert.True(parts[i] <= weights[i]);
    }

    [Fact]
    public void Percent_max_discount_is_rounded_and_capped()
    {
        Assert.Equal(12.35m, Pricing.MaxDiscountPerUnit(123.45m, DiscountType.Percent, 10));
        Assert.Equal(50m, Pricing.MaxDiscountPerUnit(50m, DiscountType.Fixed, 80));
        Assert.Equal(0m, Pricing.MaxDiscountPerUnit(50m, DiscountType.None, 80));
    }
}

public class StockAndCostTests
{
    [Fact]
    public void Purchases_set_weighted_average_landed_cost()
    {
        using var s = new TestShop();
        var a = s.NewItem("Bolt", 20);
        var b = s.NewItem("Nut", 10);
        // 100 × 10 + 100 × 5 = 1500, discount 150 and freight 30 → total 1380.
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 100, UnitCost = 10 }, new() { ItemId = b.Id, Qty = 100, UnitCost = 5 } },
            Discount = 150, OtherCharges = 30, PaidAmount = 1380, PaidAccountId = s.CashId
        });
        var ia = s.Item(a.Id);
        var ib = s.Item(b.Id);
        Assert.Equal(1380m, ia.StockValue + ib.StockValue);
        Assert.Equal(920m, ia.StockValue);   // 1000 - 100 + 20
        Assert.Equal(460m, ib.StockValue);   // 500 - 50 + 10
        Assert.Equal(9.2m, ia.AverageCost);

        // Second purchase at a different price → weighted average.
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 50, UnitCost = 12 } }, PaidAmount = 600, PaidAccountId = s.CashId
        });
        ia = s.Item(a.Id);
        Assert.Equal(150m, ia.StockQty);
        Assert.Equal(1520m, ia.StockValue);
        Assert.Equal(Money.RoundCost(1520m / 150m), ia.AverageCost);
        Assert.Equal(-1980m, s.Balance(s.CashId));
    }

    [Fact]
    public void Sale_captures_cost_and_reduces_stock_and_value()
    {
        using var s = new TestShop();
        var item = s.NewItem("Filter", 150, openingQty: 3, cost: 100m / 3m);
        var r = s.CashSale(s.Cashier, (item.Id, 1));
        Assert.Equal(150m, r.Sale.Total);
        var it = s.Item(item.Id);
        Assert.Equal(2m, it.StockQty);
        // Selling the remaining 2 must take exactly the remaining value (no drift).
        s.CashSale(s.Cashier, (item.Id, 2));
        it = s.Item(item.Id);
        Assert.Equal(0m, it.StockQty);
        Assert.Equal(0m, it.StockValue);
        Assert.Empty(s.Integrity.Check());
        Assert.Equal(450m, s.Balance(s.CashId));
    }

    [Fact]
    public void Cannot_sell_more_than_stock_and_nothing_is_saved()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 10, openingQty: 5, cost: 6);
        var b = s.NewItem("B", 10, openingQty: 1, cost: 6);
        var ex = Assert.Throws<BusinessException>(() => s.CashSale(s.Cashier, (a.Id, 2), (b.Id, 2)));
        Assert.Contains("Not enough stock", ex.Message);
        Assert.Equal(5m, s.Item(a.Id).StockQty);
        Assert.Equal(0m, s.Balance(s.CashId));
        Assert.Empty(s.Sales.Search(s.Clock.Now, s.Clock.Now, null));
        // The invoice number was not consumed by the failed sale.
        var ok = s.CashSale(s.Cashier, (a.Id, 1));
        Assert.Equal("INV-000001", ok.Sale.InvoiceNo);
    }

    [Fact]
    public void Same_item_on_two_lines_is_checked_against_total_stock()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 10, openingQty: 3, cost: 6);
        Assert.Throws<BusinessException>(() => s.CashSale(s.Cashier, (a.Id, 2), (a.Id, 2)));
        Assert.Equal(3m, s.Item(a.Id).StockQty);
    }

    [Fact]
    public void Decimal_quantities_only_for_decimal_units()
    {
        using var s = new TestShop();
        var rice = s.NewItem("Rice", 300, openingQty: 10, cost: 200, kg: true);
        var cup = s.NewItem("Cup", 50, openingQty: 10, cost: 20);
        var r = s.CashSale(s.Cashier, (rice.Id, 1.25m));
        Assert.Equal(375m, r.Sale.Total);
        Assert.Equal(8.75m, s.Item(rice.Id).StockQty);
        Assert.Throws<BusinessException>(() => s.CashSale(s.Cashier, (cup.Id, 1.5m)));
    }

    [Fact]
    public void Adjustment_loss_values_at_average_cost_and_hits_profit()
    {
        using var s = new TestShop();
        var a = s.NewItem("Glass", 100, openingQty: 10, cost: 40);
        var adj = s.Catalog.AdjustStock(s.Admin, a.Id, -2, AdjustmentReason.Damaged, "broken");
        Assert.Equal(-80m, adj.ValueChange);
        Assert.Equal(8m, s.Item(a.Id).StockQty);
        Assert.Equal(320m, s.Item(a.Id).StockValue);
        var pnl = s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now);
        Assert.Equal(-80m, pnl.StockAdjustments);
        Assert.Equal(-80m, pnl.NetProfit);
        Assert.Throws<BusinessException>(() => s.Catalog.AdjustStock(s.Admin, a.Id, -9, AdjustmentReason.Lost, null));
        Assert.Throws<BusinessException>(() => s.Catalog.AdjustStock(s.Cashier, a.Id, -1, AdjustmentReason.Lost, null));
    }

    [Fact]
    public void Duplicate_codes_and_barcodes_are_rejected()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 10, barcode: "8964000123456");
        Assert.Throws<BusinessException>(() => s.Catalog.SaveItem(s.Admin, new ItemInput
        {
            Code = "X1", Barcode = "8964000123456", Name = "B", CategoryId = s.CategoryId, UnitId = s.PcsUnit, SalePrice = 5
        }));
        Assert.Throws<BusinessException>(() => s.Catalog.SaveItem(s.Admin, new ItemInput
        {
            Code = a.Code, Name = "C", CategoryId = s.CategoryId, UnitId = s.PcsUnit, SalePrice = 5
        }));
        Assert.Equal(a.Id, s.Catalog.FindByScan("8964000123456")!.Id);
        Assert.Equal(a.Id, s.Catalog.FindByScan(a.Code)!.Id);
        var gen = s.Catalog.GenerateBarcode();
        Assert.Equal(13, gen.Length);
        Assert.Equal(CatalogService.Ean13CheckDigit(gen[..12]), gen[12] - '0');
    }
}

public class DiscountTests
{
    [Fact]
    public void Line_discount_above_item_limit_is_blocked()
    {
        using var s = new TestShop();
        var a = s.NewItem("Oil", 1000, openingQty: 10, cost: 700, discType: DiscountType.Percent, discValue: 5);
        var ex = Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 1, DiscountPerUnit = 60 } },
            Payments = { new() { AccountId = s.CashId, Amount = 940 } }
        }));
        Assert.Contains("max discount", ex.Message);

        var ok = s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 2, DiscountPerUnit = 50 } },
            Payments = { new() { AccountId = s.CashId, Amount = 1900 } }
        });
        Assert.Equal(1900m, ok.Sale.Total);
        Assert.Equal(100m, ok.Sale.LineDiscount);
    }

    [Fact]
    public void Item_without_discount_cannot_be_discounted()
    {
        using var s = new TestShop();
        var a = s.NewItem("Fixed price", 500, openingQty: 10, cost: 400);
        Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 1 } }, BillDiscount = 1,
            Payments = { new() { AccountId = s.CashId, Amount = 499 } }
        }));
    }

    [Fact]
    public void Bill_discount_is_allocated_within_each_line_limit()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 100, openingQty: 10, cost: 50, discType: DiscountType.Fixed, discValue: 10);
        var b = s.NewItem("B", 200, openingQty: 10, cost: 150, discType: DiscountType.Percent, discValue: 2.5m);
        var c = s.NewItem("C", 300, openingQty: 10, cost: 100);
        // Allowance: A 2×10=20, B 1×5=5, C 0 → max bill discount 25.
        var lines = new List<SaleLineRequest> { new() { ItemId = a.Id, Qty = 2 }, new() { ItemId = b.Id, Qty = 1 }, new() { ItemId = c.Id, Qty = 1 } };
        Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = lines, BillDiscount = 25.01m, Payments = { new() { AccountId = s.CashId, Amount = 1000 } }
        }));
        var r = s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = lines, BillDiscount = 25, Payments = { new() { AccountId = s.CashId, Amount = 1000 } }
        });
        var sale = s.Sales.GetSale(r.Sale.Id)!;
        Assert.Equal(675m, sale.Total);
        Assert.Equal(sale.Total, sale.Lines.Sum(l => l.LineTotal));
        var la = sale.Lines.Single(l => l.ItemId == a.Id);
        var lb = sale.Lines.Single(l => l.ItemId == b.Id);
        var lc = sale.Lines.Single(l => l.ItemId == c.Id);
        Assert.Equal(180m, la.LineTotal);
        Assert.Equal(195m, lb.LineTotal);
        Assert.Equal(300m, lc.LineTotal);
        Assert.Equal(325m, sale.Change);
        Assert.Equal(675m, s.Balance(s.CashId));
    }

    [Fact]
    public void Only_admin_can_override_discount_limits()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 100, openingQty: 10, cost: 50);
        var req = new SaleRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 1, DiscountPerUnit = 30 } }, OverrideDiscountLimit = true,
            Payments = { new() { AccountId = s.CashId, Amount = 70 } }
        };
        Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, req));
        s.HandShiftTo(s.Admin);
        var r = s.Sales.CompleteSale(s.Admin, req);
        Assert.True(r.Sale.DiscountOverridden);
        Assert.Equal(70m, r.Sale.Total);
    }
}

public class PaymentTests
{
    [Fact]
    public void Split_payment_and_change_from_cash_only()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 1000, openingQty: 5, cost: 600);
        var r = s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 1 } },
            Payments = { new() { AccountId = s.BankId, Amount = 400 }, new() { AccountId = s.CashId, Amount = 1000 } }
        });
        Assert.Equal(400m, r.Sale.Change);
        Assert.Equal(600m, s.Balance(s.CashId));
        Assert.Equal(400m, s.Balance(s.BankId));
        Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 1 } }, Payments = { new() { AccountId = s.BankId, Amount = 1100 } }
        }));
    }

    [Fact]
    public void Credit_sale_needs_customer_and_respects_limit()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 1000, openingQty: 10, cost: 600);
        Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 1 } }, Payments = { new() { AccountId = s.CashId, Amount = 300 } }
        }));
        var cust = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Ali", CreditLimit = 1500 }, openingBalance: 200);
        var r = s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            CustomerId = cust.Id, Lines = { new() { ItemId = a.Id, Qty = 1 } }, Payments = { new() { AccountId = s.CashId, Amount = 300 } }
        });
        Assert.Equal(700m, r.Sale.CreditAmount);
        Assert.Equal(900m, s.Parties.GetParty(cust.Id)!.Balance);
        // 900 + 1000 > 1500
        Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            CustomerId = cust.Id, Lines = { new() { ItemId = a.Id, Qty = 1 } }
        }));
        s.Parties.ReceiveFromCustomer(s.Cashier, cust.Id, s.CashId, 500, null);
        Assert.Equal(400m, s.Parties.GetParty(cust.Id)!.Balance);
        Assert.Equal(800m, s.Balance(s.CashId));

        var ledger = s.Reports.PartyLedger(cust.Id, s.Clock.Now, s.Clock.Now);
        var rows = ledger.Sections[0].Rows;
        Assert.Equal(400m, rows[^1][6]);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Supplier_credit_purchase_and_payment()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 100);
        var sup = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Wholesaler" }, openingBalance: 1000);
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = sup.Id, Lines = { new() { ItemId = a.Id, Qty = 10, UnitCost = 60 } }, PaidAmount = 100, PaidAccountId = s.CashId
        });
        Assert.Equal(1500m, s.Parties.GetParty(sup.Id)!.Balance);
        s.Parties.PaySupplier(s.Admin, sup.Id, s.BankId, 1500, "cleared");
        Assert.Equal(0m, s.Parties.GetParty(sup.Id)!.Balance);
        Assert.Equal(-1500m, s.Balance(s.BankId));
        Assert.Throws<BusinessException>(() => s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 1, UnitCost = 60 } }, PaidAmount = 0
        }));
    }

    [Fact]
    public void Sale_requires_open_shift()
    {
        using var s = new TestShop(openShift: false);
        var a = s.NewItem("A", 100, openingQty: 1, cost: 50);
        var ex = Assert.Throws<BusinessException>(() => s.CashSale(s.Cashier, (a.Id, 1)));
        Assert.Contains("shift", ex.Message);
    }
}

public class ReturnTests
{
    [Fact]
    public void Partial_returns_reverse_exact_amounts_and_cost()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 10, openingQty: 3, cost: 10m / 3m, discType: DiscountType.Fixed, discValue: 1);
        var r = s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new() { ItemId = a.Id, Qty = 3 } }, BillDiscount = 1, Payments = { new() { AccountId = s.CashId, Amount = 29 } }
        });
        var sale = s.Sales.GetSale(r.Sale.Id)!;
        var line = sale.Lines.Single();
        Assert.Equal(29m, line.LineTotal);
        Assert.Equal(10m, line.CostTotal);
        Assert.Throws<BusinessException>(() => s.Sales.ReturnSale(s.Cashier, new SaleReturnRequest
        {
            SaleId = sale.Id, Lines = { new() { SaleLineId = line.Id, ItemId = a.Id, Qty = 1 } }
        }));

        var r1 = s.Sales.ReturnSale(s.Admin, new SaleReturnRequest { SaleId = sale.Id, Lines = { new() { SaleLineId = line.Id, ItemId = a.Id, Qty = 1 } } });
        var r2 = s.Sales.ReturnSale(s.Admin, new SaleReturnRequest { SaleId = sale.Id, Lines = { new() { SaleLineId = line.Id, ItemId = a.Id, Qty = 1 } } });
        var r3 = s.Sales.ReturnSale(s.Admin, new SaleReturnRequest { SaleId = sale.Id, Lines = { new() { SaleLineId = line.Id, ItemId = a.Id, Qty = 1 } } });
        Assert.Equal(29m, r1.Total + r2.Total + r3.Total);
        Assert.Equal(10m, r1.CostTotal + r2.CostTotal + r3.CostTotal);
        Assert.Throws<BusinessException>(() => s.Sales.ReturnSale(s.Admin, new SaleReturnRequest { SaleId = sale.Id, Lines = { new() { SaleLineId = line.Id, ItemId = a.Id, Qty = 1 } } }));

        var it = s.Item(a.Id);
        Assert.Equal(3m, it.StockQty);
        Assert.Equal(10m, it.StockValue);
        Assert.Equal(0m, s.Balance(s.CashId));
        var pnl = s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now);
        Assert.Equal(0m, pnl.NetSales);
        Assert.Equal(0m, pnl.GrossProfit);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Return_of_credit_sale_can_reduce_customer_balance()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 500, openingQty: 5, cost: 300);
        var cust = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Bilal" });
        var r = s.Sales.CompleteSale(s.Cashier, new SaleRequest { CustomerId = cust.Id, Lines = { new() { ItemId = a.Id, Qty = 2 } } });
        Assert.Equal(1000m, s.Parties.GetParty(cust.Id)!.Balance);
        var line = s.Sales.GetSale(r.Sale.Id)!.Lines.Single();
        s.Sales.ReturnSale(s.Admin, new SaleReturnRequest
        {
            SaleId = r.Sale.Id, Lines = { new() { SaleLineId = line.Id, ItemId = a.Id, Qty = 1 } }, RefundAmount = 0
        });
        Assert.Equal(500m, s.Parties.GetParty(cust.Id)!.Balance);
        Assert.Equal(0m, s.Balance(s.CashId));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Purchase_return_difference_goes_to_profit()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 100);
        var sup = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "S" });
        var p = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest { SupplierId = sup.Id, Lines = { new() { ItemId = a.Id, Qty = 10, UnitCost = 50 } } });
        var p2 = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest { SupplierId = sup.Id, Lines = { new() { ItemId = a.Id, Qty = 10, UnitCost = 70 } } });
        Assert.Equal(1200m, s.Parties.GetParty(sup.Id)!.Balance);
        var pl = s.Purchases.GetPurchase(p2.Id)!.Lines.Single();
        var ret = s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            PurchaseId = p2.Id, Lines = { new() { PurchaseLineId = pl.Id, ItemId = a.Id, Qty = 5, UnitPrice = 70 } }
        });
        Assert.Equal(350m, ret.Total);
        Assert.Equal(300m, ret.CostTotal);    // avg cost 60
        Assert.Equal(850m, s.Parties.GetParty(sup.Id)!.Balance);
        Assert.Equal(15m, s.Item(a.Id).StockQty);
        Assert.Equal(900m, s.Item(a.Id).StockValue);
        Assert.Equal(50m, s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now).PurchaseReturnDifference);
        Assert.Throws<BusinessException>(() => s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            PurchaseId = p2.Id, Lines = { new() { PurchaseLineId = pl.Id, ItemId = a.Id, Qty = 6, UnitPrice = 70 } }
        }));
        Assert.Empty(s.Integrity.Check());
    }
}

public class ShiftAndExpenseTests
{
    [Fact]
    public void Shift_close_posts_short_and_matches_drawer()
    {
        using var s = new TestShop(openShift: false);
        var a = s.NewItem("A", 100, openingQty: 10, cost: 50);
        s.Shifts.Open(s.Cashier, 500, null);           // first count ever: 500 is the opening cash, not an excess
        Assert.Equal(500m, s.Balance(s.CashId));
        s.CashSale(s.Cashier, (a.Id, 3));               // +300
        var cat = s.Expenses.GetCategories().First();
        s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 50, "tea");
        var sum = s.Shifts.GetSummary(s.Shifts.GetOpenShift()!.Id);
        Assert.Equal(750m, sum.ExpectedCash);
        var closed = s.Shifts.Close(s.Cashier, 740, "counted");
        Assert.Equal(-10m, closed.Difference);
        Assert.Equal(740m, s.Balance(s.CashId));
        var after = s.Shifts.GetSummary(closed.Id);
        Assert.Equal(750m, after.ExpectedCash);
        var pnl = s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now);
        Assert.Equal(-10m, pnl.CashShortExcess);      // only the 10 short at closing
        Assert.Throws<BusinessException>(() => s.Shifts.Close(s.Cashier, 0, null));
    }

    [Fact]
    public void Expense_delete_only_same_day_and_restores_balance()
    {
        using var s = new TestShop();
        var cat = s.Expenses.GetCategories().First();
        var e = s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 120, "bulb");
        Assert.Equal(-120m, s.Balance(s.CashId));
        s.Expenses.DeleteExpense(s.Admin, e.Id);
        Assert.Equal(0m, s.Balance(s.CashId));
        var e2 = s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 50, null);
        s.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Throws<BusinessException>(() => s.Expenses.DeleteExpense(s.Admin, e2.Id));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Transfers_and_owner_transactions()
    {
        using var s = new TestShop();
        s.Accounts.RecordOther(s.Admin, s.CashId, MoneyTxnType.OwnerDeposit, 1000, null);
        s.Accounts.Transfer(s.Admin, s.CashId, s.BankId, 600, null);
        Assert.Throws<BusinessException>(() => s.Accounts.Transfer(s.Admin, s.CashId, s.BankId, 600, null));
        s.Accounts.RecordOther(s.Admin, s.BankId, MoneyTxnType.OtherIncome, 25, "commission");
        Assert.Equal(400m, s.Balance(s.CashId));
        Assert.Equal(625m, s.Balance(s.BankId));
        Assert.Equal(25m, s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now).NetProfit);
    }
}

public class ReportTests
{
    /// <summary>A realistic mixed day: every report must reconcile with the cached balances.</summary>
    private static TestShop BusyShop()
    {
        var s = new TestShop();
        var rnd = new Random(42);
        var sup = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Supplier" });
        var cust = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Customer" });
        var items = new List<Item>();
        for (int i = 0; i < 12; i++)
            items.Add(s.NewItem($"Item {i}", 50 + i * 13.5m, openingQty: 5, cost: 30 + i * 7.33m,
                discType: i % 2 == 0 ? DiscountType.Percent : DiscountType.Fixed, discValue: i % 2 == 0 ? 10 : 5, reorder: 4, kg: i == 3));
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = sup.Id,
            Lines = items.Select((it, i) => new PurchaseLineRequest { ItemId = it.Id, Qty = 80 + i, UnitCost = 31.17m + i * 6.91m }).ToList(),
            Discount = 123.45m, OtherCharges = 67.89m, PaidAmount = 1000, PaidAccountId = s.CashId
        });

        var cat = s.Expenses.GetCategories().First();
        for (int day = 0; day < 3; day++)
        {
            for (int n = 0; n < 25; n++)
            {
                s.Clock.Advance(TimeSpan.FromMinutes(7));
                var pick = items.OrderBy(_ => rnd.Next()).Take(rnd.Next(1, 4)).ToList();
                var lines = pick.Select(it => new SaleLineRequest { ItemId = it.Id, Qty = it.Name == "Item 3" ? 0.75m : rnd.Next(1, 3), DiscountPerUnit = rnd.Next(0, 2) }).ToList();
                var useCustomer = n % 5 == 0;
                var req = new SaleRequest { Lines = lines, BillDiscount = n % 3 == 0 ? 1.11m : 0, CustomerId = useCustomer ? cust.Id : null };
                if (!useCustomer) req.Payments.Add(new PaymentRequest { AccountId = n % 4 == 0 ? s.BankId : s.CashId, Amount = n % 4 == 0 ? 0 : 100_000 });
                if (n % 4 == 0 && !useCustomer)
                {
                    var total = SaleCalculator.Calculate(lines.Select(l =>
                    {
                        var it = s.Item(l.ItemId);
                        return new CalcLineInput(l.Qty, it.SalePrice, it.MaxDiscountPerUnit, l.DiscountPerUnit);
                    }).ToList(), req.BillDiscount, false).Total;
                    req.Payments[0].Amount = total;
                }
                var res = s.Sales.CompleteSale(s.Cashier, req);
                if (n % 7 == 3)
                {
                    var sale = s.Sales.GetSale(res.Sale.Id)!;
                    var l0 = sale.Lines[0];
                    s.Sales.ReturnSale(s.Admin, new SaleReturnRequest
                    {
                        SaleId = sale.Id, Lines = { new() { SaleLineId = l0.Id, ItemId = l0.ItemId, Qty = l0.Qty } },
                        RefundAmount = sale.CustomerId == null ? null : 0
                    });
                }
            }
            s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 150.5m, "day " + day);
            s.Catalog.AdjustStock(s.Admin, items[day].Id, -1, AdjustmentReason.Damaged, null);
            s.Parties.ReceiveFromCustomer(s.Cashier, cust.Id, s.CashId, 100, null);
            var sh = s.Shifts.GetOpenShift()!;
            var expected = s.Shifts.GetSummary(sh.Id).ExpectedCash;
            s.Shifts.Close(s.Admin, expected - 5, null);
            s.Clock.Now = s.Clock.Now.Date.AddDays(1).AddHours(9);
            s.Shifts.Open(s.Cashier, s.Shifts.SystemCash(), null);
        }
        return s;
    }

    [Fact]
    public void Integrity_holds_after_mixed_workload()
    {
        using var s = BusyShop();
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Daily_reports_chain_and_reconcile()
    {
        using var s = BusyShop();
        var day1 = new DateTime(2026, 3, 10);
        decimal? prevClosingCash = null, prevClosingStock = null;
        for (int d = 0; d < 4; d++)
        {
            var r = s.Reports.DailyReport(day1.AddDays(d));
            var cash = r.Sections.Single(x => x.Title == "Cash & Bank Balances");
            var cashRow = cash.Rows.Single(x => (string)x[0]! == "Cash");
            if (prevClosingCash != null) Assert.Equal(prevClosingCash, (decimal)cashRow[1]!);
            Assert.Equal((decimal)cashRow[1]! + (decimal)cashRow[2]! - (decimal)cashRow[3]!, (decimal)cashRow[4]!);
            prevClosingCash = (decimal)cashRow[4]!;

            var stock = r.Sections.Single(x => x.Title.StartsWith("Stock Value"));
            var open = (decimal)stock.Rows[0][1]!;
            var close = (decimal)stock.Rows[^1][1]!;
            if (prevClosingStock != null) Assert.Equal(prevClosingStock, open);
            prevClosingStock = close;

            var pnl = s.Reports.ComputeProfit(day1.AddDays(d), day1.AddDays(d));
            var pnlSection = r.Sections.Single(x => x.Title == "Profit & Loss");
            Assert.Equal(pnl.NetProfit, (decimal)pnlSection.Rows[^1][1]!);
        }
        // Final closing equals live balances.
        Assert.Equal(s.Balance(s.CashId), prevClosingCash);
        Assert.Equal(s.Catalog.GetItems(includeInactive: true).Sum(i => i.StockValue), prevClosingStock);
    }

    [Fact]
    public void Period_pnl_equals_sum_of_daily_pnl()
    {
        using var s = BusyShop();
        var day1 = new DateTime(2026, 3, 10);
        var total = s.Reports.ComputeProfit(day1, day1.AddDays(3));
        decimal sum = 0, sales = 0;
        for (int d = 0; d < 4; d++)
        {
            var p = s.Reports.ComputeProfit(day1.AddDays(d), day1.AddDays(d));
            sum += p.NetProfit;
            sales += p.NetSales;
        }
        Assert.Equal(total.NetProfit, sum);
        Assert.Equal(total.NetSales, sales);

        var itemReport = s.Reports.ItemSales(day1, day1.AddDays(3), null);
        var sec = itemReport.Sections[0];
        Assert.Equal(total.NetSales, (decimal)sec.TotalsRow()[6]!);
        Assert.Equal(total.GrossProfit, (decimal)sec.TotalsRow()[8]!);
    }

    [Fact]
    public void Stock_summary_closing_equals_current_stock_value()
    {
        using var s = BusyShop();
        var r = s.Reports.StockSummary(new DateTime(2026, 3, 11), s.Clock.Now, null);
        var totals = r.Sections[0].TotalsRow();
        Assert.Equal(s.Catalog.GetItems(includeInactive: true).Sum(i => i.StockValue), (decimal)totals[10]!);
        foreach (var row in r.Sections[0].Rows)
        {
            var name = (string)row[0]!;
            var item = s.Catalog.GetItems(name, includeInactive: true).Single(i => i.Name == name);
            Assert.Equal(item.StockQty, (decimal)row[9]!);
            // opening + purchased - sold + sale returns - purchase returns + adjusted = closing
            Assert.Equal((decimal)row[9]!, (decimal)row[2]! + (decimal)row[4]! - (decimal)row[5]! + (decimal)row[6]! - (decimal)row[7]! + (decimal)row[8]!);
        }
    }

    [Fact]
    public void Every_report_runs()
    {
        using var s = BusyShop();
        var item = s.Catalog.GetItems().First();
        var party = s.Parties.GetParties(PartyType.Customer).First();
        foreach (var info in ReportCatalog.All)
        {
            var p = new ReportParameters
            {
                Kind = info.Kind, From = new DateTime(2026, 3, 1), To = s.Clock.Now, ItemId = item.Id, AccountId = s.CashId,
                PartyId = party.Id, Days = 1
            };
            var r = s.Reports.Run(s.Admin, p);
            Assert.False(string.IsNullOrEmpty(r.Title));
            var file = Path.Combine(s.Folder, $"{info.Kind}.xlsx");
            ExcelExporter.Export(r, "Test Shop", file);
            Assert.True(new FileInfo(file).Length > 0);
        }
        var dash = s.Reports.Dashboard();
        Assert.Equal(s.Balance(s.CashId), dash.CashInHand);
        Assert.Equal(7, dash.Last7Days.Count);
        Assert.Throws<BusinessException>(() => s.Reports.Run(s.Cashier, new ReportParameters { Kind = ReportKind.ProfitAndLoss }));
    }

    [Fact]
    public void Low_stock_is_reported_after_sale()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 10, openingQty: 6, cost: 5, reorder: 4);
        var r1 = s.CashSale(s.Cashier, (a.Id, 1));
        Assert.Empty(r1.LowStockItems);
        var r2 = s.CashSale(s.Cashier, (a.Id, 1));
        Assert.Single(r2.LowStockItems);
        var low = s.Reports.LowStock(null);
        Assert.Single(low.Sections[0].Rows);
        Assert.Single(s.Reports.Dashboard().LowStock);
    }
}

public class AdminTests
{
    [Fact]
    public void Login_and_password_rules()
    {
        using var s = new TestShop();
        Assert.Null(s.Users.Login("admin", "wrong"));
        Assert.True(s.Users.Login("admin", Database.DefaultAdminPassword)!.MustChangePassword);
        Assert.Null(s.Users.Login("admin", "admin")); // the old well-known password no longer works on a new shop
        s.Users.ChangeOwnPassword(s.Admin.UserId, Database.DefaultAdminPassword, "s3cret");
        Assert.False(s.Users.Login("admin", "s3cret")!.MustChangePassword);
        Assert.Throws<BusinessException>(() => s.Users.SaveUser(s.Admin, new User { Id = s.Admin.UserId, Username = "admin", FullName = "A", Role = Role.Cashier, IsActive = true }, null));
        Assert.Throws<BusinessException>(() => s.Users.SaveUser(s.Cashier, new User { Username = "x1x", FullName = "X", Role = Role.Admin }, "1234"));
    }

    [Fact]
    public void Backup_and_restore_round_trip()
    {
        using var s = new TestShop();
        var a = s.NewItem("Before", 10, openingQty: 1, cost: 5);
        var file = s.Backup.BackupNow();
        s.NewItem("After", 10);
        Assert.Equal(2, s.Catalog.GetItems().Count);
        s.Backup.Restore(s.Admin, file);
        var items = s.Catalog.GetItems();
        Assert.Single(items);
        Assert.Equal(a.Id, items[0].Id);
        Assert.Empty(s.Integrity.Check());
        Assert.True(s.Backup.ListBackups().Count >= 2);
    }

    [Fact]
    public void Integrity_repair_rebuilds_cached_values()
    {
        using var s = new TestShop();
        var a = s.NewItem("A", 10, openingQty: 5, cost: 4);
        using (var db = s.Db.Create())
        {
            var it = db.Items.Find(a.Id)!;
            it.StockQty = 99;
            db.SaveChanges();
        }
        Assert.Single(s.Integrity.Check());
        s.Integrity.Repair(s.Admin);
        Assert.Empty(s.Integrity.Check());
        Assert.Equal(5m, s.Item(a.Id).StockQty);
    }
}

public class BarcodeTests
{
    [Fact]
    public void Pattern_table_is_well_formed()
    {
        var p = Code128.Patterns;
        Assert.Equal(107, p.Length);
        for (int i = 0; i < 106; i++) Assert.Equal(11, p[i].Sum(c => c - '0'));
        Assert.Equal(13, p[106].Sum(c => c - '0'));
        Assert.Equal(p.Length, p.Distinct().Count());
    }

    [Fact]
    public void Encodes_text_and_digits()
    {
        // "PJJ123C" — classic example: Start B, P J J 1 2 3 C, check, stop.
        var v = Code128.EncodeValues("PJJ123C");
        Assert.Equal(104, v[0]);
        Assert.Equal(106, v[^1]);
        int sum = v[0];
        for (int k = 1; k < v.Count - 2; k++) sum += v[k] * k;
        Assert.Equal(sum % 103, v[^2]);

        var ean = Code128.EncodeValues("2000000000015");
        Assert.Equal(105, ean[0]);            // start C
        Assert.Contains(100, ean);            // switches to B for the last digit
        Assert.Equal(new[] { 105, 20, 0, 0, 0, 0, 1, 100, 21 }, ean.Take(9).ToArray());
    }
}
