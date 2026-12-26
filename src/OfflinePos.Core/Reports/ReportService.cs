using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Reports;

/// <summary>Figures behind the P&amp;L. Shared by the P&amp;L, the daily report and the dashboard so they always agree.</summary>
public sealed class ProfitFigures
{
    public int InvoiceCount { get; set; }
    public decimal GrossBeforeDiscount { get; set; }
    public decimal Discounts { get; set; }
    public decimal Sales { get; set; }
    public decimal SalesReturns { get; set; }
    /// <summary>Workshop service revenue; not part of <see cref="Sales"/> (goods).</summary>
    public decimal ServiceCharges { get; set; }
    public decimal NetSales => Sales + ServiceCharges - SalesReturns;
    public decimal CostOfSales { get; set; }
    public decimal CostOfReturns { get; set; }
    public decimal Cogs => CostOfSales - CostOfReturns;
    public decimal GrossProfit => NetSales - Cogs;
    public decimal OtherIncome { get; set; }
    public decimal PurchaseReturnDifference { get; set; }
    public decimal StockAdjustments { get; set; }
    public decimal CashShortExcess { get; set; }
    public List<(string Category, decimal Amount)> Expenses { get; } = new();
    public decimal TotalExpenses => Expenses.Sum(e => e.Amount);
    public decimal NetProfit => GrossProfit + OtherIncome + PurchaseReturnDifference + StockAdjustments + CashShortExcess - TotalExpenses;
    public decimal GrossMarginPercent => NetSales == 0 ? 0 : Math.Round(GrossProfit / NetSales * 100, 2);
}

public sealed class DashboardData
{
    public decimal TodaySales { get; set; }
    public int TodayInvoices { get; set; }
    public decimal TodayGrossProfit { get; set; }
    public decimal TodayExpenses { get; set; }
    public decimal TodayNetProfit { get; set; }
    public decimal MonthSales { get; set; }
    public decimal MonthNetProfit { get; set; }
    public decimal CashInHand { get; set; }
    public decimal BankBalance { get; set; }
    public decimal Receivables { get; set; }
    public decimal Payables { get; set; }
    public decimal StockValue { get; set; }
    public int ItemCount { get; set; }
    public List<Item> LowStock { get; set; } = new();
    public List<(DateTime Day, decimal Sales, decimal Profit)> Last7Days { get; set; } = new();
    /// <summary>Net sales and gross profit per day for the last 30 days (oldest first).</summary>
    public List<(DateTime Day, decimal Sales, decimal Profit)> Last30Days { get; set; } = new();
    /// <summary>Net sales this month by category, largest first.</summary>
    public List<(string Category, decimal Sales)> MonthByCategory { get; set; } = new();
    public decimal YesterdaySales { get; set; }
    public decimal MonthGrossProfit { get; set; }
    public List<(string Item, decimal Qty, decimal Amount)> TopItemsToday { get; set; } = new();
}

public sealed class ReportService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public ReportService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public ReportResult Run(Actor actor, ReportParameters p)
    {
        if (p.Kind != ReportKind.Receivables && p.Kind != ReportKind.PartyLedger)
            actor.Demand(Permission.ViewReports);
        else if (!actor.Can(Permission.ViewReports) && !actor.Can(Permission.ReceiveCustomerPayment))
            actor.Demand(Permission.ViewReports);
        if (p.To < p.From) (p.From, p.To) = (p.To, p.From);

        var r = p.Kind switch
        {
            ReportKind.DailyReport => DailyReport(p.From),
            ReportKind.ProfitAndLoss => ProfitAndLoss(p.From, p.To),
            ReportKind.SalesRegister => SalesRegister(p.From, p.To, p.UserId),
            ReportKind.ItemSales => ItemSales(p.From, p.To, p.CategoryId, p.UserId),
            ReportKind.CategorySales => CategorySales(p.From, p.To, p.UserId),
            ReportKind.StockSummary => StockSummary(p.From, p.To, p.CategoryId),
            ReportKind.CurrentStock => CurrentStock(p.CategoryId),
            ReportKind.LowStock => LowStock(p.CategoryId),
            ReportKind.ItemLedger => ItemLedger(p.ItemId ?? throw new BusinessException("Select an item."), p.From, p.To),
            ReportKind.DeadStock => DeadStock(p.Days),
            ReportKind.PurchaseRegister => PurchaseRegister(p.From, p.To),
            ReportKind.SaleReturns => SaleReturns(p.From, p.To, p.UserId),
            ReportKind.PurchaseReturns => PurchaseReturns(p.From, p.To),
            ReportKind.StockAdjustments => StockAdjustments(p.From, p.To),
            ReportKind.Expenses => Expenses(p.From, p.To),
            ReportKind.AccountBook => AccountBook(p.AccountId ?? throw new BusinessException("Select an account."), p.From, p.To),
            ReportKind.Receivables => PartyBalances(PartyType.Customer),
            ReportKind.Payables => PartyBalances(PartyType.Supplier),
            ReportKind.PartyLedger => PartyLedger(p.PartyId ?? throw new BusinessException("Select a customer or supplier."), p.From, p.To),
            ReportKind.Shifts => Shifts(p.From, p.To, p.UserId),
            ReportKind.Cashiers => Cashiers(p.From, p.To),
            ReportKind.AuditLog => Audit(p.From, p.To),
            ReportKind.ShelfCountSheet => ShelfCountSheet(p.Shelf, p.CategoryId),
            ReportKind.PutAwayList => PutAwayList(p.PurchaseId ?? throw new BusinessException("Select a purchase.")),
            _ => throw new BusinessException("Unknown report.")
        };
        if (p.UserId != null && (ReportCatalog.All.FirstOrDefault(i => i.Kind == p.Kind)?.UsesUser ?? false))
        {
            using var db = _db.Create();
            var name = db.Users.AsNoTracking().Where(u => u.Id == p.UserId).Select(u => u.FullName).FirstOrDefault();
            r.Period = $"{r.Period}  ·  User: {name}";
        }
        r.GeneratedAt = _clock.Now;
        return r;
    }

    private static string PeriodText(DateTime from, DateTime to) =>
        from.Date == to.Date ? from.ToString("dd MMM yyyy") : $"{from:dd MMM yyyy} – {to:dd MMM yyyy}";

    // =====================================================================
    // Shared profit computation
    // =====================================================================
    public ProfitFigures ComputeProfit(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        return ComputeProfit(db, DateRange.From(from), DateRange.ToExclusive(to));
    }

    private static ProfitFigures ComputeProfit(PosDbContext db, DateTime start, DateTime end)
    {
        var f = new ProfitFigures();
        var sales = db.Sales.AsNoTracking().Where(s => s.Date >= start && s.Date < end)
            .Select(s => new { s.GrossAmount, s.LineDiscount, s.BillDiscount, s.Total, s.CostTotal, s.ServiceCharge }).ToList();
        f.InvoiceCount = sales.Count;
        f.GrossBeforeDiscount = sales.Sum(s => s.GrossAmount);
        f.Discounts = sales.Sum(s => s.LineDiscount + s.BillDiscount);
        f.ServiceCharges = sales.Sum(s => s.ServiceCharge);
        f.Sales = sales.Sum(s => s.Total) - f.ServiceCharges;
        f.CostOfSales = sales.Sum(s => s.CostTotal);

        var returns = db.SaleReturns.AsNoTracking().Where(r => r.Date >= start && r.Date < end)
            .Select(r => new { r.Total, r.CostTotal }).ToList();
        f.SalesReturns = returns.Sum(r => r.Total);
        f.CostOfReturns = returns.Sum(r => r.CostTotal);

        var money = db.MoneyTransactions.AsNoTracking().Where(t => t.Date >= start && t.Date < end &&
                (t.Type == MoneyTxnType.OtherIncome || t.Type == MoneyTxnType.CashShortExcess))
            .Select(t => new { t.Type, t.AmountIn, t.AmountOut }).ToList();
        f.OtherIncome = money.Where(t => t.Type == MoneyTxnType.OtherIncome).Sum(t => t.AmountIn - t.AmountOut);
        f.CashShortExcess = money.Where(t => t.Type == MoneyTxnType.CashShortExcess).Sum(t => t.AmountIn - t.AmountOut);

        f.PurchaseReturnDifference = db.PurchaseReturns.AsNoTracking().Where(r => r.Date >= start && r.Date < end)
            .Select(r => new { r.Total, r.CostTotal }).ToList().Sum(r => r.Total - r.CostTotal);
        f.StockAdjustments = db.StockAdjustments.AsNoTracking()
            .Where(a => a.Date >= start && a.Date < end && a.Reason != AdjustmentReason.OpeningStock)
            .Select(a => a.ValueChange).ToList().Sum();

        var exp = db.Expenses.AsNoTracking().Where(e => e.Date >= start && e.Date < end)
            .Select(e => new { e.Category!.Name, e.Amount }).ToList()
            .GroupBy(e => e.Name).Select(g => (g.Key, g.Sum(x => x.Amount))).OrderByDescending(x => x.Item2);
        f.Expenses.AddRange(exp);
        return f;
    }

    private static void AddProfitSection(ReportResult r, ProfitFigures f, string title = "Profit & Loss")
    {
        var s = new ReportSection(title, new ReportColumn("Particulars", Width: 3), new ReportColumn("Amount", ColKind.Money)) { ShowTotals = false };
        s.AddStyled(RowStyle.Heading, "Revenue", null);
        s.Add($"Sales before discount ({f.InvoiceCount} invoices)", f.GrossBeforeDiscount);
        s.Add("Less: discounts given", -f.Discounts);
        s.Add("Sales", f.Sales);
        s.Add("Service charges", f.ServiceCharges);
        s.Add("Less: sales returns", -f.SalesReturns);
        s.AddStyled(RowStyle.Bold, "Net sales", f.NetSales);
        s.AddStyled(RowStyle.Heading, "Cost of goods sold", null);
        s.Add("Cost of goods sold", -f.CostOfSales);
        s.Add("Add back: cost of returned goods", f.CostOfReturns);
        s.AddStyled(f.GrossProfit >= 0 ? RowStyle.Positive : RowStyle.Negative, $"Gross profit ({f.GrossMarginPercent:0.##}% margin)", f.GrossProfit);
        s.AddStyled(RowStyle.Heading, "Other income / (loss)", null);
        s.Add("Other income", f.OtherIncome);
        s.Add("Purchase return difference", f.PurchaseReturnDifference);
        s.Add("Stock adjustments (damage, loss, count)", f.StockAdjustments);
        s.Add("Cash short / excess", f.CashShortExcess);
        s.AddStyled(RowStyle.Heading, "Expenses", null);
        foreach (var (cat, amt) in f.Expenses) s.Add(cat, -amt);
        s.AddStyled(RowStyle.Bold, "Total expenses", -f.TotalExpenses);
        s.AddStyled(f.NetProfit >= 0 ? RowStyle.Positive : RowStyle.Negative, f.NetProfit >= 0 ? "NET PROFIT" : "NET LOSS", f.NetProfit);
        r.Sections.Add(s);
    }

    // =====================================================================
    // Summary reports
    // =====================================================================
    public ReportResult ProfitAndLoss(DateTime from, DateTime to)
    {
        var r = new ReportResult { Title = "Profit & Loss Statement", Period = PeriodText(from, to) };
        var f = ComputeProfit(from, to);
        r.Kpis.Add(new ReportKpi("Net sales", f.NetSales, Tone: Tone.Accent));
        r.Kpis.Add(new ReportKpi("Gross profit", f.GrossProfit, Tone: f.GrossProfit >= 0 ? Tone.Positive : Tone.Negative));
        r.Kpis.Add(new ReportKpi("Expenses", f.TotalExpenses));
        r.Kpis.Add(new ReportKpi("Net profit", f.NetProfit, Tone: f.NetProfit >= 0 ? Tone.Positive : Tone.Negative));
        AddProfitSection(r, f);
        return r;
    }

    public ReportResult DailyReport(DateTime day)
    {
        var start = DateRange.From(day);
        var end = DateRange.ToExclusive(day);
        using var db = _db.Create();
        var r = new ReportResult { Title = "Daily Report", Period = day.ToString("dddd, dd MMMM yyyy") };
        var f = ComputeProfit(db, start, end);

        // ---- Cash & bank ----
        var accounts = db.Accounts.AsNoTracking().OrderByDescending(a => a.IsSystem).ThenBy(a => a.Name).ToList();
        var before = db.MoneyTransactions.AsNoTracking().Where(t => t.Date < start)
            .Select(t => new { t.AccountId, t.AmountIn, t.AmountOut }).ToList()
            .GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => x.AmountIn - x.AmountOut));
        var dayTx = db.MoneyTransactions.AsNoTracking().Where(t => t.Date >= start && t.Date < end).ToList();
        var cashSec = new ReportSection("Cash & Bank Balances",
            new ReportColumn("Account", Width: 2), new ReportColumn("Opening", ColKind.Money, true),
            new ReportColumn("Received", ColKind.Money, true), new ReportColumn("Paid out", ColKind.Money, true),
            new ReportColumn("Closing", ColKind.Money, true));
        decimal cashClosing = 0, totalClosing = 0;
        foreach (var a in accounts)
        {
            before.TryGetValue(a.Id, out var open);
            var tin = dayTx.Where(t => t.AccountId == a.Id).Sum(t => t.AmountIn);
            var tout = dayTx.Where(t => t.AccountId == a.Id).Sum(t => t.AmountOut);
            if (!a.IsActive && open == 0 && tin == 0 && tout == 0) continue;
            var close = open + tin - tout;
            if (a.IsSystem) cashClosing = close;
            totalClosing += close;
            cashSec.Add(a.Name, open, tin, tout, close);
        }

        r.Kpis.Add(new ReportKpi("Net sales", f.NetSales, Tone: Tone.Accent));
        r.Kpis.Add(new ReportKpi("Gross profit", f.GrossProfit, Tone: f.GrossProfit >= 0 ? Tone.Positive : Tone.Negative));
        r.Kpis.Add(new ReportKpi("Expenses", f.TotalExpenses));
        r.Kpis.Add(new ReportKpi("Net profit", f.NetProfit, Tone: f.NetProfit >= 0 ? Tone.Positive : Tone.Negative));
        r.Kpis.Add(new ReportKpi("Closing cash", cashClosing));
        r.Sections.Add(cashSec);

        // ---- Money by type ----
        var flow = new ReportSection("Money In / Out by Type", new ReportColumn("Type", Width: 2),
            new ReportColumn("In", ColKind.Money, true), new ReportColumn("Out", ColKind.Money, true));
        foreach (var g in dayTx.GroupBy(t => t.Type).OrderBy(g => g.Key))
            flow.Add(TxnTypeName(g.Key), g.Sum(t => t.AmountIn), g.Sum(t => t.AmountOut));
        r.Sections.Add(flow);

        // ---- Sales summary ----
        var sales = db.Sales.AsNoTracking().Include(s => s.Payments).ThenInclude(p => p.Account)
            .Where(s => s.Date >= start && s.Date < end).AsSplitQuery().ToList();
        var ss = new ReportSection("Sales Summary", new ReportColumn("Particulars", Width: 3), new ReportColumn("Amount", ColKind.Money)) { ShowTotals = false };
        ss.Add($"Invoices: {sales.Count}", null);
        ss.Add("Sales before discount", f.GrossBeforeDiscount);
        ss.Add("Discounts given", f.Discounts);
        ss.AddStyled(RowStyle.Bold, "Sales (net of discount)", f.Sales);
        ss.Add("Service charges", f.ServiceCharges);
        foreach (var g in sales.SelectMany(s => s.Payments).GroupBy(p => p.Account?.Name ?? "?"))
            ss.Add($"   Received in {g.Key}", g.Sum(p => p.Amount));
        ss.Add("   On credit (customer accounts)", sales.Sum(s => s.CreditAmount));
        ss.Add("Sales returns", -f.SalesReturns);
        ss.AddStyled(RowStyle.Bold, "Net sales", f.NetSales);
        r.Sections.Add(ss);

        AddProfitSection(r, f);

        // ---- Stock value ----
        var mv = db.StockMovements.AsNoTracking().Where(m => m.Date < end)
            .Select(m => new { m.Date, m.Type, m.ValueIn, m.ValueOut }).ToList();
        var openingValue = mv.Where(m => m.Date < start).Sum(m => m.ValueIn - m.ValueOut);
        var today = mv.Where(m => m.Date >= start).ToList();
        var st = new ReportSection("Stock Value (at cost)", new ReportColumn("Particulars", Width: 3), new ReportColumn("Amount", ColKind.Money)) { ShowTotals = false };
        st.AddStyled(RowStyle.Bold, "Opening stock value", openingValue);
        st.Add("Add: purchases", today.Where(m => m.Type == StockMovementType.Purchase).Sum(m => m.ValueIn));
        st.Add("Add: opening stock entered", today.Where(m => m.Type == StockMovementType.Opening).Sum(m => m.ValueIn - m.ValueOut));
        st.Add("Add: sales returns", today.Where(m => m.Type == StockMovementType.SaleReturn).Sum(m => m.ValueIn));
        st.Add("Less: cost of goods sold", -today.Where(m => m.Type == StockMovementType.Sale).Sum(m => m.ValueOut));
        st.Add("Less: purchase returns", -today.Where(m => m.Type == StockMovementType.PurchaseReturn).Sum(m => m.ValueOut));
        st.Add("Adjustments", today.Where(m => m.Type is StockMovementType.AdjustmentIn or StockMovementType.AdjustmentOut or StockMovementType.UnitConversion).Sum(m => m.ValueIn - m.ValueOut));
        st.AddStyled(RowStyle.Bold, "Closing stock value", openingValue + today.Sum(m => m.ValueIn - m.ValueOut));
        r.Sections.Add(st);

        // ---- Items sold ----
        var conv = new UnitConverter(db);
        var lines = db.SaleLines.AsNoTracking().Where(l => l.Sale!.Date >= start && l.Sale.Date < end)
            .Select(l => new { l.ItemId, l.ItemName, l.UnitSymbol, l.Qty, l.LineTotal, l.CostTotal, l.Sale!.Date }).ToList()
            .Select(l => new { l.ItemId, l.ItemName, UnitSymbol = conv.CurrentUnit(l.ItemId) ?? l.UnitSymbol, Qty = conv.ToCurrent(l.ItemId, l.Date, l.UnitSymbol, l.Qty), l.LineTotal, l.CostTotal }).ToList();
        var items = new ReportSection("Items Sold", new ReportColumn("Item", Width: 3), new ReportColumn("Qty", ColKind.Qty),
            new ReportColumn("Unit"), new ReportColumn("Sales", ColKind.Money, true), new ReportColumn("Cost", ColKind.Money, true),
            new ReportColumn("Profit", ColKind.Money, true));
        foreach (var g in lines.GroupBy(l => l.ItemId).OrderByDescending(g => g.Sum(x => x.LineTotal)))
        {
            var sale = g.Sum(x => x.LineTotal);
            var cost = g.Sum(x => x.CostTotal);
            items.Add(g.First().ItemName, g.Sum(x => x.Qty), g.First().UnitSymbol, sale, cost, sale - cost);
        }
        r.Sections.Add(items);

        // ---- Expenses ----
        var exps = db.Expenses.AsNoTracking().Include(e => e.Category).Include(e => e.Account)
            .Where(e => e.Date >= start && e.Date < end).OrderBy(e => e.Id).ToList();
        var es = new ReportSection("Expenses", new ReportColumn("No."), new ReportColumn("Time"), new ReportColumn("Category", Width: 1.5),
            new ReportColumn("Description", Width: 2.5), new ReportColumn("Paid from"), new ReportColumn("Amount", ColKind.Money, true));
        foreach (var e in exps) es.Add(e.ExpenseNo, e.Date.ToString("HH:mm"), e.Category?.Name, e.Description, e.Account?.Name, e.Amount);
        r.Sections.Add(es);

        // ---- Party balances at end of day ----
        var party = db.PartyTransactions.AsNoTracking().Where(t => t.Date < end)
            .Select(t => new { t.Party!.Type, t.Debit, t.Credit }).ToList();
        var pb = new ReportSection("Receivables & Payables (end of day)", new ReportColumn("Particulars", Width: 3), new ReportColumn("Amount", ColKind.Money)) { ShowTotals = false };
        pb.Add("Customers owe the shop", party.Where(x => x.Type == PartyType.Customer).Sum(x => x.Debit - x.Credit));
        pb.Add("Shop owes suppliers", party.Where(x => x.Type == PartyType.Supplier).Sum(x => x.Credit - x.Debit));
        r.Sections.Add(pb);
        return r;
    }

    public DashboardData Dashboard()
    {
        using var db = _db.Create();
        var now = _clock.Now;
        var today = now.Date;
        var d = new DashboardData();
        var t = ComputeProfit(db, today, today.AddDays(1));
        d.TodaySales = t.NetSales;
        d.TodayInvoices = t.InvoiceCount;
        d.TodayGrossProfit = t.GrossProfit;
        d.TodayExpenses = t.TotalExpenses;
        d.TodayNetProfit = t.NetProfit;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var m = ComputeProfit(db, monthStart, today.AddDays(1));
        d.MonthSales = m.NetSales;
        d.MonthNetProfit = m.NetProfit;

        var accounts = db.Accounts.AsNoTracking().ToList();
        d.CashInHand = accounts.Where(a => a.IsSystem).Sum(a => a.Balance);
        d.BankBalance = accounts.Where(a => !a.IsSystem).Sum(a => a.Balance);
        var parties = db.Parties.AsNoTracking().Select(p => new { p.Type, p.Balance }).ToList();
        d.Receivables = parties.Where(p => p.Type == PartyType.Customer && p.Balance > 0).Sum(p => p.Balance);
        d.Payables = parties.Where(p => p.Type == PartyType.Supplier && p.Balance > 0).Sum(p => p.Balance);

        var items = db.Items.AsNoTracking().Include(i => i.Unit).Where(i => i.IsActive).ToList();
        d.ItemCount = items.Count;
        d.StockValue = db.Items.AsNoTracking().Select(i => i.StockValue).ToList().Sum();
        d.LowStock = items.Where(i => i.IsLowStock).OrderBy(i => i.ReorderLevel == 0 ? 0 : i.StockQty / i.ReorderLevel).ThenBy(i => i.Name).ToList();

        var start30 = today.AddDays(-29);
        var s30 = db.Sales.AsNoTracking().Where(s => s.Date >= start30).Select(s => new { s.Date, s.Total, s.CostTotal }).ToList();
        var r30 = db.SaleReturns.AsNoTracking().Where(s => s.Date >= start30).Select(s => new { s.Date, s.Total, s.CostTotal }).ToList();
        for (var day = start30; day <= today; day = day.AddDays(1))
        {
            var ds = s30.Where(x => x.Date.Date == day).ToList();
            var dr = r30.Where(x => x.Date.Date == day).ToList();
            var sales = ds.Sum(x => x.Total) - dr.Sum(x => x.Total);
            var profit = sales - (ds.Sum(x => x.CostTotal) - dr.Sum(x => x.CostTotal));
            d.Last30Days.Add((day, sales, profit));
        }
        d.Last7Days = d.Last30Days.Skip(23).ToList();
        d.YesterdaySales = d.Last30Days[^2].Sales;
        d.MonthGrossProfit = m.GrossProfit;

        // Sales by category this month (net of returns).
        var catSales = db.SaleLines.AsNoTracking().Where(l => l.Sale!.Date >= monthStart)
            .Select(l => new { Cat = l.Item!.Category!.Name, l.LineTotal }).ToList()
            .GroupBy(x => x.Cat).ToDictionary(g => g.Key, g => g.Sum(x => x.LineTotal));
        foreach (var r in db.SaleReturnLines.AsNoTracking()
                     .Join(db.SaleReturns, l => l.SaleReturnId, r => r.Id, (l, r) => new { l.ItemId, l.LineTotal, r.Date })
                     .Where(x => x.Date >= monthStart)
                     .Join(db.Items, x => x.ItemId, i => i.Id, (x, i) => new { Cat = i.Category!.Name, x.LineTotal }).ToList())
            catSales[r.Cat] = (catSales.TryGetValue(r.Cat, out var v) ? v : 0) - r.LineTotal;
        d.MonthByCategory = catSales.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).Select(kv => (kv.Key, kv.Value)).ToList();

        var conv = new UnitConverter(db);
        d.TopItemsToday = db.SaleLines.AsNoTracking().Where(l => l.Sale!.Date >= today)
            .Select(l => new { l.ItemId, l.ItemName, l.Qty, l.LineTotal, l.UnitSymbol, l.Sale!.Date }).ToList()
            .Select(l => new { l.ItemId, l.ItemName, Qty = conv.ToCurrent(l.ItemId, l.Date, l.UnitSymbol, l.Qty), l.LineTotal })
            .GroupBy(l => l.ItemId)
            .Select(g => (g.First().ItemName, g.Sum(x => x.Qty), g.Sum(x => x.LineTotal)))
            .OrderByDescending(x => x.Item3).Take(5).ToList();
        return d;
    }

    // =====================================================================
    // Sales reports
    // =====================================================================
    public ReportResult SalesRegister(DateTime from, DateTime to, int? userId = null)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var sales = db.Sales.AsNoTracking().Include(s => s.Customer).Include(s => s.User)
            .Where(s => s.Date >= start && s.Date < end && (userId == null || s.UserId == userId)).OrderBy(s => s.Id).ToList();
        var r = new ReportResult { Title = "Sales Register", Period = PeriodText(from, to) };
        var s = new ReportSection("Invoices", new ReportColumn("Invoice"), new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3),
            new ReportColumn("Customer", Width: 1.6), new ReportColumn("User"), new ReportColumn("Gross", ColKind.Money, true),
            new ReportColumn("Discount", ColKind.Money, true), new ReportColumn("Service", ColKind.Money, true), new ReportColumn("Net", ColKind.Money, true),
            new ReportColumn("Paid", ColKind.Money, true), new ReportColumn("Credit", ColKind.Money, true),
            new ReportColumn("Returned", ColKind.Money, true), new ReportColumn("Cost", ColKind.Money, true),
            new ReportColumn("Profit", ColKind.Money, true));
        foreach (var x in sales)
            s.AddStyled(x.DiscountOverridden ? RowStyle.Warning : RowStyle.Normal,
                x.InvoiceNo, x.Date, x.BuyerName ?? "Walk-in", x.User?.Username, x.GrossAmount, x.TotalDiscount, x.ServiceCharge, x.Total,
                x.PaidAmount, x.CreditAmount, x.ReturnedAmount, x.CostTotal, x.Total - x.CostTotal);
        r.Sections.Add(s);
        var total = sales.Sum(x => x.Total);
        r.Kpis.Add(new ReportKpi("Invoices", sales.Count, ColKind.Integer));
        r.Kpis.Add(new ReportKpi("Sales", total, Tone: Tone.Accent));
        r.Kpis.Add(new ReportKpi("Discount", sales.Sum(x => x.TotalDiscount)));
        r.Kpis.Add(new ReportKpi("Avg. bill", sales.Count == 0 ? 0 : Money.Round(total / sales.Count)));
        r.Kpis.Add(new ReportKpi("Profit (before returns)", total - sales.Sum(x => x.CostTotal), Tone: Tone.Positive));
        r.Notes.Add("Returned = value later returned against the invoice (on any date). Highlighted rows had a discount override by an administrator.");
        return r;
    }

    private sealed record ItemAgg(int ItemId, string Name, string Category, string Unit, decimal Qty, decimal Sales, decimal Cost,
        decimal RetQty, decimal RetSales, decimal RetCost)
    {
        public decimal NetQty => Qty - RetQty;
        public decimal NetSales => Sales - RetSales;
        public decimal NetCost => Cost - RetCost;
        public decimal Profit => NetSales - NetCost;
        public decimal Margin => NetSales == 0 ? 0 : Math.Round(Profit / NetSales * 100, 2);
    }

    private static List<ItemAgg> AggregateItems(PosDbContext db, DateTime start, DateTime end, int? userId = null)
    {
        var conv = new UnitConverter(db);
        var lines = db.SaleLines.AsNoTracking().Where(l => l.Sale!.Date >= start && l.Sale.Date < end && (userId == null || l.Sale.UserId == userId))
            .Select(l => new { l.ItemId, l.Qty, l.LineTotal, l.CostTotal, l.UnitSymbol, l.Sale!.Date }).ToList()
            .Select(l => new { l.ItemId, Qty = conv.ToCurrent(l.ItemId, l.Date, l.UnitSymbol, l.Qty), l.LineTotal, l.CostTotal }).ToList();
        var retRaw = db.SaleReturnLines.AsNoTracking()
            .Join(db.SaleReturns, l => l.SaleReturnId, r => r.Id, (l, r) => new { l.ItemId, l.SaleLineId, l.Qty, l.LineTotal, l.CostTotal, r.Date, r.UserId })
            .Where(x => x.Date >= start && x.Date < end && (userId == null || x.UserId == userId)).ToList();
        // A return is counted in the unit of the invoice line it came from.
        var lineIds = retRaw.Where(x => x.SaleLineId != null).Select(x => x.SaleLineId!.Value).Distinct().ToList();
        var origin = db.SaleLines.AsNoTracking().Where(l => lineIds.Contains(l.Id))
            .Select(l => new { l.Id, l.UnitSymbol, l.Sale!.Date }).ToList().ToDictionary(l => l.Id);
        var rets = retRaw.Select(x =>
        {
            var (date, unit) = x.SaleLineId != null && origin.TryGetValue(x.SaleLineId.Value, out var o) ? (o.Date, o.UnitSymbol) : (x.Date, (string?)null);
            return new { x.ItemId, Qty = conv.ToCurrent(x.ItemId, date, unit, x.Qty), x.LineTotal, x.CostTotal };
        }).ToList();
        var ids = lines.Select(l => l.ItemId).Concat(rets.Select(r => r.ItemId)).Distinct().ToList();
        var items = db.Items.AsNoTracking().Include(i => i.Category).Include(i => i.Unit).Where(i => ids.Contains(i.Id)).ToDictionary(i => i.Id);
        return ids.Select(id =>
        {
            var it = items[id];
            var l = lines.Where(x => x.ItemId == id).ToList();
            var rr = rets.Where(x => x.ItemId == id).ToList();
            return new ItemAgg(id, it.Name, it.Category?.Name ?? "", it.Unit?.Symbol ?? "",
                l.Sum(x => x.Qty), l.Sum(x => x.LineTotal), l.Sum(x => x.CostTotal),
                rr.Sum(x => x.Qty), rr.Sum(x => x.LineTotal), rr.Sum(x => x.CostTotal));
        }).ToList();
    }

    public ReportResult ItemSales(DateTime from, DateTime to, int? categoryId, int? userId = null)
    {
        using var db = _db.Create();
        var aggs = AggregateItems(db, DateRange.From(from), DateRange.ToExclusive(to), userId);
        if (categoryId != null)
        {
            var catName = db.Categories.Find(categoryId)?.Name;
            aggs = aggs.Where(a => a.Category == catName).ToList();
        }
        var r = new ReportResult { Title = "Item-wise Sales & Profit", Period = PeriodText(from, to) };
        var s = new ReportSection("Items", new ReportColumn("Item", Width: 2.5), new ReportColumn("Category", Width: 1.3),
            new ReportColumn("Qty sold", ColKind.Qty, true), new ReportColumn("Returned", ColKind.Qty, true), new ReportColumn("Net qty", ColKind.Qty, true),
            new ReportColumn("Unit"), new ReportColumn("Net sales", ColKind.Money, true), new ReportColumn("Cost", ColKind.Money, true),
            new ReportColumn("Profit", ColKind.Money, true), new ReportColumn("Margin %", ColKind.Percent));
        foreach (var a in aggs.OrderByDescending(a => a.NetSales))
            s.AddStyled(a.Profit < 0 ? RowStyle.Negative : RowStyle.Normal,
                a.Name, a.Category, a.Qty, a.RetQty, a.NetQty, a.Unit, a.NetSales, a.NetCost, a.Profit, a.Margin);
        r.Sections.Add(s);
        var ns = aggs.Sum(a => a.NetSales);
        var pr = aggs.Sum(a => a.Profit);
        r.Kpis.Add(new ReportKpi("Items sold", aggs.Count, ColKind.Integer));
        r.Kpis.Add(new ReportKpi("Net sales", ns, Tone: Tone.Accent));
        r.Kpis.Add(new ReportKpi("Profit", pr, Tone: pr >= 0 ? Tone.Positive : Tone.Negative));
        r.Kpis.Add(new ReportKpi("Margin", ns == 0 ? 0 : Math.Round(pr / ns * 100, 2), ColKind.Percent));
        return r;
    }

    public ReportResult CategorySales(DateTime from, DateTime to, int? userId = null)
    {
        using var db = _db.Create();
        var aggs = AggregateItems(db, DateRange.From(from), DateRange.ToExclusive(to), userId);
        var r = new ReportResult { Title = "Category-wise Sales & Profit", Period = PeriodText(from, to) };
        var s = new ReportSection("Categories", new ReportColumn("Category", Width: 2.5), new ReportColumn("Items", ColKind.Integer, true),
            new ReportColumn("Net sales", ColKind.Money, true), new ReportColumn("Cost", ColKind.Money, true),
            new ReportColumn("Profit", ColKind.Money, true), new ReportColumn("Margin %", ColKind.Percent), new ReportColumn("Share %", ColKind.Percent));
        var total = aggs.Sum(a => a.NetSales);
        foreach (var g in aggs.GroupBy(a => a.Category).OrderByDescending(g => g.Sum(a => a.NetSales)))
        {
            var ns = g.Sum(a => a.NetSales);
            var pr = g.Sum(a => a.Profit);
            s.Add(g.Key, g.Count(), ns, g.Sum(a => a.NetCost), pr, ns == 0 ? 0m : Math.Round(pr / ns * 100, 2), total == 0 ? 0m : Math.Round(ns / total * 100, 2));
        }
        r.Sections.Add(s);
        return r;
    }

    public ReportResult SaleReturns(DateTime from, DateTime to, int? userId = null)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var rets = db.SaleReturns.AsNoTracking().Include(x => x.Sale).Include(x => x.Customer).Include(x => x.RefundAccount)
            .Include(x => x.User).Include(x => x.Lines).Where(x => x.Date >= start && x.Date < end && (userId == null || x.UserId == userId)).OrderBy(x => x.Id).AsSplitQuery().ToList();
        var r = new ReportResult { Title = "Sales Returns", Period = PeriodText(from, to) };
        var s = new ReportSection("Returns", new ReportColumn("Return"), new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3),
            new ReportColumn("Invoice"), new ReportColumn("Customer", Width: 1.5), new ReportColumn("Items", Width: 2.5),
            new ReportColumn("Total", ColKind.Money, true), new ReportColumn("Refunded", ColKind.Money, true),
            new ReportColumn("To account", ColKind.Money, true), new ReportColumn("Cost", ColKind.Money, true), new ReportColumn("Reason", Width: 1.5));
        foreach (var x in rets)
            s.Add(x.ReturnNo, x.Date, x.Sale?.InvoiceNo ?? "-", x.Customer?.Name ?? "Walk-in",
                string.Join(", ", x.Lines.Select(l => $"{l.ItemName} ×{l.Qty:0.###}")), x.Total, x.RefundAmount, x.CreditAmount, x.CostTotal, x.Reason);
        r.Sections.Add(s);
        return r;
    }

    public ReportResult Cashiers(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var sales = db.Sales.AsNoTracking().Include(x => x.User).Where(x => x.Date >= start && x.Date < end).ToList();
        var rets = db.SaleReturns.AsNoTracking().Include(x => x.User).Where(x => x.Date >= start && x.Date < end).ToList();
        var r = new ReportResult { Title = "Sales by User", Period = PeriodText(from, to) };
        var s = new ReportSection("Users", new ReportColumn("User", Width: 2), new ReportColumn("Invoices", ColKind.Integer, true),
            new ReportColumn("Sales", ColKind.Money, true), new ReportColumn("Discount given", ColKind.Money, true),
            new ReportColumn("Overrides", ColKind.Integer, true), new ReportColumn("Returns", ColKind.Money, true), new ReportColumn("Avg. bill", ColKind.Money));
        var names = sales.Select(x => x.User?.FullName ?? "?").Concat(rets.Select(x => x.User?.FullName ?? "?")).Distinct();
        foreach (var n in names.OrderBy(x => x))
        {
            var us = sales.Where(x => (x.User?.FullName ?? "?") == n).ToList();
            var ur = rets.Where(x => (x.User?.FullName ?? "?") == n).ToList();
            var tot = us.Sum(x => x.Total);
            s.Add(n, us.Count, tot, us.Sum(x => x.TotalDiscount), us.Count(x => x.DiscountOverridden), ur.Sum(x => x.Total),
                us.Count == 0 ? 0m : Money.Round(tot / us.Count));
        }
        r.Sections.Add(s);
        return r;
    }

    // =====================================================================
    // Stock reports
    // =====================================================================
    public ReportResult StockSummary(DateTime from, DateTime to, int? categoryId)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var itemsQ = db.Items.AsNoTracking().Include(i => i.Category).Include(i => i.Unit).AsQueryable();
        if (categoryId != null) itemsQ = itemsQ.Where(i => i.CategoryId == categoryId);
        var items = itemsQ.OrderBy(i => i.Name).ToList();
        var ids = items.Select(i => i.Id).ToHashSet();
        var mv = db.StockMovements.AsNoTracking().Where(m => m.Date < end)
            .Select(m => new { m.ItemId, m.Date, m.Type, m.QtyIn, m.QtyOut, m.ValueIn, m.ValueOut }).ToList()
            .Where(m => ids.Contains(m.ItemId)).GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => g.ToList());

        var r = new ReportResult { Title = "Stock Summary", Period = PeriodText(from, to) };
        var s = new ReportSection("Items", new ReportColumn("Item", Width: 2.4), new ReportColumn("Unit"),
            new ReportColumn("Opening qty", ColKind.Qty), new ReportColumn("Opening value", ColKind.Money, true),
            new ReportColumn("Purchased", ColKind.Qty), new ReportColumn("Sold", ColKind.Qty), new ReportColumn("Sale ret.", ColKind.Qty),
            new ReportColumn("Purch. ret.", ColKind.Qty), new ReportColumn("Adjusted", ColKind.Qty),
            new ReportColumn("Closing qty", ColKind.Qty), new ReportColumn("Closing value", ColKind.Money, true));
        decimal totalOpen = 0, totalClose = 0;
        foreach (var it in items)
        {
            mv.TryGetValue(it.Id, out var list);
            list ??= new();
            var pre = list.Where(m => m.Date < start).ToList();
            var cur = list.Where(m => m.Date >= start).ToList();
            var oq = pre.Sum(m => m.QtyIn - m.QtyOut);
            var ov = pre.Sum(m => m.ValueIn - m.ValueOut);
            var purchased = cur.Where(m => m.Type == StockMovementType.Purchase).Sum(m => m.QtyIn)
                            + cur.Where(m => m.Type == StockMovementType.Opening).Sum(m => m.QtyIn - m.QtyOut);
            var sold = cur.Where(m => m.Type == StockMovementType.Sale).Sum(m => m.QtyOut);
            var sret = cur.Where(m => m.Type == StockMovementType.SaleReturn).Sum(m => m.QtyIn);
            var pret = cur.Where(m => m.Type == StockMovementType.PurchaseReturn).Sum(m => m.QtyOut);
            var adj = cur.Where(m => m.Type is StockMovementType.AdjustmentIn or StockMovementType.AdjustmentOut or StockMovementType.UnitConversion).Sum(m => m.QtyIn - m.QtyOut);
            var cq = oq + cur.Sum(m => m.QtyIn - m.QtyOut);
            var cv = ov + cur.Sum(m => m.ValueIn - m.ValueOut);
            if (!it.IsActive && oq == 0 && cq == 0 && cur.Count == 0) continue;
            totalOpen += ov;
            totalClose += cv;
            s.Add(it.Name, it.Unit?.Symbol, oq, ov, purchased, sold, sret, pret, adj, cq, cv);
        }
        r.Sections.Add(s);
        r.Kpis.Add(new ReportKpi("Opening stock value", totalOpen));
        r.Kpis.Add(new ReportKpi("Closing stock value", totalClose, Tone: Tone.Accent));
        r.Kpis.Add(new ReportKpi("Change", totalClose - totalOpen, Tone: totalClose >= totalOpen ? Tone.Positive : Tone.Negative));
        r.Notes.Add("Purchased includes opening stock entered for new items. Values are at moving average cost.");
        return r;
    }

    public ReportResult CurrentStock(int? categoryId)
    {
        using var db = _db.Create();
        var q = db.Items.AsNoTracking().Include(i => i.Category).Include(i => i.Unit).Where(i => i.IsActive);
        if (categoryId != null) q = q.Where(i => i.CategoryId == categoryId);
        var items = q.OrderBy(i => i.Name).ToList();
        var r = new ReportResult { Title = "Current Stock & Valuation", Period = $"As of {_clock.Now:dd MMM yyyy HH:mm}" };
        var s = new ReportSection("Items", new ReportColumn("Code"), new ReportColumn("Item", Width: 2.4), new ReportColumn("Category", Width: 1.3),
            new ReportColumn("Location", Width: 1.4),
            new ReportColumn("Qty", ColKind.Qty), new ReportColumn("Unit"), new ReportColumn("Avg. cost", ColKind.Money),
            new ReportColumn("Stock value", ColKind.Money, true), new ReportColumn("Sale price", ColKind.Money),
            new ReportColumn("Sale value", ColKind.Money, true), new ReportColumn("Potential profit", ColKind.Money, true));
        foreach (var i in items)
        {
            var saleValue = Money.Round(i.StockQty * i.SalePrice);
            s.AddStyled(i.IsLowStock ? RowStyle.Warning : RowStyle.Normal,
                i.Code, i.Name, i.Category?.Name, i.LocationText, i.StockQty, i.Unit?.Symbol, i.AverageCost, i.StockValue, i.SalePrice, saleValue, i.SalePrice > 0 ? saleValue - i.StockValue : 0);
        }
        r.Sections.Add(s);
        var sv = items.Sum(i => i.StockValue);
        var sale = items.Sum(i => Money.Round(i.StockQty * i.SalePrice));
        r.Kpis.Add(new ReportKpi("Items", items.Count, ColKind.Integer));
        r.Kpis.Add(new ReportKpi("Stock value (cost)", sv, Tone: Tone.Accent));
        r.Kpis.Add(new ReportKpi("Sale value", sale));
        r.Kpis.Add(new ReportKpi("Low stock items", items.Count(i => i.IsLowStock), ColKind.Integer, items.Any(i => i.IsLowStock) ? Tone.Negative : Tone.Positive));
        r.Notes.Add("Highlighted rows are at or below their reorder level.");
        return r;
    }

    /// <summary>Shelf value meaning "items that have no shelf yet".</summary>
    public const string NotPlaced = "\u0000not-placed";

    /// <summary>
    /// A printable sheet for counting stock: one section per shelf, items in the order a person walks the shelf
    /// (row, then cabin), with an empty "Counted" column. Items with no shelf come last under "Not placed".
    /// </summary>
    public ReportResult ShelfCountSheet(string? shelf, int? categoryId)
    {
        using var db = _db.Create();
        var q = db.Items.AsNoTracking().Include(i => i.Unit).Where(i => i.IsActive);
        if (categoryId != null) q = q.Where(i => i.CategoryId == categoryId);
        var items = q.ToList();
        if (shelf == NotPlaced) items = items.Where(i => string.IsNullOrWhiteSpace(i.Shelf)).ToList();
        else if (!string.IsNullOrWhiteSpace(shelf)) items = items.Where(i => string.Equals(i.Shelf, shelf.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        items.Sort(Common.ShopLocation.ItemOrder);
        var title = shelf == NotPlaced ? "Shelf Count Sheet — Not placed" : string.IsNullOrWhiteSpace(shelf) ? "Shelf Count Sheet" : $"Shelf Count Sheet — Shelf {shelf.Trim()}";
        var r = new ReportResult { Title = title, Period = $"As of {_clock.Now:dd MMM yyyy HH:mm}" };
        foreach (var g in items.GroupBy(i => string.IsNullOrWhiteSpace(i.Shelf) ? "" : i.Shelf!.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var s = new ReportSection(g.Key.Length == 0 ? "Not placed" : $"Shelf {g.Key}",
                new ReportColumn("Row"), new ReportColumn("Cabin"), new ReportColumn("Code"), new ReportColumn("Item", Width: 2.6),
                new ReportColumn("Unit"), new ReportColumn("System qty", ColKind.Qty), new ReportColumn("Counted", Width: 1.1))
            { ShowTotals = false };
            foreach (var i in g)
                s.AddStyled(i.StockQty <= 0 ? RowStyle.Negative : i.IsLowStock ? RowStyle.Warning : RowStyle.Normal,
                    i.Row, i.Cabin, i.Code, i.Name, i.Unit?.Symbol, i.StockQty, null);
            r.Sections.Add(s);
        }
        r.Kpis.Add(new ReportKpi("Shelves", items.Where(i => !string.IsNullOrWhiteSpace(i.Shelf)).Select(i => i.Shelf!.Trim().ToUpperInvariant()).Distinct().Count(), ColKind.Integer));
        r.Kpis.Add(new ReportKpi("Items", items.Count, ColKind.Integer, Tone.Accent));
        var unplaced = items.Count(i => string.IsNullOrWhiteSpace(i.Shelf));
        r.Kpis.Add(new ReportKpi("Not placed", unplaced, ColKind.Integer, unplaced > 0 ? Tone.Negative : Tone.Positive));
        r.Notes.Add("Write the quantity you count in the empty column, then correct differences in Items → Adjust stock.");
        return r;
    }

    /// <summary>
    /// The goods of one purchase in the order a person walks the shop (shelf, row, cabin), so whoever unpacks the
    /// delivery knows where each item goes. Items without a place come last, to be given one.
    /// </summary>
    public ReportResult PutAwayList(int purchaseId)
    {
        using var db = _db.Create();
        var p = db.Purchases.AsNoTracking().Include(x => x.Lines).Include(x => x.Supplier).FirstOrDefault(x => x.Id == purchaseId)
                ?? throw new BusinessException("Purchase not found.");
        var ids = p.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionary(i => i.Id);
        var lines = p.Lines.GroupBy(l => l.ItemId)
            .Select(g => (Item: items[g.Key], Qty: g.Sum(l => l.Qty), Unit: g.First().UnitSymbol))
            .OrderBy(x => x.Item, Common.ShopLocation.ItemOrder).ToList();
        var r = new ReportResult
        {
            Title = $"Put-away List — {p.PurchaseNo}",
            Period = $"{p.Date:dd MMM yyyy HH:mm}" + (p.Supplier != null ? $"  ·  {p.Supplier.Name}" : "") +
                     (string.IsNullOrEmpty(p.SupplierInvoiceNo) ? "" : $"  ·  Bill {p.SupplierInvoiceNo}")
        };
        foreach (var g in lines.GroupBy(x => string.IsNullOrWhiteSpace(x.Item.Shelf) ? "" : x.Item.Shelf!.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var s = new ReportSection(g.Key.Length == 0 ? "Not placed" : $"Shelf {g.Key}",
                new ReportColumn("Row"), new ReportColumn("Cabin"), new ReportColumn("Code"), new ReportColumn("Item", Width: 2.6),
                new ReportColumn("Received", ColKind.Qty), new ReportColumn("Unit"), new ReportColumn("Now in stock", ColKind.Qty),
                new ReportColumn("Done", Width: 0.8)) { ShowTotals = false };
            foreach (var x in g)
                s.AddStyled(g.Key.Length == 0 ? RowStyle.Warning : RowStyle.Normal,
                    x.Item.Row, x.Item.Cabin, x.Item.Code, x.Item.Name, x.Qty, x.Unit, x.Item.StockQty, null);
            r.Sections.Add(s);
        }
        r.Kpis.Add(new ReportKpi("Items", lines.Count, ColKind.Integer, Tone.Accent));
        r.Kpis.Add(new ReportKpi("Shelves", lines.Where(x => x.Item.HasLocation && !string.IsNullOrWhiteSpace(x.Item.Shelf))
            .Select(x => x.Item.Shelf!.Trim().ToUpperInvariant()).Distinct().Count(), ColKind.Integer));
        var loose = lines.Count(x => string.IsNullOrWhiteSpace(x.Item.Shelf));
        r.Kpis.Add(new ReportKpi("Not placed", loose, ColKind.Integer, loose > 0 ? Tone.Negative : Tone.Positive));
        if (loose > 0) r.Notes.Add("Items under 'Not placed' have no shelf yet: give them a place in Items & Stock so the cashier can find them.");
        r.Notes.Add("Tick 'Done' as each item is put on its shelf.");
        return r;
    }

    public ReportResult LowStock(int? categoryId)
    {
        using var db = _db.Create();
        var q = db.Items.AsNoTracking().Include(i => i.Category).Include(i => i.Unit).Where(i => i.IsActive);
        if (categoryId != null) q = q.Where(i => i.CategoryId == categoryId);
        var items = q.ToList().Where(i => i.IsLowStock).OrderBy(i => i.StockQty / i.ReorderLevel).ThenBy(i => i.Name).ToList();
        // Average daily sales over the last 30 days help decide how much to order.
        var since = _clock.Now.Date.AddDays(-30);
        var ids = items.Select(i => i.Id).ToList();
        var conv = new UnitConverter(db);
        var sold = db.SaleLines.AsNoTracking().Where(l => ids.Contains(l.ItemId) && l.Sale!.Date >= since)
            .Select(l => new { l.ItemId, l.Qty, l.UnitSymbol, l.Sale!.Date }).ToList()
            .GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Sum(x => conv.ToCurrent(x.ItemId, x.Date, x.UnitSymbol, x.Qty)));
        var r = new ReportResult { Title = "Low Stock / Reorder", Period = $"As of {_clock.Now:dd MMM yyyy HH:mm}" };
        var s = new ReportSection("Items to reorder", new ReportColumn("Code"), new ReportColumn("Item", Width: 2.4),
            new ReportColumn("Category", Width: 1.3), new ReportColumn("Location", Width: 1.4), new ReportColumn("In stock", ColKind.Qty), new ReportColumn("Reorder level", ColKind.Qty),
            new ReportColumn("Unit"), new ReportColumn("Sold (30 days)", ColKind.Qty), new ReportColumn("Suggested order", ColKind.Qty),
            new ReportColumn("Last cost", ColKind.Money), new ReportColumn("Est. cost", ColKind.Money, true));
        foreach (var i in items)
        {
            sold.TryGetValue(i.Id, out var s30);
            var target = Math.Max(i.ReorderLevel * 2, s30);
            var suggest = Math.Max(0, target - i.StockQty);
            if (i.Unit is { AllowDecimal: false }) suggest = Math.Ceiling(suggest);
            s.AddStyled(i.StockQty <= 0 ? RowStyle.Negative : RowStyle.Warning,
                i.Code, i.Name, i.Category?.Name, i.LocationText, i.StockQty, i.ReorderLevel, i.Unit?.Symbol, s30, suggest, i.LastPurchaseCost, Money.Round(suggest * i.LastPurchaseCost));
        }
        r.Sections.Add(s);
        r.Kpis.Add(new ReportKpi("Items to reorder", items.Count, ColKind.Integer, items.Count > 0 ? Tone.Negative : Tone.Positive));
        r.Kpis.Add(new ReportKpi("Out of stock", items.Count(i => i.StockQty <= 0), ColKind.Integer, Tone.Negative));
        r.Notes.Add("Suggested order = enough for twice the reorder level or the last 30 days of sales, whichever is more.");
        return r;
    }

    public ReportResult ItemLedger(int itemId, DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var item = db.Items.AsNoTracking().Include(i => i.Unit).FirstOrDefault(i => i.Id == itemId) ?? throw new BusinessException("Item not found.");
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var pre = db.StockMovements.AsNoTracking().Where(m => m.ItemId == itemId && m.Date < start)
            .Select(m => new { m.QtyIn, m.QtyOut, m.ValueIn, m.ValueOut }).ToList();
        decimal q = pre.Sum(m => m.QtyIn - m.QtyOut), v = pre.Sum(m => m.ValueIn - m.ValueOut);
        var list = db.StockMovements.AsNoTracking().Where(m => m.ItemId == itemId && m.Date >= start && m.Date < end).OrderBy(m => m.Id).ToList();
        var r = new ReportResult { Title = $"Stock Ledger — {item.Name}", Period = PeriodText(from, to) };
        var s = new ReportSection($"Code {item.Code}, unit {item.Unit?.Symbol}", new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3),
            new ReportColumn("Type", Width: 1.3), new ReportColumn("Reference"), new ReportColumn("In", ColKind.Qty, true),
            new ReportColumn("Out", ColKind.Qty, true), new ReportColumn("Balance", ColKind.Qty), new ReportColumn("Value in", ColKind.Money, true),
            new ReportColumn("Value out", ColKind.Money, true), new ReportColumn("Stock value", ColKind.Money), new ReportColumn("Avg. cost", ColKind.Money));
        s.AddStyled(RowStyle.Bold, null, "Opening balance", null, null, null, q, null, null, v, q > 0 ? Money.RoundCost(v / q) : 0m);
        foreach (var m in list)
        {
            q += m.QtyIn - m.QtyOut;
            v += m.ValueIn - m.ValueOut;
            s.Add(m.Date, MovementName(m.Type), m.RefNo, m.QtyIn == 0 ? null : m.QtyIn, m.QtyOut == 0 ? null : m.QtyOut, q,
                m.ValueIn == 0 ? null : m.ValueIn, m.ValueOut == 0 ? null : m.ValueOut, v, q > 0 ? Money.RoundCost(v / q) : 0m);
        }
        s.AddStyled(RowStyle.Bold, null, "Closing balance", null, null, null, q, null, null, v, q > 0 ? Money.RoundCost(v / q) : 0m);
        r.Sections.Add(s);
        return r;
    }

    public ReportResult DeadStock(int days)
    {
        if (days <= 0) days = 60;
        using var db = _db.Create();
        var since = _clock.Now.Date.AddDays(-days);
        var items = db.Items.AsNoTracking().Include(i => i.Category).Include(i => i.Unit).Where(i => i.IsActive).ToList().Where(i => i.StockQty > 0).ToList();
        var lastSale = db.StockMovements.AsNoTracking().Where(m => m.Type == StockMovementType.Sale)
            .GroupBy(m => m.ItemId).Select(g => new { ItemId = g.Key, Last = g.Max(m => m.Date) }).ToDictionary(x => x.ItemId, x => x.Last);
        var dead = items.Where(i => !lastSale.TryGetValue(i.Id, out var d) || d < since)
            .OrderByDescending(i => i.StockValue).ToList();
        var r = new ReportResult { Title = $"Dead Stock (no sale in {days} days)", Period = $"As of {_clock.Now:dd MMM yyyy}" };
        var s = new ReportSection("Items", new ReportColumn("Code"), new ReportColumn("Item", Width: 2.4), new ReportColumn("Category", Width: 1.3),
            new ReportColumn("Qty", ColKind.Qty), new ReportColumn("Unit"), new ReportColumn("Stock value", ColKind.Money, true),
            new ReportColumn("Last sold", ColKind.Date), new ReportColumn("Days", ColKind.Integer));
        foreach (var i in dead)
        {
            DateTime? last = lastSale.TryGetValue(i.Id, out var d) ? d : null;
            s.Add(i.Code, i.Name, i.Category?.Name, i.StockQty, i.Unit?.Symbol, i.StockValue, last,
                last == null ? null : (int)(_clock.Now.Date - last.Value.Date).TotalDays);
        }
        r.Sections.Add(s);
        r.Kpis.Add(new ReportKpi("Items", dead.Count, ColKind.Integer));
        r.Kpis.Add(new ReportKpi("Value tied up", dead.Sum(i => i.StockValue), Tone: Tone.Negative));
        return r;
    }

    public ReportResult StockAdjustments(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var list = db.StockAdjustments.AsNoTracking().Include(a => a.User).Where(a => a.Date >= start && a.Date < end).OrderBy(a => a.Id).ToList();
        var r = new ReportResult { Title = "Stock Adjustments", Period = PeriodText(from, to) };
        var s = new ReportSection("Adjustments", new ReportColumn("No."), new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3),
            new ReportColumn("Item", Width: 2.2), new ReportColumn("Qty change", ColKind.Qty), new ReportColumn("Value change", ColKind.Money, true),
            new ReportColumn("Reason"), new ReportColumn("Notes", Width: 1.6), new ReportColumn("User"));
        foreach (var a in list)
            s.AddStyled(a.ValueChange < 0 ? RowStyle.Negative : RowStyle.Normal, a.AdjustmentNo, a.Date, a.ItemName, a.QtyChange, a.ValueChange,
                ReasonName(a.Reason), a.Notes, a.User?.Username);
        r.Sections.Add(s);
        var counted = list.Where(a => CountsInProfit(a.Reason)).ToList();
        r.Kpis.Add(new ReportKpi("Loss", -counted.Where(a => a.ValueChange < 0).Sum(a => a.ValueChange), Tone: Tone.Negative));
        r.Kpis.Add(new ReportKpi("Gain", counted.Where(a => a.ValueChange > 0).Sum(a => a.ValueChange), Tone: Tone.Positive));
        r.Kpis.Add(new ReportKpi("Opening stock (not profit)", list.Where(a => !CountsInProfit(a.Reason)).Sum(a => a.ValueChange)));
        r.Notes.Add("Stock entered for an item before its first purchase or sale is its opening stock: valued at cost, part of the stock value, not counted in profit and loss.");
        return r;
    }

    // =====================================================================
    // Purchases
    // =====================================================================
    public ReportResult PurchaseRegister(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var list = db.Purchases.AsNoTracking().Include(p => p.Supplier).Include(p => p.PaidAccount)
            .Where(p => p.Date >= start && p.Date < end).OrderBy(p => p.Id).ToList();
        var r = new ReportResult { Title = "Purchase Register", Period = PeriodText(from, to) };
        var s = new ReportSection("Purchases", new ReportColumn("No."), new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3),
            new ReportColumn("Supplier", Width: 1.6), new ReportColumn("Bill no."), new ReportColumn("Sub-total", ColKind.Money, true),
            new ReportColumn("Discount", ColKind.Money, true), new ReportColumn("Charges", ColKind.Money, true),
            new ReportColumn("Total", ColKind.Money, true), new ReportColumn("Paid", ColKind.Money, true), new ReportColumn("Credit", ColKind.Money, true),
            new ReportColumn("Paid from"));
        foreach (var p in list)
            s.Add(p.PurchaseNo, p.Date, p.Supplier?.Name ?? "Cash purchase", p.SupplierInvoiceNo, p.SubTotal, p.Discount, p.OtherCharges,
                p.Total, p.PaidAmount, p.CreditAmount, p.PaidAccount?.Name);
        r.Sections.Add(s);
        r.Kpis.Add(new ReportKpi("Purchases", list.Count, ColKind.Integer));
        r.Kpis.Add(new ReportKpi("Total", list.Sum(p => p.Total), Tone: Tone.Accent));
        r.Kpis.Add(new ReportKpi("On credit", list.Sum(p => p.CreditAmount)));
        return r;
    }

    public ReportResult PurchaseReturns(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var list = db.PurchaseReturns.AsNoTracking().Include(p => p.Supplier).Include(p => p.Purchase).Include(p => p.Lines)
            .Where(p => p.Date >= start && p.Date < end).OrderBy(p => p.Id).AsSplitQuery().ToList();
        var r = new ReportResult { Title = "Purchase Returns", Period = PeriodText(from, to) };
        var s = new ReportSection("Returns", new ReportColumn("No."), new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3),
            new ReportColumn("Supplier", Width: 1.5), new ReportColumn("Purchase"), new ReportColumn("Items", Width: 2.4), new ReportColumn("Reason", Width: 1.4),
            new ReportColumn("Total", ColKind.Money, true), new ReportColumn("Refund", ColKind.Money, true), new ReportColumn("Adjusted", ColKind.Money, true),
            new ReportColumn("Stock cost", ColKind.Money, true), new ReportColumn("Difference", ColKind.Money, true));
        foreach (var p in list)
            s.Add(p.ReturnNo, p.Date, p.Supplier?.Name ?? "-", p.Purchase?.PurchaseNo ?? "-",
                string.Join(", ", p.Lines.Select(l => $"{l.ItemName} ×{l.Qty:0.###}")), p.Reason ?? "-", p.Total, p.RefundAmount, p.CreditAmount, p.CostTotal, p.Total - p.CostTotal);
        r.Sections.Add(s);
        return r;
    }

    // =====================================================================
    // Accounts
    // =====================================================================
    public ReportResult Expenses(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var list = db.Expenses.AsNoTracking().Include(e => e.Category).Include(e => e.Account).Include(e => e.User)
            .Where(e => e.Date >= start && e.Date < end).OrderBy(e => e.Id).ToList();
        var r = new ReportResult { Title = "Expense Report", Period = PeriodText(from, to) };
        var total = list.Sum(e => e.Amount);
        var byCat = new ReportSection("By category", new ReportColumn("Category", Width: 2.5), new ReportColumn("Entries", ColKind.Integer, true),
            new ReportColumn("Amount", ColKind.Money, true), new ReportColumn("Share %", ColKind.Percent));
        foreach (var g in list.GroupBy(e => e.Category?.Name ?? "?").OrderByDescending(g => g.Sum(e => e.Amount)))
            byCat.Add(g.Key, g.Count(), g.Sum(e => e.Amount), total == 0 ? 0m : Math.Round(g.Sum(e => e.Amount) / total * 100, 2));
        r.Sections.Add(byCat);
        var det = new ReportSection("Detail", new ReportColumn("No."), new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3),
            new ReportColumn("Category", Width: 1.4), new ReportColumn("Description", Width: 2.5), new ReportColumn("Paid from"),
            new ReportColumn("User"), new ReportColumn("Amount", ColKind.Money, true));
        foreach (var e in list) det.Add(e.ExpenseNo, e.Date, e.Category?.Name, e.Description, e.Account?.Name, e.User?.Username, e.Amount);
        r.Sections.Add(det);
        r.Kpis.Add(new ReportKpi("Total expenses", total, Tone: Tone.Negative));
        return r;
    }

    public ReportResult AccountBook(int accountId, DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var acc = db.Accounts.AsNoTracking().FirstOrDefault(a => a.Id == accountId) ?? throw new BusinessException("Account not found.");
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var opening = db.MoneyTransactions.AsNoTracking().Where(t => t.AccountId == accountId && t.Date < start)
            .Select(t => new { t.AmountIn, t.AmountOut }).ToList().Sum(t => t.AmountIn - t.AmountOut);
        var list = db.MoneyTransactions.AsNoTracking().Include(t => t.Party)
            .Where(t => t.AccountId == accountId && t.Date >= start && t.Date < end).OrderBy(t => t.Id).ToList();
        var users = db.Users.AsNoTracking().ToDictionary(u => u.Id, u => u.Username);
        var r = new ReportResult { Title = $"{acc.Name} Book", Period = PeriodText(from, to) };
        var s = new ReportSection("Transactions", new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3), new ReportColumn("Type", Width: 1.3),
            new ReportColumn("Reference"), new ReportColumn("Description", Width: 2.4), new ReportColumn("User"),
            new ReportColumn("In", ColKind.Money, true), new ReportColumn("Out", ColKind.Money, true), new ReportColumn("Balance", ColKind.Money));
        s.AddStyled(RowStyle.Bold, null, "Opening balance", null, null, null, null, null, opening);
        var bal = opening;
        foreach (var t in list)
        {
            bal += t.AmountIn - t.AmountOut;
            s.Add(t.Date, TxnTypeName(t.Type), t.RefNo, t.Description, users.GetValueOrDefault(t.UserId), t.AmountIn == 0 ? null : t.AmountIn,
                t.AmountOut == 0 ? null : t.AmountOut, bal);
        }
        s.AddStyled(RowStyle.Bold, null, "Closing balance", null, null, null, null, null, bal);
        r.Sections.Add(s);
        r.Kpis.Add(new ReportKpi("Opening", opening));
        r.Kpis.Add(new ReportKpi("Received", list.Sum(t => t.AmountIn), Tone: Tone.Positive));
        r.Kpis.Add(new ReportKpi("Paid out", list.Sum(t => t.AmountOut), Tone: Tone.Negative));
        r.Kpis.Add(new ReportKpi("Closing", bal, Tone: Tone.Accent));
        return r;
    }

    public ReportResult PartyBalances(PartyType type)
    {
        using var db = _db.Create();
        var parties = db.Parties.AsNoTracking().Where(p => p.Type == type).OrderBy(p => p.Name).ToList();
        var last = db.PartyTransactions.AsNoTracking().Where(t => t.Party!.Type == type)
            .GroupBy(t => t.PartyId).Select(g => new { g.Key, Last = g.Max(t => t.Date) }).ToDictionary(x => x.Key, x => x.Last);
        bool cust = type == PartyType.Customer;
        var r = new ReportResult { Title = cust ? "Customer Receivables" : "Supplier Payables", Period = $"As of {_clock.Now:dd MMM yyyy HH:mm}" };
        var s = new ReportSection(cust ? "Customers" : "Suppliers", new ReportColumn("Name", Width: 2.2), new ReportColumn("Phone", Width: 1.2),
            new ReportColumn(cust ? "Receivable" : "Payable", ColKind.Money, true), new ReportColumn("Advance", ColKind.Money, true),
            new ReportColumn("Credit limit", ColKind.Money), new ReportColumn("Last activity", ColKind.Date));
        foreach (var p in parties.Where(p => p.Balance != 0).OrderByDescending(p => p.Balance))
        {
            DateTime? la = last.TryGetValue(p.Id, out var d) ? d : null;
            s.AddStyled(cust && p.CreditLimit > 0 && p.Balance > p.CreditLimit ? RowStyle.Negative : RowStyle.Normal,
                p.Name, p.Phone, p.Balance > 0 ? p.Balance : 0m, p.Balance < 0 ? -p.Balance : 0m, p.CreditLimit == 0 ? null : p.CreditLimit, la);
        }
        r.Sections.Add(s);
        r.Kpis.Add(new ReportKpi(cust ? "Total receivable" : "Total payable", parties.Where(p => p.Balance > 0).Sum(p => p.Balance), Tone: Tone.Accent));
        r.Kpis.Add(new ReportKpi(cust ? "Customers owing" : "Suppliers owed", parties.Count(p => p.Balance > 0), ColKind.Integer));
        r.Notes.Add("Only parties with a non-zero balance are listed. Advance = amount paid in excess.");
        return r;
    }

    public ReportResult PartyLedger(int partyId, DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var party = db.Parties.AsNoTracking().FirstOrDefault(p => p.Id == partyId) ?? throw new BusinessException("Not found.");
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var pre = db.PartyTransactions.AsNoTracking().Where(t => t.PartyId == partyId && t.Date < start)
            .Select(t => new { t.Debit, t.Credit }).ToList();
        var opening = pre.Sum(t => Services.LedgerMath.Signed(party.Type, t.Debit, t.Credit));
        var list = db.PartyTransactions.AsNoTracking().Where(t => t.PartyId == partyId && t.Date >= start && t.Date < end).OrderBy(t => t.Id).ToList();
        bool cust = party.Type == PartyType.Customer;
        var r = new ReportResult { Title = $"{(cust ? "Customer" : "Supplier")} Statement — {party.Name}", Period = PeriodText(from, to) };
        var s = new ReportSection(string.IsNullOrEmpty(party.Phone) ? party.Name : $"{party.Name} · {party.Phone}",
            new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3), new ReportColumn("Type", Width: 1.2), new ReportColumn("Reference"),
            new ReportColumn("Description", Width: 2.2),
            new ReportColumn(cust ? "Debit (sale)" : "Debit (paid)", ColKind.Money, true),
            new ReportColumn(cust ? "Credit (received)" : "Credit (purchase)", ColKind.Money, true),
            new ReportColumn(cust ? "Balance (owes)" : "Balance (payable)", ColKind.Money));
        s.AddStyled(RowStyle.Bold, null, "Opening balance", null, null, null, null, opening);
        var bal = opening;
        foreach (var t in list)
        {
            bal += Services.LedgerMath.Signed(party.Type, t.Debit, t.Credit);
            s.Add(t.Date, PartyTxnName(t.Type), t.RefNo, t.Description, t.Debit == 0 ? null : t.Debit, t.Credit == 0 ? null : t.Credit, bal);
        }
        s.AddStyled(RowStyle.Bold, null, "Closing balance", null, null, null, null, bal);
        r.Sections.Add(s);
        r.Kpis.Add(new ReportKpi("Opening", opening));
        r.Kpis.Add(new ReportKpi("Closing", bal, Tone: Tone.Accent));
        return r;
    }

    public ReportResult Shifts(DateTime from, DateTime to, int? userId = null)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var list = db.Shifts.AsNoTracking().Include(s => s.User).Where(s => s.OpenedAt >= start && s.OpenedAt < end && (userId == null || s.UserId == userId)).OrderBy(s => s.Id).ToList();
        var ids = list.Select(x => x.Id).ToList();
        var sales = db.Sales.AsNoTracking().Where(s => s.ShiftId != null && ids.Contains(s.ShiftId.Value))
            .Select(s => new { s.ShiftId, s.Total }).ToList();
        var r = new ReportResult { Title = "Shift Report", Period = PeriodText(from, to) };
        var s = new ReportSection("Shifts", new ReportColumn("#", ColKind.Integer), new ReportColumn("Cashier"),
            new ReportColumn("Opened", ColKind.DateTime, Width: 1.3), new ReportColumn("Closed", ColKind.DateTime, Width: 1.3),
            new ReportColumn("Invoices", ColKind.Integer, true), new ReportColumn("Sales", ColKind.Money, true),
            new ReportColumn("Opening cash", ColKind.Money), new ReportColumn("Expected", ColKind.Money),
            new ReportColumn("Counted", ColKind.Money), new ReportColumn("Short / excess", ColKind.Money, true), new ReportColumn("Notes", Width: 1.5));
        foreach (var x in list)
        {
            var ss = sales.Where(y => y.ShiftId == x.Id).ToList();
            s.AddStyled(x.Difference < 0 ? RowStyle.Negative : x.Status == ShiftStatus.Open ? RowStyle.Warning : RowStyle.Normal,
                x.Id, x.User?.FullName, x.OpenedAt, x.ClosedAt, ss.Count, ss.Sum(y => y.Total), x.OpeningCash,
                x.Status == ShiftStatus.Closed ? x.ExpectedCash : null, x.Status == ShiftStatus.Closed ? x.CountedCash : null,
                x.Difference, x.Status == ShiftStatus.Open ? "OPEN" : x.Notes);
        }
        r.Sections.Add(s);
        return r;
    }

    public ReportResult Audit(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var users = db.Users.AsNoTracking().ToDictionary(u => u.Id, u => u.Username);
        var list = db.AuditLogs.AsNoTracking().Where(a => a.Date >= start && a.Date < end).OrderBy(a => a.Id).ToList();
        var r = new ReportResult { Title = "Audit Log", Period = PeriodText(from, to) };
        var s = new ReportSection("Events", new ReportColumn("Date / time", ColKind.DateTime, Width: 1.3), new ReportColumn("User"),
            new ReportColumn("Action", Width: 1.3), new ReportColumn("Details", Width: 4));
        foreach (var a in list)
            s.AddStyled(a.Action is "LoginFailed" or "DiscountOverride" or "ExpenseDeleted" or "IntegrityRepair" ? RowStyle.Warning : RowStyle.Normal,
                a.Date, a.UserId != null ? users.GetValueOrDefault(a.UserId.Value) : "", a.Action, a.Details);
        r.Sections.Add(s);
        return r;
    }

    // =====================================================================
    // Names
    // =====================================================================
    public static string TxnTypeName(MoneyTxnType t) => t switch
    {
        MoneyTxnType.OpeningBalance => "Opening balance",
        MoneyTxnType.Sale => "Sales",
        MoneyTxnType.SaleReturn => "Sale refunds",
        MoneyTxnType.CustomerReceipt => "Customer receipts",
        MoneyTxnType.CustomerAdvance => "Cash given to customers",
        MoneyTxnType.SupplierPayment => "Supplier payments",
        MoneyTxnType.Purchase => "Purchases",
        MoneyTxnType.PurchaseReturn => "Purchase return refunds",
        MoneyTxnType.Expense => "Expenses",
        MoneyTxnType.TransferIn => "Transfer in",
        MoneyTxnType.TransferOut => "Transfer out",
        MoneyTxnType.OwnerDeposit => "Owner deposit",
        MoneyTxnType.OwnerWithdrawal => "Owner withdrawal",
        MoneyTxnType.OtherIncome => "Other income",
        MoneyTxnType.CashShortExcess => "Cash short / excess",
        _ => t.ToString()
    };

    public static string MovementName(StockMovementType t) => t switch
    {
        StockMovementType.Opening => "Opening stock",
        StockMovementType.Purchase => "Purchase",
        StockMovementType.PurchaseReturn => "Purchase return",
        StockMovementType.Sale => "Sale",
        StockMovementType.SaleReturn => "Sale return",
        StockMovementType.AdjustmentIn => "Adjustment (+)",
        StockMovementType.AdjustmentOut => "Adjustment (−)",
        StockMovementType.UnitConversion => "Unit change",
        _ => t.ToString()
    };

    public static string PartyTxnName(PartyTxnType t) => t switch
    {
        PartyTxnType.OpeningBalance => "Opening balance",
        PartyTxnType.Sale => "Sale",
        PartyTxnType.SaleReturn => "Sale return",
        PartyTxnType.Receipt => "Received",
        PartyTxnType.CashGiven => "Cash given",
        PartyTxnType.Purchase => "Purchase",
        PartyTxnType.PurchaseReturn => "Purchase return",
        PartyTxnType.Payment => "Paid",
        PartyTxnType.Adjustment => "Adjustment",
        _ => t.ToString()
    };

    public static string ReasonName(AdjustmentReason r) => r switch
    {
        AdjustmentReason.Damaged => "Damaged",
        AdjustmentReason.Lost => "Lost / stolen",
        AdjustmentReason.Expired => "Expired",
        AdjustmentReason.CountCorrection => "Count correction",
        AdjustmentReason.InternalUse => "Internal use",
        AdjustmentReason.Found => "Found",
        AdjustmentReason.OpeningStock => "Opening stock",
        _ => "Other"
    };

    /// <summary>Opening stock is the shop's starting goods, not a gain or loss; every other reason shows in profit and loss.</summary>
    public static bool CountsInProfit(AdjustmentReason r) => r != AdjustmentReason.OpeningStock;
}

/// <summary>
/// Converts quantities on old documents into the item's current unit, following its unit changes
/// (e.g. 2 box sold before "1 box = 100 pcs" counts as 200 pcs), so totals never mix units.
/// </summary>
internal sealed class UnitConverter
{
    private readonly Dictionary<int, List<ItemUnitChange>> _changes;

    public UnitConverter(PosDbContext db) =>
        _changes = db.ItemUnitChanges.AsNoTracking().OrderBy(c => c.Id).ToList().GroupBy(c => c.ItemId).ToDictionary(g => g.Key, g => g.ToList());

    public string? CurrentUnit(int itemId) => _changes.TryGetValue(itemId, out var list) ? list[^1].ToUnit : null;

    public decimal ToCurrent(int itemId, DateTime documentDate, string? unit, decimal qty)
    {
        if (!_changes.TryGetValue(itemId, out var list)) return qty;
        decimal f = 1;
        if (string.IsNullOrEmpty(unit))
            foreach (var c in list.Where(c => c.Date > documentDate)) f *= c.Factor;
        else
        {
            var u = unit;
            foreach (var c in list.Where(c => c.Date >= documentDate))
            {
                if (!string.Equals(c.FromUnit, u, StringComparison.OrdinalIgnoreCase)) continue;
                f *= c.Factor;
                u = c.ToUnit;
            }
        }
        return f == 1 ? qty : Money.RoundQty(qty * f);
    }
}
