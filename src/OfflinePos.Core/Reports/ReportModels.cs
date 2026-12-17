namespace OfflinePos.Core.Reports;

public enum ColKind
{
    Text,
    Qty,
    Money,
    Percent,
    Date,
    DateTime,
    Integer
}

public enum RowStyle
{
    Normal,
    Bold,
    Heading,
    Warning,
    Positive,
    Negative
}

public enum Tone
{
    Neutral,
    Positive,
    Negative,
    Accent
}

public sealed record ReportColumn(string Header, ColKind Kind = ColKind.Text, bool Total = false, double Width = 1);

public sealed record ReportKpi(string Label, decimal Value, ColKind Kind = ColKind.Money, Tone Tone = Tone.Neutral);

public sealed class ReportSection
{
    public string Title { get; set; } = "";
    public List<ReportColumn> Columns { get; } = new();
    public List<object?[]> Rows { get; } = new();
    public List<RowStyle> Styles { get; } = new();
    /// <summary>When true a totals row is computed for columns marked Total.</summary>
    public bool ShowTotals { get; set; } = true;

    public ReportSection(string title, params ReportColumn[] columns)
    {
        Title = title;
        Columns.AddRange(columns);
    }

    public ReportSection Add(params object?[] values) => AddStyled(RowStyle.Normal, values);

    public ReportSection AddStyled(RowStyle style, params object?[] values)
    {
        if (values.Length != Columns.Count)
            throw new ArgumentException($"Row has {values.Length} values but section \"{Title}\" has {Columns.Count} columns.");
        Rows.Add(values);
        Styles.Add(style);
        return this;
    }

    public bool HasTotals => ShowTotals && Columns.Any(c => c.Total) && Rows.Count > 0;

    public object?[] TotalsRow()
    {
        var row = new object?[Columns.Count];
        for (int c = 0; c < Columns.Count; c++)
        {
            if (!Columns[c].Total) continue;
            decimal sum = 0;
            for (int r = 0; r < Rows.Count; r++)
            {
                if (Styles[r] == RowStyle.Heading) continue;
                if (Rows[r][c] is decimal d) sum += d;
                else if (Rows[r][c] is int i) sum += i;
            }
            row[c] = Columns[c].Kind == ColKind.Integer ? (int)sum : sum;
        }
        var firstText = Columns.FindIndex(c => !c.Total);
        if (firstText >= 0) row[firstText] = "Total";
        return row;
    }
}

public sealed class ReportResult
{
    public string Title { get; set; } = "";
    public string Period { get; set; } = "";
    public DateTime GeneratedAt { get; set; } = DateTime.Now;
    public List<ReportKpi> Kpis { get; } = new();
    public List<ReportSection> Sections { get; } = new();
    public List<string> Notes { get; } = new();
}

public enum ReportKind
{
    DailyReport,
    ProfitAndLoss,
    SalesRegister,
    ItemSales,
    CategorySales,
    StockSummary,
    CurrentStock,
    LowStock,
    ItemLedger,
    DeadStock,
    PurchaseRegister,
    SaleReturns,
    PurchaseReturns,
    StockAdjustments,
    Expenses,
    AccountBook,
    Receivables,
    Payables,
    PartyLedger,
    Shifts,
    Cashiers,
    AuditLog,
    ShelfCountSheet,
    /// <summary>Where to put the goods of one purchase (opened from the purchase, not listed on the reports page).</summary>
    PutAwayList
}

public sealed record ReportInfo(ReportKind Kind, string Name, string Group, string Description,
    bool UsesDateRange = true, bool SingleDate = false, bool NeedsItem = false, bool NeedsAccount = false,
    bool NeedsParty = false, bool UsesCategory = false, bool NeedsDays = false, bool UsesUser = false, bool UsesShelf = false);

public static class ReportCatalog
{
    public static readonly IReadOnlyList<ReportInfo> All = new List<ReportInfo>
    {
        new(ReportKind.DailyReport, "Daily Report", "Summary", "Complete day book: cash opening/closing, sales, profit, stock, expenses.", SingleDate: true),
        new(ReportKind.ProfitAndLoss, "Profit & Loss", "Summary", "Net sales, cost of goods, gross and net profit for any period."),
        new(ReportKind.SalesRegister, "Sales Register", "Sales", "Every invoice with discount, cost, profit and payment.", UsesUser: true),
        new(ReportKind.ItemSales, "Item-wise Sales & Profit", "Sales", "Quantity, sales, cost, profit and margin per item.", UsesCategory: true, UsesUser: true),
        new(ReportKind.CategorySales, "Category-wise Sales & Profit", "Sales", "Sales and profit grouped by category.", UsesUser: true),
        new(ReportKind.SaleReturns, "Sales Returns", "Sales", "All returns with refund method.", UsesUser: true),
        new(ReportKind.Cashiers, "Sales by User", "Sales", "Invoices, sales and discounts per cashier."),
        new(ReportKind.StockSummary, "Stock Summary (Opening/Closing)", "Stock", "Opening, in, out and closing quantity and value per item.", UsesCategory: true),
        new(ReportKind.CurrentStock, "Current Stock & Valuation", "Stock", "On-hand quantity, average cost, stock value and sale value.", UsesDateRange: false, UsesCategory: true),
        new(ReportKind.LowStock, "Low Stock / Reorder", "Stock", "Items at or below their reorder level.", UsesDateRange: false, UsesCategory: true),
        new(ReportKind.ItemLedger, "Item Stock Ledger", "Stock", "Every movement of one item with running balance.", NeedsItem: true),
        new(ReportKind.DeadStock, "Dead Stock", "Stock", "Items in stock with no sale for a number of days.", UsesDateRange: false, NeedsDays: true),
        new(ReportKind.ShelfCountSheet, "Shelf Count Sheet", "Stock", "Items shelf by shelf, row and cabin order, with an empty column to write the counted quantity.", UsesDateRange: false, UsesCategory: true, UsesShelf: true),
        new(ReportKind.StockAdjustments, "Stock Adjustments", "Stock", "Damage, loss and count corrections."),
        new(ReportKind.PurchaseRegister, "Purchase Register", "Purchases", "All purchases with discount, charges and payment."),
        new(ReportKind.PurchaseReturns, "Purchase Returns", "Purchases", "Goods returned to suppliers."),
        new(ReportKind.Expenses, "Expense Report", "Accounts", "Expenses by category and detail."),
        new(ReportKind.AccountBook, "Cash / Bank Book", "Accounts", "All money in and out of an account with running balance.", NeedsAccount: true),
        new(ReportKind.Receivables, "Customer Receivables", "Accounts", "What each customer owes.", UsesDateRange: false),
        new(ReportKind.Payables, "Supplier Payables", "Accounts", "What the shop owes each supplier.", UsesDateRange: false),
        new(ReportKind.PartyLedger, "Customer / Supplier Ledger", "Accounts", "Statement with opening and closing balance.", NeedsParty: true),
        new(ReportKind.Shifts, "Shift Report", "Accounts", "Opening, expected and counted cash for each shift.", UsesUser: true),
        new(ReportKind.AuditLog, "Audit Log", "System", "Logins, price changes, overrides and other sensitive actions."),
    };
}

public sealed class ReportParameters
{
    public ReportKind Kind { get; set; }
    public DateTime From { get; set; } = DateTime.Today;
    public DateTime To { get; set; } = DateTime.Today;
    public int? CategoryId { get; set; }
    public int? ItemId { get; set; }
    public int? AccountId { get; set; }
    public int? PartyId { get; set; }
    /// <summary>Only this user's sales / returns / shifts (null = everyone).</summary>
    public int? UserId { get; set; }
    public int Days { get; set; } = 60;
    /// <summary>Only this shelf (null = every shelf; <see cref="ReportService.NotPlaced"/> = items with no shelf).</summary>
    public string? Shelf { get; set; }
    public int? PurchaseId { get; set; }
}
