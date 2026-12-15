using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.Tests;

/// <summary>
/// Profit &amp; loss worked out by hand for a full trading day with items in litres, metres, kilograms, pieces and boxes,
/// a unit change, returns, a damaged stock write-off, a purchase return, other income, expenses, owner drawings
/// and a short cash drawer. Every report must show the same figures, and the profit must equal the growth of the
/// business's net worth (cash + bank + stock + receivables − payables), which proves nothing is lost or counted twice.
/// </summary>
public class ProfitAndLossTests
{
    private static int Unit(TestShop s, string symbol) => s.Catalog.GetUnits().Single(u => u.Symbol == symbol).Id;

    private static Item NewItem(TestShop s, string name, string unit, decimal price, decimal cost, decimal opening,
        DiscountType dt = DiscountType.None, decimal dv = 0) =>
        s.Catalog.SaveItem(s.Admin, new ItemInput
        {
            Code = s.Catalog.SuggestCode(), Name = name, CategoryId = s.CategoryId, UnitId = Unit(s, unit),
            SalePrice = price, CostPrice = cost, MaxDiscountType = dt, MaxDiscountValue = dv, OpeningQty = opening
        });

    private static Sale Sell(TestShop s, decimal cash, int? customer, params (int Item, decimal Qty, decimal Disc)[] lines)
    {
        s.Clock.Advance(TimeSpan.FromMinutes(5));
        return s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            CustomerId = customer,
            Lines = lines.Select(l => new SaleLineRequest { ItemId = l.Item, Qty = l.Qty, DiscountPerUnit = l.Disc }).ToList(),
            Payments = cash > 0 ? new() { new PaymentRequest { AccountId = s.CashId, Amount = cash } } : new()
        }).Sale;
    }

    private static SaleReturn Return(TestShop s, Sale sale, int itemId, decimal qty, bool toBalance = false)
    {
        s.Clock.Advance(TimeSpan.FromMinutes(5));
        var line = s.Sales.GetSale(sale.Id)!.Lines.First(l => l.ItemId == itemId);
        return s.Sales.ReturnSale(s.Admin, new SaleReturnRequest
        {
            SaleId = sale.Id,
            Lines = { new SaleReturnLineRequest { SaleLineId = line.Id, ItemId = itemId, Qty = qty } },
            RefundAccountId = s.CashId,
            RefundAmount = toBalance ? 0 : null
        });
    }

    /// <summary>What the business is worth: money + stock at cost + what customers owe − what we owe suppliers.</summary>
    private static decimal NetWorth(TestShop s) =>
        s.Accounts.GetAccounts().Sum(a => s.Balance(a.Id))
        + s.Catalog.GetItems().Sum(i => i.StockValue)
        + s.Parties.GetParties(PartyType.Customer).Sum(p => p.Balance)
        - s.Parties.GetParties(PartyType.Supplier).Sum(p => p.Balance);

    private static ReportResult Run(TestShop s, ReportKind kind, DateTime day) =>
        s.Reports.Run(s.Admin, new ReportParameters { Kind = kind, From = day, To = day });

    private static decimal Kpi(ReportResult r, string label) => (decimal)r.Kpis.Single(k => k.Label == label).Value!;
    private static int Col(ReportSection sec, string header) => sec.Columns.FindIndex(c => c.Header == header);
    private static object?[] Row(ReportSection sec, string first) => sec.Rows.Single(r => (r[0] as string) == first);
    private static decimal Cell(ReportSection sec, string first, string header) => (decimal)Row(sec, first)[Col(sec, header)]!;
    private static decimal ColSum(ReportSection sec, string header) => sec.Rows.Sum(r => r[Col(sec, header)] is decimal d ? d : 0);

    [Fact]
    public void Full_day_profit_and_loss_by_hand_across_units_and_every_report_agrees()
    {
        using var s = new TestShop(openShift: false);
        var day1 = s.Clock.Now.Date;

        // ================= Day 1: setting up the shop (no trading, so no profit) =================
        s.Accounts.RecordOther(s.Admin, s.CashId, MoneyTxnType.OwnerDeposit, 100000, "capital");
        var oil = NewItem(s, "Engine Oil 20W-50 (loose)", "ltr", 1150, 980, 100, DiscountType.Fixed, 20);   // 100 ltr @ 980
        var pipe = NewItem(s, "Hydraulic Pipe 1/2 inch", "m", 1100, 850, 50);                              // 50 m @ 850
        var grease = NewItem(s, "Grease (loose)", "kg", 1400, 1150, 20);                                    // 20 kg @ 1150
        var bolts = NewItem(s, "Wheel Bolts", "box", 2500, 1800, 10);                                       // 10 box @ 1800 (100 pcs each)
        var filter = NewItem(s, "Oil Filter", "pcs", 850, 620, 40, DiscountType.Percent, 10);                // 40 pcs @ 620
        var malik = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Malik Tractor Workshop", CreditLimit = 100000 }, 0);
        var punjab = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Punjab Tractor Parts" }, 0);

        var setup = s.Reports.ComputeProfit(day1, day1);
        Assert.Equal(0m, setup.NetProfit);                        // capital and opening stock are not profit
        var worthBefore = NetWorth(s);
        Assert.Equal(100000m + 98000 + 42500 + 23000 + 18000 + 24800, worthBefore);

        // ================= Day 2: trading =================
        s.Clock.Now = day1.AddDays(1).AddHours(9);
        var day2 = s.Clock.Now.Date;
        s.Shifts.Open(s.Cashier, s.Balance(s.CashId), null);

        // A — walk-in: 7.5 ltr oil with Rs 20/ltr off, 2.5 m pipe
        var a = Sell(s, 11225, null, (oil.Id, 7.5m, 20), (pipe.Id, 2.5m, 0));
        Assert.Equal(8475m + 2750m, a.Total);                     // 7.5 × 1130 + 2.5 × 1100
        Assert.Equal(7350m + 2125m, a.CostTotal);                 // 7.5 × 980 + 2.5 × 850
        Assert.Equal(1125m + 625m, a.Profit);

        // Purchase on credit: 107.5 ltr oil @ 1010 → new average (92.5 × 980 + 107.5 × 1010) / 200 = 996.125 per ltr
        s.Clock.Advance(TimeSpan.FromMinutes(5));
        var purchase = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = punjab.Id, SupplierInvoiceNo = "PTW-101", Lines = { new() { ItemId = oil.Id, Qty = 107.5m, UnitCost = 1010 } }
        });
        Assert.Equal(108575m, purchase.Total);
        Assert.Equal(996.125m, s.Item(oil.Id).AverageCost);

        // B — Malik on credit: 10 ltr oil (cost now 996.125) + 0.75 kg grease, pays 2,550 cash
        var b = Sell(s, 2550, malik.Id, (oil.Id, 10, 0), (grease.Id, 0.75m, 0));
        Assert.Equal(11500m + 1050m, b.Total);
        Assert.Equal(9961.25m + 862.5m, b.CostTotal);
        Assert.Equal(10000m, b.CreditAmount);

        // C — 2 boxes of bolts, sold by the box
        var c = Sell(s, 5000, null, (bolts.Id, 2, 0));
        Assert.Equal(3600m, c.CostTotal);

        // The shop starts selling bolts loose: 1 box = 100 pcs, Rs 30 per piece. 8 box @ 1800 → 800 pcs @ 18.
        s.Clock.Advance(TimeSpan.FromMinutes(5));
        var bi = s.Item(bolts.Id);
        s.Catalog.SaveItem(s.Admin, new ItemInput
        {
            Id = bi.Id, Code = bi.Code, Name = bi.Name, CategoryId = bi.CategoryId, UnitId = Unit(s, "pcs"),
            SalePrice = 30, ReorderLevel = 100, IsActive = true, UnitFactor = 100
        });
        Assert.Equal(800m, s.Item(bolts.Id).StockQty);
        Assert.Equal(14400m, s.Item(bolts.Id).StockValue);
        Assert.Equal(18m, s.Item(bolts.Id).AverageCost);

        // D — 150 loose bolts + 3 filters at the 10% maximum discount (Rs 85 off each)
        var d = Sell(s, 6795, null, (bolts.Id, 150, 0), (filter.Id, 3, 85));
        Assert.Equal(4500m + 2295m, d.Total);
        Assert.Equal(2700m + 1860m, d.CostTotal);

        // Returns: 1 box from the old box invoice (comes back as 100 pcs at the box cost), 2 ltr from Malik to his account
        var r1 = Return(s, c, bolts.Id, 1);
        Assert.Equal(2500m, r1.Total);
        Assert.Equal(1800m, r1.CostTotal);
        Assert.Equal(750m, s.Item(bolts.Id).StockQty);            // 800 − 150 + 100
        Assert.Equal(18m, s.Item(bolts.Id).AverageCost);
        var r2 = Return(s, b, oil.Id, 2, toBalance: true);
        Assert.Equal(2300m, r2.Total);
        Assert.Equal(1992.25m, r2.CostTotal);                     // 2 × 996.125

        // Damaged: 0.5 kg grease written off (0.5 × 1150 = 575 loss)
        s.Clock.Advance(TimeSpan.FromMinutes(5));
        s.Catalog.AdjustStock(s.Admin, grease.Id, -0.5m, AdjustmentReason.Damaged, "spilled");

        // 8 ltr oil sent back to the supplier at the bill price 1010; it cost us 996.125 → gain 8 × 13.875 = 111
        s.Clock.Advance(TimeSpan.FromMinutes(5));
        var pl1 = s.Purchases.GetPurchase(purchase.Id)!.Lines[0];
        s.Purchases.ReturnPurchase(s.Admin, new PurchaseReturnRequest
        {
            PurchaseId = purchase.Id, Lines = { new PurchaseReturnLineRequest { PurchaseLineId = pl1.Id, ItemId = oil.Id, Qty = 8, UnitPrice = 1010 } }
        });

        // Money: scrap sold 1,000 (other income), tea 600, electricity 2,500, Malik pays 5,000,
        // supplier paid 50,000, owner takes 2,000 home (drawings are not an expense).
        s.Accounts.RecordOther(s.Admin, s.CashId, MoneyTxnType.OtherIncome, 1000, "scrap");
        var cats = s.Expenses.GetCategories();
        s.Expenses.AddExpense(s.Admin, cats.Single(x => x.Name == "Tea & Refreshment").Id, s.CashId, 600, "tea");
        s.Expenses.AddExpense(s.Admin, cats.Single(x => x.Name == "Electricity").Id, s.CashId, 2500, "bill");
        s.Parties.ReceiveFromCustomer(s.Cashier, malik.Id, s.CashId, 5000, null);
        s.Parties.PaySupplier(s.Admin, punjab.Id, s.CashId, 50000, null);
        s.Accounts.RecordOther(s.Admin, s.CashId, MoneyTxnType.OwnerWithdrawal, 2000, "home");

        // Drawer: 100000 + 11225 + 2550 + 5000 + 6795 − 2500 + 1000 − 600 − 2500 + 5000 − 50000 − 2000 = 73,970; counted 100 short.
        var shift = s.Shifts.GetOpenShift()!;
        Assert.Equal(73970m, s.Shifts.GetSummary(shift.Id).ExpectedCash);
        s.Shifts.Close(s.Cashier, 73870, "100 short");

        // ================= The profit & loss, worked out by hand =================
        //   Sales (after discounts)      11225 + 12550 + 5000 + 6795       = 35,570
        //   Less returns                 2500 + 2300                        = −4,800
        //   Net sales                                                       = 30,770
        //   Cost of goods sold           28,458.75 − returned 3,792.25      = −24,666.50
        //   Gross profit                                                    =  6,103.50
        //   Other income +1,000, purchase return +111, damage −575, cash short −100
        //   Expenses 600 + 2,500                                            = −3,100
        //   NET PROFIT                                                      =  3,439.50
        var pl = s.Reports.ComputeProfit(day2, day2);
        Assert.Equal(35975m, pl.GrossBeforeDiscount);
        Assert.Equal(405m, pl.Discounts);                         // 7.5 × 20 + 3 × 85
        Assert.Equal(35570m, pl.Sales);
        Assert.Equal(4800m, pl.SalesReturns);
        Assert.Equal(30770m, pl.NetSales);
        Assert.Equal(28458.75m, pl.CostOfSales);
        Assert.Equal(3792.25m, pl.CostOfReturns);
        Assert.Equal(24666.5m, pl.Cogs);
        Assert.Equal(6103.5m, pl.GrossProfit);
        Assert.Equal(1000m, pl.OtherIncome);
        Assert.Equal(111m, pl.PurchaseReturnDifference);
        Assert.Equal(-575m, pl.StockAdjustments);
        Assert.Equal(-100m, pl.CashShortExcess);
        Assert.Equal(3100m, pl.TotalExpenses);
        Assert.Equal(3439.5m, pl.NetProfit);

        // ================= Proof: profit = growth in net worth (minus what the owner took home) =================
        Assert.Equal(worthBefore + pl.NetProfit - 2000, NetWorth(s));
        Assert.Equal(2700m, s.Parties.GetParty(malik.Id)!.Balance);          // 10000 − 2300 − 5000
        Assert.Equal(50495m, s.Parties.GetParty(punjab.Id)!.Balance);        // 108575 − 8080 − 50000
        Assert.Equal(73870m, s.Balance(s.CashId));
        Assert.Empty(s.Integrity.Check());

        // ================= Profit per item, each in its own unit =================
        var items = Run(s, ReportKind.ItemSales, day2).Sections[0];
        Assert.Equal(17.5m, Cell(items, oil.Name, "Qty sold"));
        Assert.Equal(2m, Cell(items, oil.Name, "Returned"));
        Assert.Equal(15.5m, Cell(items, oil.Name, "Net qty"));
        Assert.Equal("ltr", Row(items, oil.Name)[Col(items, "Unit")]);
        Assert.Equal(17675m, Cell(items, oil.Name, "Net sales"));
        Assert.Equal(2356m, Cell(items, oil.Name, "Profit"));              // 1125 + 1538.75 − 307.75
        Assert.Equal(625m, Cell(items, pipe.Name, "Profit"));               // 2.5 m × 250
        Assert.Equal(187.5m, Cell(items, grease.Name, "Profit"));           // 0.75 kg × 250
        Assert.Equal(435m, Cell(items, filter.Name, "Profit"));             // 3 × (765 − 620)
        // Bolts: 2 box (= 200 pcs) + 150 pcs sold, 1 box (= 100 pcs) back → 250 pcs, all shown in pieces.
        Assert.Equal(350m, Cell(items, bolts.Name, "Qty sold"));
        Assert.Equal(100m, Cell(items, bolts.Name, "Returned"));
        Assert.Equal(250m, Cell(items, bolts.Name, "Net qty"));
        Assert.Equal("pcs", Row(items, bolts.Name)[Col(items, "Unit")]);
        Assert.Equal(7000m, Cell(items, bolts.Name, "Net sales"));
        Assert.Equal(2500m, Cell(items, bolts.Name, "Profit"));             // 1400 + 1800 − 700
        Assert.Equal(pl.NetSales, ColSum(items, "Net sales"));
        Assert.Equal(pl.GrossProfit, ColSum(items, "Profit"));

        // ================= Every report shows the same numbers =================
        var plReport = Run(s, ReportKind.ProfitAndLoss, day2);
        Assert.Equal(30770m, Kpi(plReport, "Net sales"));
        Assert.Equal(6103.5m, Kpi(plReport, "Gross profit"));
        Assert.Equal(3100m, Kpi(plReport, "Expenses"));
        Assert.Equal(3439.5m, Kpi(plReport, "Net profit"));
        var sec = plReport.Sections[0];
        Assert.Equal(-575m, Cell(sec, "Stock adjustments (damage, loss, count)", "Amount"));
        Assert.Equal(111m, Cell(sec, "Purchase return difference", "Amount"));
        Assert.Equal(-600m, Cell(sec, "Tea & Refreshment", "Amount"));
        Assert.Equal(-2500m, Cell(sec, "Electricity", "Amount"));
        Assert.Equal(3439.5m, Cell(sec, "NET PROFIT", "Amount"));

        var daily = Run(s, ReportKind.DailyReport, day2);
        Assert.Equal(3439.5m, Kpi(daily, "Net profit"));
        Assert.Equal(73870m, Kpi(daily, "Closing cash"));
        var sold = daily.Sections.Single(x => x.Title == "Items Sold");
        Assert.Equal(350m, Cell(sold, bolts.Name, "Qty"));
        Assert.Equal("pcs", Row(sold, bolts.Name)[Col(sold, "Unit")]);

        Assert.Equal(pl.NetSales, ColSum(Run(s, ReportKind.CategorySales, day2).Sections[0], "Net sales"));
        Assert.Equal(pl.GrossProfit, ColSum(Run(s, ReportKind.CategorySales, day2).Sections[0], "Profit"));
        var stockValue = s.Catalog.GetItems().Sum(i => i.StockValue);
        Assert.Equal(stockValue, ColSum(Run(s, ReportKind.StockSummary, day2).Sections[0], "Closing value"));
        Assert.Equal(stockValue, Kpi(Run(s, ReportKind.CurrentStock, day2), "Stock value (cost)"));

        // Two-day report = setup day (0) + trading day.
        Assert.Equal(3439.5m, s.Reports.ComputeProfit(day1, day2).NetProfit);
    }

    [Fact]
    public void Selling_at_a_loss_and_a_month_with_more_expenses_than_profit_show_a_net_loss()
    {
        using var s = new TestShop();
        // Price was set below cost by mistake: every sale loses money, and the reports must say so.
        var belt = NewItem(s, "Fan Belt", "pcs", 500, 560, 10);
        var sale = Sell(s, 1500, null, (belt.Id, 3, 0));
        Assert.Equal(-180m, sale.Profit);
        var cat = s.Expenses.GetCategories().Single(x => x.Name == "Rent");
        s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 1000, "rent");

        var pl = s.Reports.ComputeProfit(s.Clock.Now, s.Clock.Now);
        Assert.Equal(-180m, pl.GrossProfit);
        Assert.Equal(-1180m, pl.NetProfit);
        var sec = Run(s, ReportKind.ProfitAndLoss, s.Clock.Now.Date).Sections[0];
        Assert.Equal(-1180m, Cell(sec, "NET LOSS", "Amount"));
        var items = Run(s, ReportKind.ItemSales, s.Clock.Now.Date).Sections[0];
        Assert.Equal(-180m, Cell(items, belt.Name, "Profit"));
    }
}
