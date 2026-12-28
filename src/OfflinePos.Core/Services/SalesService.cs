using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

public sealed class SaleLineRequest
{
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal DiscountPerUnit { get; set; }
}

public sealed class PaymentRequest
{
    public int AccountId { get; set; }
    /// <summary>Amount handed over. Cash may be more than the bill (change is returned).</summary>
    public decimal Amount { get; set; }
    /// <summary>Optional slip / transaction number for card, bank and wallet payments.</summary>
    public string? Reference { get; set; }
}

public sealed class SaleRequest
{
    public int? CustomerId { get; set; }
    public List<SaleLineRequest> Lines { get; set; } = new();
    public decimal BillDiscount { get; set; }
    public List<PaymentRequest> Payments { get; set; } = new();
    public bool OverrideDiscountLimit { get; set; }
    public string? Notes { get; set; }
    public string? WalkInName { get; set; }
    public decimal ServiceCharge { get; set; }
    public string? ServiceNote { get; set; }
}

public sealed class SaleResult
{
    public required Sale Sale { get; init; }
    /// <summary>Items that reached their reorder level with this sale.</summary>
    public List<Item> LowStockItems { get; init; } = new();
}

public sealed class SaleReturnLineRequest
{
    /// <summary>Line of the original invoice. Null for a return without invoice.</summary>
    public int? SaleLineId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    /// <summary>Refund price per unit, only for returns without invoice.</summary>
    public decimal UnitPrice { get; set; }
}

public sealed class SaleReturnRequest
{
    public int? SaleId { get; set; }
    /// <summary>Only for returns without invoice.</summary>
    public int? CustomerId { get; set; }
    public List<SaleReturnLineRequest> Lines { get; set; } = new();
    public int? RefundAccountId { get; set; }
    /// <summary>Cash/bank paid back. The rest of the return total is deducted from the customer's balance.</summary>
    public decimal? RefundAmount { get; set; }
    public string? Reason { get; set; }
    /// <summary>Part of the invoice's service charge to give back.</summary>
    public decimal ServiceRefund { get; set; }
}

public sealed class SalesService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public SalesService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public SaleResult CompleteSale(Actor actor, SaleRequest req)
    {
        actor.Demand(Permission.Pos);
        var service = Money.Round(req.ServiceCharge);
        if (service < 0) throw new BusinessException("Service charges cannot be negative.");
        if (req.Lines.Count == 0 && service == 0) throw new BusinessException("The bill is empty.");
        if (req.OverrideDiscountLimit) actor.Demand(Permission.OverrideDiscount);

        using var db = _db.Create();
        return Ledger.InTransaction(db, () => PostSale(db, actor, req, null));
    }

    /// <summary>
    /// Edits a posted invoice without overwriting it: the old one is reversed in full (goods back to stock, money and
    /// customer account undone) and the corrected invoice is posted, both or neither. Items that were already on the
    /// invoice keep the price they were sold at.
    /// </summary>
    public SaleResult CorrectSale(Actor actor, int saleId, SaleRequest req)
    {
        actor.Demand(Permission.Pos);
        actor.Demand(Permission.EditSale);
        if (req.OverrideDiscountLimit) actor.Demand(Permission.OverrideDiscount);

        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var old = db.Sales.Include(s => s.Lines).Include(s => s.Payments).ThenInclude(p => p.Account)
                          .FirstOrDefault(s => s.Id == saleId) ?? throw new BusinessException("Invoice not found.");
            if (old.ReturnedAmount > 0 || db.SaleReturns.Any(r => r.SaleId == old.Id))
                throw new BusinessException($"{old.InvoiceNo} already has a return, so it cannot be edited. Return the rest and make a new bill.");
            foreach (var l in old.Lines)
                if (Ledger.UnitFactorSince(db, l.ItemId, old.Date, l.UnitSymbol) != 1)
                    throw new BusinessException($"The unit of \"{l.ItemName}\" changed after this sale, so it cannot be edited. Return it and make a new bill.");
            var prices = old.Lines.GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => g.First().UnitPrice);
            var reversal = Reverse(db, actor, old);
            var result = PostSale(db, actor, req, prices);
            reversal.Reason = $"Correction of {old.InvoiceNo}, replaced by {result.Sale.InvoiceNo}";
            Ledger.Audit(db, actor.UserId, "SaleCorrection",
                $"{old.InvoiceNo} ({old.Total:N2}) reversed by {reversal.ReturnNo}, new {result.Sale.InvoiceNo} ({result.Sale.Total:N2})", _clock.Now);
            return result;
        });
    }

    /// <summary>A full return of an invoice; each payment goes back out of the account that received it.</summary>
    private SaleReturn Reverse(PosDbContext db, Actor actor, Sale old)
    {
        var now = _clock.Now;
        var shiftId = Ledger.OpenShiftId(db);
        var customer = old.CustomerId != null ? db.Parties.Find(old.CustomerId.Value) : null;
        var items = Ledger.LoadItems(db, old.Lines.Select(l => l.ItemId));
        var ret = new SaleReturn
        {
            ReturnNo = Ledger.NextNumber(db, "SR"), Date = now, SaleId = old.Id, CustomerId = customer?.Id,
            UserId = actor.UserId, ShiftId = shiftId, Total = old.Total, ServiceCharge = old.ServiceCharge,
            CostTotal = old.Lines.Sum(l => l.CostTotal), RefundAmount = old.PaidAmount, CreditAmount = old.CreditAmount,
            RefundAccountId = old.Payments.FirstOrDefault()?.AccountId
        };
        var stock = new List<(Item Item, decimal Qty, decimal Cost)>();
        foreach (var l in old.Lines)
        {
            var item = items.TryGetValue(l.ItemId, out var it) ? it : throw new BusinessException("Item not found.");
            var factor = Ledger.UnitFactorSince(db, item.Id, old.Date, l.UnitSymbol);
            ret.Lines.Add(new SaleReturnLine { SaleLineId = l.Id, ItemId = item.Id, ItemName = l.ItemName, Qty = l.Qty, LineTotal = l.LineTotal, CostTotal = l.CostTotal });
            stock.Add((item, Money.RoundQty(l.Qty * factor), l.CostTotal));
            l.ReturnedQty = l.Qty;
            l.ReturnedAmount = l.LineTotal;
            l.ReturnedCost = l.CostTotal;
        }
        old.ReturnedAmount = old.Total;
        old.ReturnedServiceCharge = old.ServiceCharge;
        db.SaleReturns.Add(ret);
        db.SaveChanges();

        foreach (var (item, qty, cost) in stock)
            Ledger.StockIn(db, item, qty, cost, StockMovementType.SaleReturn, ret.Id, ret.ReturnNo, now, actor.UserId);
        foreach (var p in old.Payments)
            Ledger.MoneyEntry(db, p.Account!, 0, p.Amount, MoneyTxnType.SaleReturn, now, actor.UserId, ret.Id, ret.ReturnNo,
                customer?.Id, $"Correction of {old.InvoiceNo}", shiftId);
        if (customer != null)
        {
            Ledger.PartyEntry(db, customer, 0, old.Total, PartyTxnType.SaleReturn, now, actor.UserId, ret.Id, ret.ReturnNo, $"Correction of {old.InvoiceNo}");
            Ledger.PartyEntry(db, customer, old.PaidAmount, 0, PartyTxnType.Payment, now, actor.UserId, ret.Id, ret.ReturnNo, "Refund paid");
        }
        return ret;
    }

    private SaleResult PostSale(PosDbContext db, Actor actor, SaleRequest req, Dictionary<int, decimal>? keptPrices)
    {
            var service = Money.Round(req.ServiceCharge);
            if (req.Lines.Count == 0 && service == 0) throw new BusinessException("The bill is empty.");
            var now = _clock.Now;
            var open = Ledger.OpenShiftOwner(db);
            var shiftId = open?.Id;
            if (RequiresShift(db))
            {
                if (open == null) throw new BusinessException("No shift is open. Open a shift before selling.");
                if (open.Value.UserId != actor.UserId)
                    throw new BusinessException($"The shift is open in the name of {open.Value.UserName}. Take over the shift to start selling.");
            }

            var items = Ledger.LoadItems(db, req.Lines.Select(l => l.ItemId));
            var inputs = new List<CalcLineInput>();
            foreach (var l in req.Lines)
            {
                if (!items.TryGetValue(l.ItemId, out var item)) throw new BusinessException("Item not found.");
                if (!item.IsActive) throw new BusinessException($"\"{item.Name}\" is inactive and cannot be sold.");
                var price = keptPrices != null && keptPrices.TryGetValue(item.Id, out var kept) ? kept : item.SalePrice;
                if (price <= 0) throw new BusinessException($"\"{item.Name}\" has no sale price.");
                Ledger.ValidateQty(item, item.Unit, l.Qty);
                inputs.Add(new CalcLineInput(l.Qty, price, Pricing.MaxDiscountPerUnit(price, item.MaxDiscountType, item.MaxDiscountValue), l.DiscountPerUnit, item.Name));
            }

            var calc = SaleCalculator.Calculate(inputs, req.BillDiscount, req.OverrideDiscountLimit);
            if (!calc.IsValid) throw new BusinessException(string.Join(Environment.NewLine, calc.Violations));

            // ---- payments ----
            var cashAccount = Ledger.CashAccount(db);
            var payments = new List<(PaymentAccount Account, decimal Amount)>();
            var refs = new Dictionary<int, string>();
            foreach (var p in req.Payments.Where(p => p.Amount != 0))
            {
                if (p.Amount < 0) throw new BusinessException("Payment amounts cannot be negative.");
                var acc = Ledger.ActiveAccount(db, p.AccountId);
                var existing = payments.FindIndex(x => x.Account.Id == acc.Id);
                if (existing >= 0) payments[existing] = (acc, payments[existing].Amount + Money.Round(p.Amount));
                else payments.Add((acc, Money.Round(p.Amount)));
                var r = CleanReference(p.Reference);
                if (r != null && acc.Id != cashAccount.Id)
                    refs[acc.Id] = refs.TryGetValue(acc.Id, out var prev) ? $"{prev}, {r}" : r;
            }
            decimal tendered = payments.Sum(p => p.Amount);
            decimal nonCash = payments.Where(p => p.Account.Id != cashAccount.Id).Sum(p => p.Amount);
            var total = calc.Total + service;
            if (nonCash > total)
                throw new BusinessException("Card/bank payment cannot be more than the bill. Only cash can have change.");
            decimal change = Math.Max(0, tendered - total);
            decimal paid = tendered - change;
            decimal credit = total - paid;

            Party? customer = null;
            if (req.CustomerId != null)
            {
                customer = db.Parties.Find(req.CustomerId.Value);
                if (customer == null || customer.Type != PartyType.Customer) throw new BusinessException("Customer not found.");
                if (!customer.IsActive) throw new BusinessException("This customer is inactive.");
            }
            if (credit > 0)
            {
                if (customer == null)
                    throw new BusinessException($"Payment is short by {credit:N2}. Select a customer to sell on credit.");
                if (customer.CreditLimit > 0 && customer.Balance + credit > customer.CreditLimit)
                    throw new BusinessException(
                        $"Credit limit exceeded for {customer.Name}. Limit: {customer.CreditLimit:N2}, " +
                        $"current balance: {customer.Balance:N2}, this bill on credit: {credit:N2}.");
            }

            var sale = new Sale
            {
                InvoiceNo = Ledger.NextNumber(db, "INV"),
                Date = now, CustomerId = customer?.Id, UserId = actor.UserId, ShiftId = shiftId,
                GrossAmount = calc.Gross, LineDiscount = calc.LineDiscount, BillDiscount = calc.BillDiscount,
                Total = total, PaidAmount = paid, CreditAmount = credit, Tendered = tendered, Change = change,
                DiscountOverridden = req.OverrideDiscountLimit, Notes = req.Notes,
                WalkInName = Clip(req.WalkInName, 60),
                ServiceCharge = service, ServiceNote = service > 0 ? Clip(req.ServiceNote, 120) : null
            };
            for (int i = 0; i < req.Lines.Count; i++)
            {
                var l = req.Lines[i];
                var item = items[l.ItemId];
                var c = calc.Lines[i];
                sale.Lines.Add(new SaleLine
                {
                    ItemId = item.Id, ItemName = item.Name, UnitSymbol = item.Unit?.Symbol ?? "",
                    Qty = l.Qty, UnitPrice = inputs[i].UnitPrice, DiscountPerUnit = Money.Round(l.DiscountPerUnit),
                    BillDiscountShare = c.BillShare, LineTotal = c.LineTotal
                });
            }
            // Money taken: cash after change, and every other account in full.
            foreach (var (acc, amount) in payments)
            {
                var net = acc.Id == cashAccount.Id ? amount - change : amount;
                if (net > 0) sale.Payments.Add(new SalePayment { AccountId = acc.Id, Amount = net, Reference = refs.GetValueOrDefault(acc.Id) });
            }
            db.Sales.Add(sale);
            db.SaveChanges();

            // ---- stock (cost captured at the moment of sale) ----
            foreach (var line in sale.Lines)
            {
                var item = items[line.ItemId];
                var cost = Ledger.StockOut(db, item, line.Qty, StockMovementType.Sale, sale.Id, sale.InvoiceNo, now, actor.UserId);
                line.CostTotal = cost;
                line.UnitCost = Money.RoundCost(cost / line.Qty);
            }
            sale.CostTotal = sale.Lines.Sum(l => l.CostTotal);

            // ---- money ----
            foreach (var sp in sale.Payments)
            {
                var acc = payments.First(p => p.Account.Id == sp.AccountId).Account;
                var what = customer == null ? "Sale" : $"Sale to {customer.Name}";
                if (sp.Reference != null) what += $" · Ref {sp.Reference}";
                Ledger.MoneyEntry(db, acc, sp.Amount, 0, MoneyTxnType.Sale, now, actor.UserId, sale.Id, sale.InvoiceNo,
                    customer?.Id, what, shiftId);
            }

            // ---- customer ledger ----
            if (customer != null)
            {
                Ledger.PartyEntry(db, customer, sale.Total, 0, PartyTxnType.Sale, now, actor.UserId, sale.Id, sale.InvoiceNo,
                    sale.WalkInName == null ? "Sale invoice" : $"Sale invoice · taken by {sale.WalkInName}");
                if (paid > 0)
                    Ledger.PartyEntry(db, customer, 0, paid, PartyTxnType.Receipt, now, actor.UserId, sale.Id, sale.InvoiceNo, "Paid at sale");
            }

            if (req.OverrideDiscountLimit)
                Ledger.Audit(db, actor.UserId, "DiscountOverride",
                    $"{sale.InvoiceNo}: discount {sale.TotalDiscount:N2} on gross {sale.GrossAmount:N2}", now);

            var low = sale.Lines.Select(l => items[l.ItemId]).Distinct().Where(i => i.IsLowStock).ToList();
            return new SaleResult { Sale = sale, LowStockItems = low };
    }

    public SaleReturn ReturnSale(Actor actor, SaleReturnRequest req)
    {
        actor.Demand(Permission.SaleReturn);
        var lines = req.Lines.Where(l => l.Qty != 0).ToList();
        var serviceBack = Money.Round(req.ServiceRefund);
        if (serviceBack < 0) throw new BusinessException("Service charges cannot be negative.");
        if (lines.Count == 0 && serviceBack == 0) throw new BusinessException("Enter the quantity to return.");

        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var shiftId = Ledger.OpenShiftId(db);
            Sale? sale = null;
            Party? customer = null;
            if (req.SaleId != null)
            {
                sale = db.Sales.Include(s => s.Lines).FirstOrDefault(s => s.Id == req.SaleId)
                       ?? throw new BusinessException("Invoice not found.");
                if (sale.CustomerId != null) customer = db.Parties.Find(sale.CustomerId.Value);
            }
            else if (req.CustomerId != null)
            {
                customer = db.Parties.Find(req.CustomerId.Value);
                if (customer == null || customer.Type != PartyType.Customer) throw new BusinessException("Customer not found.");
            }

            var items = Ledger.LoadItems(db, lines.Select(l => l.ItemId));
            var ret = new SaleReturn
            {
                ReturnNo = Ledger.NextNumber(db, "SR"),
                Date = now, SaleId = sale?.Id, CustomerId = customer?.Id, UserId = actor.UserId, ShiftId = shiftId,
                Reason = req.Reason
            };

            var stockFactor = new Dictionary<int, decimal>(); // return line index → unit factor
            foreach (var l in lines)
            {
                if (sale != null)
                {
                    var sl = sale.Lines.FirstOrDefault(x => x.Id == l.SaleLineId)
                             ?? throw new BusinessException("Invoice line not found.");
                    var item = items.TryGetValue(sl.ItemId, out var it) ? it : throw new BusinessException("Item not found.");
                    // The invoice may be in an older unit (e.g. sold per box, now stocked per piece).
                    var factor = Ledger.UnitFactorSince(db, item.Id, sale.Date, sl.UnitSymbol);
                    if (factor == 1) Ledger.ValidateQty(item, item.Unit, l.Qty);
                    else
                    {
                        if (l.Qty <= 0 || Money.RoundQty(l.Qty) != l.Qty) throw new BusinessException($"Enter a valid quantity for \"{sl.ItemName}\".");
                        Ledger.ValidateQty(item, item.Unit, Money.RoundQty(l.Qty * factor));
                    }
                    stockFactor[ret.Lines.Count] = factor;
                    var remaining = sl.Qty - sl.ReturnedQty;
                    if (l.Qty > remaining)
                        throw new BusinessException($"\"{sl.ItemName}\": only {remaining:0.###} can be returned.");

                    decimal amount, cost;
                    if (l.Qty == remaining)
                    {
                        amount = sl.LineTotal - sl.ReturnedAmount;
                        cost = sl.CostTotal - sl.ReturnedCost;
                    }
                    else
                    {
                        amount = Money.Round(sl.LineTotal * l.Qty / sl.Qty);
                        cost = Money.Round(sl.CostTotal * l.Qty / sl.Qty);
                    }
                    sl.ReturnedQty += l.Qty;
                    sl.ReturnedAmount += amount;
                    sl.ReturnedCost += cost;
                    ret.Lines.Add(new SaleReturnLine
                    {
                        SaleLineId = sl.Id, ItemId = item.Id, ItemName = sl.ItemName, Qty = l.Qty,
                        LineTotal = amount, CostTotal = cost
                    });
                }
                else
                {
                    if (!items.TryGetValue(l.ItemId, out var item)) throw new BusinessException("Item not found.");
                    Ledger.ValidateQty(item, item.Unit, l.Qty);
                    if (l.UnitPrice < 0) throw new BusinessException("Refund price cannot be negative.");
                    ret.Lines.Add(new SaleReturnLine
                    {
                        ItemId = item.Id, ItemName = item.Name, Qty = l.Qty,
                        LineTotal = Money.Round(l.Qty * l.UnitPrice),
                        CostTotal = Money.Round(l.Qty * item.AverageCost)
                    });
                }
            }

            if (serviceBack > 0)
            {
                var left = sale == null ? 0 : sale.ServiceCharge - sale.ReturnedServiceCharge;
                if (serviceBack > left) throw new BusinessException($"Only {left:N2} of the service charge can be given back.");
                sale!.ReturnedServiceCharge += serviceBack;
                ret.ServiceCharge = serviceBack;
            }
            ret.Total = ret.Lines.Sum(x => x.LineTotal) + serviceBack;
            ret.CostTotal = ret.Lines.Sum(x => x.CostTotal);

            decimal refund = Money.Round(req.RefundAmount ?? ret.Total);
            if (refund < 0 || refund > ret.Total)
                throw new BusinessException($"Refund must be between 0 and {ret.Total:N2}.");
            decimal credit = ret.Total - refund;
            if (credit > 0 && customer == null)
                throw new BusinessException("Without a customer the full amount must be refunded.");
            PaymentAccount? refundAccount = null;
            if (refund > 0)
            {
                refundAccount = req.RefundAccountId != null ? Ledger.ActiveAccount(db, req.RefundAccountId.Value) : Ledger.CashAccount(db);
            }
            ret.RefundAccountId = refundAccount?.Id;
            ret.RefundAmount = refund;
            ret.CreditAmount = credit;
            if (sale != null) sale.ReturnedAmount += ret.Total;

            db.SaleReturns.Add(ret);
            db.SaveChanges();

            for (int i = 0; i < ret.Lines.Count; i++)
            {
                var rl = ret.Lines[i];
                var stockQty = stockFactor.TryGetValue(i, out var f) ? Money.RoundQty(rl.Qty * f) : rl.Qty;
                Ledger.StockIn(db, items[rl.ItemId], stockQty, rl.CostTotal, StockMovementType.SaleReturn, ret.Id, ret.ReturnNo, now, actor.UserId);
            }

            if (refundAccount != null)
                Ledger.MoneyEntry(db, refundAccount, 0, refund, MoneyTxnType.SaleReturn, now, actor.UserId, ret.Id, ret.ReturnNo,
                    customer?.Id, sale != null ? $"Return against {sale.InvoiceNo}" : "Sale return", shiftId);

            if (customer != null)
            {
                Ledger.PartyEntry(db, customer, 0, ret.Total, PartyTxnType.SaleReturn, now, actor.UserId, ret.Id, ret.ReturnNo,
                    sale != null ? $"Return against {sale.InvoiceNo}" : "Sale return");
                if (refund > 0)
                    Ledger.PartyEntry(db, customer, refund, 0, PartyTxnType.Payment, now, actor.UserId, ret.Id, ret.ReturnNo, "Refund paid");
            }
            Ledger.Audit(db, actor.UserId, "SaleReturn", $"{ret.ReturnNo} total {ret.Total:N2}", now);
            return ret;
        });
    }

    public Sale? GetSale(int id)
    {
        using var db = _db.Create();
        return db.Sales.AsNoTracking()
            .Include(s => s.Lines).ThenInclude(l => l.Item)
            .Include(s => s.Payments).ThenInclude(p => p.Account)
            .Include(s => s.Customer).Include(s => s.User)
            .AsSplitQuery()
            .FirstOrDefault(s => s.Id == id);
    }

    public Sale? FindByInvoiceNo(string invoiceNo)
    {
        invoiceNo = invoiceNo.Trim().ToUpperInvariant();
        if (invoiceNo.Length == 0) return null;
        using var db = _db.Create();
        int? id = db.Sales.Where(s => s.InvoiceNo == invoiceNo).Select(s => (int?)s.Id).FirstOrDefault();
        if (id == null && int.TryParse(invoiceNo, out var n))
        {
            var formatted = $"INV-{n:000000}";
            id = db.Sales.Where(s => s.InvoiceNo == formatted).Select(s => (int?)s.Id).FirstOrDefault();
        }
        return id == null ? null : GetSale(id.Value);
    }

    private static string? Clip(string? text, int max)
    {
        var t = text?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length <= max ? t : t[..max];
    }

    public const int ReferenceMaxLength = 40;

    /// <summary>Trims a slip / transaction number. Refuses anything that looks like a full card number, so card numbers are never stored.</summary>
    public static string? CleanReference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return null;
        var r = string.Join(' ', reference.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (r.Length > ReferenceMaxLength) throw new BusinessException($"The slip / ref no. can be at most {ReferenceMaxLength} characters.");
        var digits = r.Count(char.IsDigit);
        if (digits >= 13 && digits <= 19 && r.All(c => char.IsDigit(c) || c is ' ' or '-'))
            throw new BusinessException("That looks like a card number. Enter the slip or transaction number instead, never the card number.");
        return r;
    }

    public List<Sale> Search(DateTime from, DateTime to, string? text, int? customerId = null, int? userId = null)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var q = db.Sales.AsNoTracking().Include(s => s.Customer).Include(s => s.User)
            .Where(s => s.Date >= start && s.Date < end);
        if (customerId != null) q = q.Where(s => s.CustomerId == customerId);
        if (userId != null) q = q.Where(s => s.UserId == userId);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var t = $"%{text.Trim()}%";
            q = q.Where(s => EF.Functions.Like(s.InvoiceNo, t) || (s.Customer != null && EF.Functions.Like(s.Customer.Name, t))
                             || (s.WalkInName != null && EF.Functions.Like(s.WalkInName, t))
                             || s.Payments.Any(p => p.Reference != null && EF.Functions.Like(p.Reference, t)));
        }
        return q.OrderByDescending(s => s.Id).ToList();
    }

    /// <summary>Invoices that contain an item (newest first). Used when a customer brings an item back and you scan it.</summary>
    public List<Sale> SearchByItem(int itemId, DateTime? from = null, DateTime? to = null, int max = 300)
    {
        using var db = _db.Create();
        var q = db.Sales.AsNoTracking().Include(s => s.Customer).Include(s => s.User)
            .Where(s => s.Lines.Any(l => l.ItemId == itemId));
        if (from != null) { var start = DateRange.From(from.Value); q = q.Where(s => s.Date >= start); }
        if (to != null) { var end = DateRange.ToExclusive(to.Value); q = q.Where(s => s.Date < end); }
        return q.OrderByDescending(s => s.Id).Take(max).ToList();
    }

    public SaleReturn? GetReturn(int id)
    {
        using var db = _db.Create();
        return db.SaleReturns.AsNoTracking().Include(r => r.Lines).ThenInclude(l => l.Item).ThenInclude(i => i!.Unit).Include(r => r.Sale)
            .Include(r => r.Customer).Include(r => r.RefundAccount).Include(r => r.User)
            .AsSplitQuery().FirstOrDefault(r => r.Id == id);
    }

    public List<SaleReturn> SearchReturns(DateTime from, DateTime to, int? userId = null)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        return db.SaleReturns.AsNoTracking().Include(r => r.Sale).Include(r => r.Customer).Include(r => r.User)
            .Where(r => r.Date >= start && r.Date < end && (userId == null || r.UserId == userId)).OrderByDescending(r => r.Id).ToList();
    }

    private static bool RequiresShift(PosDbContext db) =>
        !string.Equals(db.Settings.Find(SettingKeys.RequireShiftForSales)?.Value, "false", StringComparison.OrdinalIgnoreCase);
}
