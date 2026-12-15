using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.Tests;

/// <summary>
/// End-to-end scenarios the way a tractor & auto parts counter really works:
/// loose oil by the litre, pipe by the metre, generated barcodes, scanning receipts for returns,
/// changing an item's unit after it has been sold, credit customers, and a full day whose reports must all agree.
/// </summary>
public class RealLifeScenarioTests
{
    // ---------------- helpers ----------------
    private static int Unit(TestShop s, string symbol) => s.Catalog.GetUnits().Single(u => u.Symbol == symbol).Id;

    private static Item NewItem(TestShop s, string name, string unit, decimal price, decimal cost, decimal opening,
        DiscountType dt = DiscountType.None, decimal dv = 0, string? barcode = null, decimal reorder = 0) =>
        s.Catalog.SaveItem(s.Admin, new ItemInput
        {
            Code = s.Catalog.SuggestCode(), Barcode = barcode, Name = name, CategoryId = s.CategoryId, UnitId = Unit(s, unit),
            SalePrice = price, CostPrice = cost, MaxDiscountType = dt, MaxDiscountValue = dv, OpeningQty = opening, ReorderLevel = reorder
        });

    private static SaleResult Sell(TestShop s, Actor a, decimal cash, int? customer, params (int Item, decimal Qty, decimal Disc)[] lines) =>
        s.Sales.CompleteSale(a, new SaleRequest
        {
            CustomerId = customer,
            Lines = lines.Select(l => new SaleLineRequest { ItemId = l.Item, Qty = l.Qty, DiscountPerUnit = l.Disc }).ToList(),
            Payments = cash > 0 ? new() { new PaymentRequest { AccountId = s.CashId, Amount = cash } } : new()
        });

    private static SaleReturn Return(TestShop s, Sale sale, int itemId, decimal qty, bool toBalance = false)
    {
        var line = s.Sales.GetSale(sale.Id)!.Lines.First(l => l.ItemId == itemId);
        return s.Sales.ReturnSale(s.Admin, new SaleReturnRequest
        {
            SaleId = sale.Id,
            Lines = { new SaleReturnLineRequest { SaleLineId = line.Id, ItemId = itemId, Qty = qty } },
            RefundAccountId = s.CashId,
            RefundAmount = toBalance ? 0 : null
        });
    }

    private static ReportResult Run(TestShop s, ReportKind kind, int? item = null, int? account = null, int? party = null) =>
        s.Reports.Run(s.Admin, new ReportParameters { Kind = kind, From = s.Clock.Now.Date, To = s.Clock.Now.Date, ItemId = item, AccountId = account, PartyId = party });

    private static decimal Kpi(ReportResult r, string label) => (decimal)r.Kpis.Single(k => k.Label == label).Value!;

    private static int Col(ReportSection sec, string header) => sec.Columns.FindIndex(c => c.Header == header);

    private static decimal ColSum(ReportSection sec, string header)
    {
        int c = Col(sec, header);
        Assert.True(c >= 0, $"column {header} not found in {sec.Title}");
        return sec.Rows.Sum(r => r[c] is decimal d ? d : 0);
    }

    private static object?[] Row(ReportSection sec, string first) => sec.Rows.Single(r => (r[0] as string) == first);

    private static decimal Cell(ReportSection sec, string first, string header) => (decimal)Row(sec, first)[Col(sec, header)]!;

    // ---------------------------------------------------------------------------------------
    [Fact]
    public void Loose_oil_pipe_and_grease_sell_in_fractions_with_exact_profit()
    {
        using var s = new TestShop();
        var oil = NewItem(s, "Engine Oil 20W-50 (loose)", "ltr", 1150, 980, 200);
        var pipe = NewItem(s, "Hydraulic Pipe 1/2 inch", "m", 1100, 850, 40);
        var grease = NewItem(s, "Grease", "kg", 1400, 1150, 25);
        var filter = NewItem(s, "Oil Filter", "pcs", 850, 620, 40);

        // 7.5 ltr + 2.5 m + 0.75 kg
        var sale = Sell(s, s.Cashier, 20000, null, (oil.Id, 7.5m, 0), (pipe.Id, 2.5m, 0), (grease.Id, 0.75m, 0)).Sale;
        Assert.Equal(8625m + 2750m + 1050m, sale.Total);          // 12,425
        Assert.Equal(7350m + 2125m + 862.5m, sale.CostTotal);     // 10,337.50
        Assert.Equal(2087.5m, sale.Profit);
        Assert.Equal(20000m - 12425m, sale.Change);

        Assert.Equal(192.5m, s.Item(oil.Id).StockQty);
        Assert.Equal(188650m, s.Item(oil.Id).StockValue);
        Assert.Equal(37.5m, s.Item(pipe.Id).StockQty);
        Assert.Equal(24.25m, s.Item(grease.Id).StockQty);

        // Pieces cannot be sold in fractions; nothing is saved.
        var ex = Assert.Throws<BusinessException>(() => Sell(s, s.Cashier, 5000, null, (filter.Id, 1.5m, 0)));
        Assert.Contains("whole number", ex.Message);
        Assert.Equal(40m, s.Item(filter.Id).StockQty);

        // Item-wise report: quantity in each item's own unit, profit per item.
        var items = Run(s, ReportKind.ItemSales).Sections[0];
        Assert.Equal(7.5m, Cell(items, oil.Name, "Net qty"));
        Assert.Equal("ltr", Row(items, oil.Name)[Col(items, "Unit")]);
        Assert.Equal(8625m, Cell(items, oil.Name, "Net sales"));
        Assert.Equal(1275m, Cell(items, oil.Name, "Profit"));
        Assert.Equal(625m, Cell(items, pipe.Name, "Profit"));      // 2.5 × (1100 − 850)
        Assert.Equal(187.5m, Cell(items, grease.Name, "Profit"));  // 0.75 × (1400 − 1150)

        var pl = s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now);
        Assert.Equal(12425m, pl.NetSales);
        Assert.Equal(10337.5m, pl.Cogs);
        Assert.Equal(2087.5m, pl.GrossProfit);
    }

    // ---------------------------------------------------------------------------------------
    [Fact]
    public void Generated_barcode_scan_sell_find_receipt_and_return_step_by_step()
    {
        using var s = new TestShop();
        var code = s.Catalog.GenerateBarcode();
        Assert.Equal(13, code.Length);
        Assert.StartsWith("2", code);                                // in-store EAN-13
        var cable = NewItem(s, "Clutch Cable", "pcs", 950, 700, 10, DiscountType.Percent, 10, barcode: code);

        // Scanning the sticker finds the item.
        Assert.Equal(cable.Id, s.Catalog.FindByScan(code)!.Id);

        // Sell 3 with 50/unit discount (limit is 10% = 95).
        var sale = Sell(s, s.Cashier, 3000, null, (cable.Id, 3, 50)).Sale;
        Assert.Equal(2700m, sale.Total);
        Assert.Equal(300m, sale.Change);
        Assert.Throws<BusinessException>(() => Sell(s, s.Cashier, 3000, null, (cable.Id, 1, 96)));  // above 10 %

        // The receipt QR / barcode holds the invoice number: both forms find the invoice.
        Assert.Equal(sale.Id, s.Sales.FindByInvoiceNo(sale.InvoiceNo)!.Id);
        Assert.Equal(sale.Id, s.Sales.FindByInvoiceNo(sale.InvoiceNo.ToLowerInvariant())!.Id);
        Assert.Equal(sale.Id, s.Sales.FindByInvoiceNo("1")!.Id);
        // Scanning the item finds every invoice it was sold on.
        Assert.Contains(s.Sales.SearchByItem(cable.Id), x => x.Id == sale.Id);

        // Customer returns 1, then 1 more, then tries 2 (only 1 left), then the last one.
        var r1 = Return(s, sale, cable.Id, 1);
        Assert.Equal(900m, r1.Total);
        Assert.Equal(700m, r1.CostTotal);
        Return(s, sale, cable.Id, 1);
        var over = Assert.Throws<BusinessException>(() => Return(s, sale, cable.Id, 2));
        Assert.Contains("only 1 can be returned", over.Message);
        var r3 = Return(s, sale, cable.Id, 1);
        Assert.Equal(900m, r3.Total);

        var full = s.Sales.GetSale(sale.Id)!;
        Assert.Equal(2700m, full.ReturnedAmount);
        Assert.Equal(3m, full.Lines[0].ReturnedQty);
        Assert.Equal(10m, s.Item(cable.Id).StockQty);
        Assert.Equal(7000m, s.Item(cable.Id).StockValue);
        Assert.Equal(0m, s.Balance(s.CashId));                         // 2700 in, 2700 refunded
        var pl = s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now);
        Assert.Equal(0m, pl.NetSales);
        Assert.Equal(0m, pl.GrossProfit);
        Assert.Empty(s.Integrity.Check());
    }

    // ---------------------------------------------------------------------------------------
    [Fact]
    public void Changing_unit_after_sales_converts_stock_and_old_invoices_still_return_correctly()
    {
        using var s = new TestShop();
        var washers = NewItem(s, "Spring Washers", "box", 900, 600, 10);   // 10 boxes @ 600

        var boxSale = Sell(s, s.Cashier, 1800, null, (washers.Id, 2, 0)).Sale;  // 2 boxes
        Assert.Equal(1200m, boxSale.CostTotal);
        Assert.Equal("box", boxSale.Lines[0].UnitSymbol);

        // Shop now opens boxes and sells loose: 1 box = 100 pcs, price 12 per piece.
        var it = s.Item(washers.Id);
        var input = new ItemInput
        {
            Id = it.Id, Code = it.Code, Name = it.Name, CategoryId = it.CategoryId, UnitId = Unit(s, "pcs"),
            SalePrice = 12, CostPrice = 0, ReorderLevel = 100, IsActive = true, UnitFactor = 100
        };
        s.Catalog.SaveItem(s.Admin, input);
        it = s.Item(washers.Id);
        Assert.Equal(800m, it.StockQty);          // 8 boxes → 800 pcs
        Assert.Equal(4800m, it.StockValue);       // value unchanged
        Assert.Equal(6m, it.AverageCost);         // 600 per box → 6 per piece
        Assert.Equal("pcs", it.Unit!.Symbol);

        var pcsSale = Sell(s, s.Cashier, 600, null, (washers.Id, 50, 0)).Sale;
        Assert.Equal(600m, pcsSale.Total);
        Assert.Equal(300m, pcsSale.CostTotal);

        // Old invoice: customer brings back 1 box. It is entered in boxes; stock comes back as 100 pcs at the old cost.
        var ret = Return(s, boxSale, washers.Id, 1);
        Assert.Equal(900m, ret.Total);
        Assert.Equal(600m, ret.CostTotal);
        it = s.Item(washers.Id);
        Assert.Equal(850m, it.StockQty);
        Assert.Equal(5100m, it.StockValue);
        Assert.Throws<BusinessException>(() => Return(s, boxSale, washers.Id, 2));   // only 1 box left on that invoice

        // New purchase in pieces.
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            Lines = { new() { ItemId = washers.Id, Qty = 200, UnitCost = 6.5m } }, PaidAmount = 1300, PaidAccountId = s.CashId
        });
        Assert.Equal(1050m, s.Item(washers.Id).StockQty);
        Assert.Equal(6400m, s.Item(washers.Id).StockValue);

        // A conversion that would leave part of a dozen is refused (dozens are whole).
        it = s.Item(washers.Id);
        input.UnitId = Unit(s, "dz");
        input.UnitFactor = 1m / 12m;
        Assert.Throws<BusinessException>(() => s.Catalog.SaveItem(s.Admin, input));
        Assert.Equal("pcs", s.Item(washers.Id).Unit!.Symbol);

        // Books: profit, ledgers and reports agree.
        var pl = s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now);
        Assert.Equal(1500m, pl.NetSales);        // 1800 + 600 − 900
        Assert.Equal(900m, pl.Cogs);             // 1200 + 300 − 600
        Assert.Equal(600m, pl.GrossProfit);
        Assert.Empty(s.Integrity.Check());
        var summary = Run(s, ReportKind.StockSummary).Sections[0];
        Assert.Equal(1050m, Cell(summary, "Spring Washers", "Closing qty"));
        Assert.Equal(6400m, Cell(summary, "Spring Washers", "Closing value"));
        var ledger = Run(s, ReportKind.ItemLedger, item: washers.Id);
        Assert.Contains(ledger.Sections[0].Rows, r => r.Contains("Unit change"));
        Assert.Single(s.Catalog.GetUnitChanges(washers.Id));
    }

    // ---------------------------------------------------------------------------------------
    [Fact]
    public void Purchase_return_after_unit_change_takes_stock_in_the_new_unit()
    {
        using var s = new TestShop();
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Star Bearings House" });
        var bearing = NewItem(s, "Bearing 6205 (box of 10)", "box", 6000, 0, 0);
        var p = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = supplier.Id, Lines = { new() { ItemId = bearing.Id, Qty = 5, UnitCost = 4500 } }, PaidAmount = 0
        });
        var it = s.Item(bearing.Id);
        s.Catalog.SaveItem(s.Admin, new ItemInput
        {
            Id = it.Id, Code = it.Code, Name = "Bearing 6205", CategoryId = it.CategoryId, UnitId = Unit(s, "pcs"),
            SalePrice = 650, IsActive = true, UnitFactor = 10
        });
        Assert.Equal(50m, s.Item(bearing.Id).StockQty);
        var full = s.Purchases.GetPurchase(p.Id)!;
        s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            PurchaseId = p.Id,
            Lines = { new PurchaseReturnLineRequest { PurchaseLineId = full.Lines[0].Id, ItemId = bearing.Id, Qty = 1, UnitPrice = 4500 } }
        });
        Assert.Equal(40m, s.Item(bearing.Id).StockQty);         // 1 box = 10 pcs went back
        Assert.Equal(18000m, s.Item(bearing.Id).StockValue);
        Assert.Equal(18000m, s.Parties.GetParty(supplier.Id)!.Balance);   // 22,500 − 4,500
        Assert.Empty(s.Integrity.Check());
    }

    // ---------------------------------------------------------------------------------------
    [Fact]
    public void Credit_customer_limit_payment_return_and_statement()
    {
        using var s = new TestShop();
        var plate = NewItem(s, "Clutch Plate 11 inch", "pcs", 4000, 3000, 10, DiscountType.Fixed, 250);
        var zahid = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Zahid Mechanic", CreditLimit = 10000 }, 3500);

        // 8,000 fully on credit would take him to 11,500 > 10,000.
        var ex = Assert.Throws<BusinessException>(() => Sell(s, s.Cashier, 0, zahid.Id, (plate.Id, 2, 0)));
        Assert.Contains("limit", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(10m, s.Item(plate.Id).StockQty);

        var sale = Sell(s, s.Cashier, 2000, zahid.Id, (plate.Id, 2, 0)).Sale;
        Assert.Equal(6000m, sale.CreditAmount);
        Assert.Equal(9500m, s.Parties.GetParty(zahid.Id)!.Balance);

        s.Parties.ReceiveFromCustomer(s.Cashier, zahid.Id, s.CashId, 5000, "part payment");
        Assert.Equal(4500m, s.Parties.GetParty(zahid.Id)!.Balance);

        // He brings one plate back; value is taken off what he owes.
        Return(s, sale, plate.Id, 1, toBalance: true);
        Assert.Equal(500m, s.Parties.GetParty(zahid.Id)!.Balance);
        Assert.Equal(7000m, s.Balance(s.CashId));                 // 2000 + 5000, nothing refunded

        var stmt = Run(s, ReportKind.PartyLedger, party: zahid.Id);
        Assert.Equal(500m, Kpi(stmt, "Closing"));
        var recv = Run(s, ReportKind.Receivables).Sections[0];
        Assert.Equal(500m, Cell(recv, "Zahid Mechanic", "Receivable"));
        Assert.Empty(s.Integrity.Check());
    }

    // ---------------------------------------------------------------------------------------
    [Fact]
    public void A_full_day_every_report_agrees_with_the_books()
    {
        using var s = new TestShop(openShift: false);
        s.Accounts.RecordOther(s.Admin, s.CashId, MoneyTxnType.OwnerDeposit, 50000, "float");
        s.Shifts.Open(s.Cashier, 50000, null);

        var oil = NewItem(s, "Engine Oil 20W-50 (loose)", "ltr", 1150, 980, 200, DiscountType.Fixed, 20);
        var filter = NewItem(s, "Oil Filter (MF-240)", "pcs", 850, 620, 40, DiscountType.Percent, 10, reorder: 10);
        var plate = NewItem(s, "Clutch Plate 11 inch", "pcs", 7200, 5900, 6, DiscountType.Fixed, 250, reorder: 3);
        var pump = NewItem(s, "Water Pump Assembly", "pcs", 8500, 7000, 2, DiscountType.Fixed, 300, reorder: 2);
        var malik = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Malik Tractor Workshop", CreditLimit = 200000 }, 42000);
        var punjab = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Punjab Tractor Parts" }, 185000);

        var s1 = Sell(s, s.Cashier, 11000, null, (oil.Id, 7.5m, 0), (filter.Id, 2, 0)).Sale;        // 8625 + 1700
        var s2 = Sell(s, s.Cashier, 13900, null, (plate.Id, 2, 250)).Sale;                           // 13,900
        var s3 = Sell(s, s.Cashier, 5000, malik.Id, (pump.Id, 1, 300), (filter.Id, 4, 85)).Sale;     // 8200 + 3060 = 11,260
        Assert.Equal(10325m, s1.Total);
        Assert.Equal(13900m, s2.Total);
        Assert.Equal(11260m, s3.Total);
        Assert.Equal(6260m, s3.CreditAmount);

        s.Clock.Advance(TimeSpan.FromHours(2));
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = punjab.Id, SupplierInvoiceNo = "PTW-7781",
            Lines = { new() { ItemId = pump.Id, Qty = 4, UnitCost = 7000 }, new() { ItemId = filter.Id, Qty = 20, UnitCost = 600 } },
            Discount = 1500, OtherCharges = 800, PaidAmount = 20000, PaidAccountId = s.CashId
        });
        Return(s, s1, filter.Id, 1);                                                                // refund 850 cash
        var cat = s.Expenses.GetCategories().First();
        s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 600, "tea");
        s.Expenses.AddExpense(s.Admin, cat.Id, s.BankId, 35000, "rent");
        s.Catalog.AdjustStock(s.Admin, oil.Id, -2, AdjustmentReason.Damaged, "spilled");
        s.Parties.ReceiveFromCustomer(s.Cashier, malik.Id, s.CashId, 10000, null);
        s.Parties.PaySupplier(s.Admin, punjab.Id, s.CashId, 5000, null);
        s.Accounts.Transfer(s.Admin, s.CashId, s.BankId, 10000, "deposit");

        // Cash in drawer: 50000 + 10325 + 13900 + 5000 − 20000 − 850 − 600 + 10000 − 5000 − 10000
        var expected = 50000m + 10325 + 13900 + 5000 - 20000 - 850 - 600 + 10000 - 5000 - 10000;
        var shift = s.Shifts.GetOpenShift()!;
        Assert.Equal(expected, s.Shifts.GetSummary(shift.Id).ExpectedCash);
        s.Shifts.Close(s.Cashier, expected - 50, "short 50");
        Assert.Equal(expected - 50, s.Balance(s.CashId));

        // ---- Every ledger matches its cached balance ----
        Assert.Empty(s.Integrity.Check());

        // ---- Every report runs ----
        foreach (var info in ReportCatalog.All)
        {
            var r = s.Reports.Run(s.Admin, new ReportParameters
            {
                Kind = info.Kind, From = s.Clock.Now.Date, To = s.Clock.Now.Date, Days = 1,
                ItemId = oil.Id, AccountId = s.CashId, PartyId = malik.Id
            });
            Assert.NotNull(r.Title);
        }

        var pl = s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now);
        var invoices = s.Sales.Search(s.Clock.Now, s.Clock.Now, null);

        // Sales register = invoices; item-wise and category-wise totals = P&L.
        var reg = Run(s, ReportKind.SalesRegister);
        Assert.Equal(invoices.Sum(i => i.Total), ColSum(reg.Sections[0], "Net"));
        Assert.Equal(35485m, pl.Sales);
        Assert.Equal(850m, pl.SalesReturns);
        var itemSales = Run(s, ReportKind.ItemSales);
        Assert.Equal(pl.NetSales, ColSum(itemSales.Sections[0], "Net sales"));
        Assert.Equal(pl.GrossProfit, ColSum(itemSales.Sections[0], "Profit"));
        var catSales = Run(s, ReportKind.CategorySales);
        Assert.Equal(pl.NetSales, ColSum(catSales.Sections[0], "Net sales"));

        // Daily report = P&L = P&L report.
        var daily = Run(s, ReportKind.DailyReport);
        Assert.Equal(pl.NetSales, Kpi(daily, "Net sales"));
        Assert.Equal(pl.NetProfit, Kpi(daily, "Net profit"));
        Assert.Equal(s.Balance(s.CashId), Kpi(daily, "Closing cash"));
        Assert.Equal(pl.NetProfit, Kpi(Run(s, ReportKind.ProfitAndLoss), "Net profit"));
        Assert.Equal(-50m, pl.CashShortExcess);
        Assert.Equal(35600m, pl.TotalExpenses);

        // Stock: current stock report = item values = stock summary closing = dashboard.
        var items = s.Catalog.GetItems();
        var stockValue = items.Sum(i => i.StockValue);
        Assert.Equal(stockValue, Kpi(Run(s, ReportKind.CurrentStock), "Stock value (cost)"));
        var summary = Run(s, ReportKind.StockSummary).Sections[0];
        Assert.Equal(stockValue, ColSum(summary, "Closing value"));
        Assert.Equal(stockValue, s.Reports.Dashboard().StockValue);

        // Cash book closing = account balance; receivables / payables = party balances.
        Assert.Equal(s.Balance(s.CashId), Kpi(Run(s, ReportKind.AccountBook, account: s.CashId), "Closing"));
        Assert.Equal(s.Balance(s.BankId), Kpi(Run(s, ReportKind.AccountBook, account: s.BankId), "Closing"));
        Assert.Equal(38260m, s.Parties.GetParty(malik.Id)!.Balance);               // 42000 + 6260 − 10000
        Assert.Equal(38260m, Cell(Run(s, ReportKind.Receivables).Sections[0], "Malik Tractor Workshop", "Receivable"));
        // Purchase 28000 + 12000 − 1500 + 800 = 39,300; paid 20,000 → +19,300; then paid 5,000.
        Assert.Equal(185000m + 19300 - 5000, s.Parties.GetParty(punjab.Id)!.Balance);

        // Low stock: the pump went 2 → 1 → 5, the plate 6 → 4 (reorder 3) and the filter is fine.
        var low = Run(s, ReportKind.LowStock).Sections[0];
        Assert.DoesNotContain(low.Rows, r => r.Contains(pump.Name));
        Assert.Equal(5m, s.Item(pump.Id).StockQty);
    }

    // ---------------------------------------------------------------------------------------
    [Fact]
    public void Weighted_average_cost_moves_with_purchases_and_profit_uses_it()
    {
        using var s = new TestShop();
        var ring = NewItem(s, "Piston Ring Set", "set", 6500, 5000, 4);                       // 4 @ 5000
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            Lines = { new() { ItemId = ring.Id, Qty = 4, UnitCost = 5400 } }, OtherCharges = 400, PaidAmount = 22000, PaidAccountId = s.CashId
        });
        // (20000 + 21600 + 400) / 8 = 5250
        Assert.Equal(5250m, s.Item(ring.Id).AverageCost);
        var sale = Sell(s, s.Cashier, 13000, null, (ring.Id, 2, 0)).Sale;
        Assert.Equal(10500m, sale.CostTotal);
        Assert.Equal(2500m, sale.Profit);
        Assert.Equal(31500m, s.Item(ring.Id).StockValue);
    }
}
