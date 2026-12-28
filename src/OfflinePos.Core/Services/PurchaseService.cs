using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

public sealed class PurchaseLineRequest
{
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    /// <summary>Optional new sale price for the item.</summary>
    public decimal? NewSalePrice { get; set; }
    /// <summary>
    /// True to give the item this place in the shop (shelf / row / cabin, each may be empty) when the goods are put
    /// away. False keeps the item's current place.
    /// </summary>
    public bool SetPlace { get; set; }
    public string? Shelf { get; set; }
    public string? Row { get; set; }
    public string? Cabin { get; set; }
}

public sealed class PurchaseRequest
{
    public int? SupplierId { get; set; }
    public string? SupplierInvoiceNo { get; set; }
    public List<PurchaseLineRequest> Lines { get; set; } = new();
    public decimal Discount { get; set; }
    public decimal OtherCharges { get; set; }
    public int? PaidAccountId { get; set; }
    public decimal PaidAmount { get; set; }
    public string? Notes { get; set; }
}

public sealed class PurchaseReturnLineRequest
{
    public int? PurchaseLineId { get; set; }
    public int ItemId { get; set; }
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
}

public sealed class PurchaseReturnRequest
{
    public int? PurchaseId { get; set; }
    public int? SupplierId { get; set; }
    public List<PurchaseReturnLineRequest> Lines { get; set; } = new();
    public int? RefundAccountId { get; set; }
    /// <summary>Received back in cash/bank now. The rest reduces the amount owed to the supplier.</summary>
    public decimal RefundAmount { get; set; }
    /// <summary>Why the goods go back; one of <see cref="PurchaseReturnReasons.All"/> or the shop's own words.</summary>
    public string? Reason { get; set; }
    public string? Notes { get; set; }
}

public sealed class PurchaseService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public PurchaseService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public Purchase CreatePurchase(Actor actor, PurchaseRequest req)
    {
        actor.Demand(Permission.ManagePurchases);
        if (req.Lines.Count == 0) throw new BusinessException("Add at least one item.");

        using var db = _db.Create();
        return Ledger.InTransaction(db, () => PostPurchase(db, actor, req));
    }

    /// <summary>
    /// Edits a posted purchase without overwriting it: the corrected purchase is posted and the old one reversed, both
    /// or neither. Stock is taken back at the old cost. If some of those goods are already sold, the cost difference on
    /// the sold quantity goes to profit and loss (purchase return difference), not into the remaining stock.
    /// </summary>
    public Purchase CorrectPurchase(Actor actor, int purchaseId, PurchaseRequest req)
    {
        actor.Demand(Permission.ManagePurchases);
        if (req.Lines.Count == 0) throw new BusinessException("Add at least one item.");

        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var old = db.Purchases.Include(x => x.Lines).FirstOrDefault(x => x.Id == purchaseId)
                      ?? throw new BusinessException("Purchase not found.");
            if (old.Lines.Any(l => l.ReturnedQty > 0))
                throw new BusinessException($"{old.PurchaseNo} already has a return, so it cannot be edited.");
            var items = Ledger.LoadItems(db, old.Lines.Select(l => l.ItemId).Concat(req.Lines.Select(l => l.ItemId)));
            foreach (var l in old.Lines)
                if (Ledger.UnitFactorSince(db, l.ItemId, old.Date, l.UnitSymbol) != 1)
                    throw new BusinessException($"The unit of \"{l.ItemName}\" changed after this purchase, so it cannot be edited. Use a stock adjustment.");
            // Stock bought at zero cost may have been given its cost since (at the till or in bulk). Take that back first,
            // or the corrected purchase would add the cost a second time.
            foreach (var g in old.Lines.GroupBy(l => l.ItemId).Where(g => g.Sum(l => l.LandedTotal) == 0))
            {
                var item = items[g.Key];
                if (item.StockQty <= 0 || item.StockValue == 0 ||
                    !db.StockMovements.Any(m => m.ItemId == item.Id && m.RefNo == "COST" && m.Date >= old.Date)) continue;
                var share = Money.Round(item.StockValue * Math.Min(item.StockQty, g.Sum(l => l.Qty)) / item.StockQty);
                item.StockValue = Money.Round(item.StockValue - share);
                db.StockMovements.Add(new StockMovement
                {
                    Date = _clock.Now, ItemId = item.Id, Type = StockMovementType.Opening, RefId = item.Id, RefNo = "COST",
                    ValueOut = share, UserId = actor.UserId
                });
            }
            var before = old.Lines.Select(l => l.ItemId).Distinct().ToDictionary(id => id, id => (Qty: items[id].StockQty, Value: items[id].StockValue));

            var p = PostPurchase(db, actor, req);
            var now = _clock.Now;
            var shiftId = Ledger.OpenShiftId(db);
            var supplier = old.SupplierId != null ? db.Parties.Find(old.SupplierId.Value) : null;
            var ret = new PurchaseReturn
            {
                ReturnNo = Ledger.NextNumber(db, "PR"), Date = now, PurchaseId = old.Id, SupplierId = old.SupplierId, UserId = actor.UserId,
                Reason = "Correction", Notes = $"Correction of {old.PurchaseNo}, replaced by {p.PurchaseNo}",
                Total = old.Total, RefundAmount = old.PaidAmount, CreditAmount = old.CreditAmount, RefundAccountId = old.PaidAccountId
            };
            var removals = new List<(Item Item, decimal Qty, decimal Value)>();
            foreach (var g in old.Lines.GroupBy(l => l.ItemId))
            {
                var item = items[g.Key];
                decimal oldQty = g.Sum(l => l.Qty), oldValue = g.Sum(l => l.LandedTotal);
                decimal newQty = p.Lines.Where(l => l.ItemId == g.Key).Sum(l => l.Qty);
                decimal newValue = p.Lines.Where(l => l.ItemId == g.Key).Sum(l => l.LandedTotal);
                var (stockQty, stockValue) = before[g.Key];
                var stillHere = Math.Min(stockQty, oldQty);
                var sold = oldQty - stillHere;
                if (newQty < sold)
                    throw new BusinessException($"\"{item.Name}\": {sold:0.###} from this purchase are already sold, so the quantity cannot be less than that.");
                var keep = stockValue - Money.Round(oldValue * stillHere / oldQty)
                           + (newQty == 0 ? 0 : newValue - Money.Round(newValue * sold / newQty));
                keep = stockQty + newQty - oldQty == 0 ? 0 : Math.Max(0, keep);
                removals.Add((item, oldQty, stockValue + newValue - keep));
            }
            foreach (var l in old.Lines)
            {
                l.ReturnedQty = l.Qty;
                ret.Lines.Add(new PurchaseReturnLine { PurchaseLineId = l.Id, ItemId = l.ItemId, ItemName = l.ItemName, Qty = l.Qty,
                    UnitPrice = l.LandedUnitCost, LineTotal = l.LandedTotal });
            }
            db.PurchaseReturns.Add(ret);
            db.SaveChanges();

            foreach (var (item, qty, value) in removals)
            {
                Ledger.StockOutAt(db, item, qty, value, StockMovementType.PurchaseReturn, ret.Id, ret.ReturnNo, now, actor.UserId);
                ret.CostTotal += value;
                var lines = ret.Lines.Where(l => l.ItemId == item.Id).ToList();
                lines[0].CostTotal = value;
            }
            if (old.PaidAmount > 0)
                Ledger.MoneyEntry(db, db.Accounts.Find(old.PaidAccountId!.Value)!, old.PaidAmount, 0, MoneyTxnType.PurchaseReturn, now,
                    actor.UserId, ret.Id, ret.ReturnNo, supplier?.Id, $"Correction of {old.PurchaseNo}", shiftId);
            if (supplier != null)
            {
                Ledger.PartyEntry(db, supplier, old.Total, 0, PartyTxnType.PurchaseReturn, now, actor.UserId, ret.Id, ret.ReturnNo, $"Correction of {old.PurchaseNo}");
                if (old.PaidAmount > 0)
                    Ledger.PartyEntry(db, supplier, 0, old.PaidAmount, PartyTxnType.Receipt, now, actor.UserId, ret.Id, ret.ReturnNo, "Refund received");
            }
            Ledger.Audit(db, actor.UserId, "PurchaseCorrection", $"{old.PurchaseNo} ({old.Total:N2}) reversed by {ret.ReturnNo}, new {p.PurchaseNo} ({p.Total:N2})", now);
            return p;
        });
    }

    private Purchase PostPurchase(PosDbContext db, Actor actor, PurchaseRequest req)
    {
            var now = _clock.Now;
            var shiftId = Ledger.OpenShiftId(db);
            var items = Ledger.LoadItems(db, req.Lines.Select(l => l.ItemId));

            Party? supplier = null;
            if (req.SupplierId != null)
            {
                supplier = db.Parties.Find(req.SupplierId.Value);
                if (supplier == null || supplier.Type != PartyType.Supplier) throw new BusinessException("Supplier not found.");
                if (!supplier.IsActive) throw new BusinessException("This supplier is inactive.");
            }

            var p = new Purchase
            {
                PurchaseNo = Ledger.NextNumber(db, "PUR"),
                Date = now, SupplierId = supplier?.Id, SupplierInvoiceNo = req.SupplierInvoiceNo?.Trim(),
                UserId = actor.UserId, Notes = req.Notes
            };
            foreach (var l in req.Lines)
            {
                if (!items.TryGetValue(l.ItemId, out var item)) throw new BusinessException("Item not found.");
                Ledger.ValidateQty(item, item.Unit, l.Qty);
                if (l.UnitCost < 0) throw new BusinessException($"Cost of \"{item.Name}\" cannot be negative.");
                if (l.NewSalePrice is < 0) throw new BusinessException($"Sale price of \"{item.Name}\" cannot be negative.");
                if (l.SetPlace)
                {
                    l.Shelf = ShopLocation.Clean(l.Shelf, "Shelf");
                    l.Row = ShopLocation.Clean(l.Row, "Row");
                    l.Cabin = ShopLocation.Clean(l.Cabin, "Cabin");
                }
                p.Lines.Add(new PurchaseLine
                {
                    ItemId = item.Id, ItemName = item.Name, UnitSymbol = item.Unit?.Symbol ?? "", Qty = l.Qty, UnitCost = Money.RoundCost(l.UnitCost),
                    LineTotal = Money.Round(l.Qty * l.UnitCost)
                });
            }

            p.SubTotal = p.Lines.Sum(x => x.LineTotal);
            p.Discount = Money.Round(req.Discount);
            p.OtherCharges = Money.Round(req.OtherCharges);
            if (p.Discount < 0 || p.OtherCharges < 0) throw new BusinessException("Discount and charges cannot be negative.");
            if (p.Discount > p.SubTotal) throw new BusinessException("Discount cannot be more than the purchase amount.");
            p.Total = p.SubTotal - p.Discount + p.OtherCharges;

            // Landed cost: spread discount and charges over the lines by value.
            var weights = p.Lines.Select(x => x.LineTotal).ToList();
            var disc = Money.Allocate(p.Discount, weights, capByWeight: true);
            var charges = Money.Allocate(p.OtherCharges, weights.Sum() == 0 ? p.Lines.Select(x => x.Qty).ToList() : weights);
            for (int i = 0; i < p.Lines.Count; i++)
                p.Lines[i].LandedTotal = p.Lines[i].LineTotal - disc[i] + charges[i];

            p.PaidAmount = Money.Round(req.PaidAmount);
            if (p.PaidAmount < 0 || p.PaidAmount > p.Total)
                throw new BusinessException($"Paid amount must be between 0 and {p.Total:N2}.");
            p.CreditAmount = p.Total - p.PaidAmount;
            if (p.CreditAmount > 0 && supplier == null)
                throw new BusinessException("Select a supplier to buy on credit, or pay the full amount.");
            PaymentAccount? account = null;
            if (p.PaidAmount > 0)
            {
                account = req.PaidAccountId != null ? Ledger.ActiveAccount(db, req.PaidAccountId.Value) : Ledger.CashAccount(db);
                p.PaidAccountId = account.Id;
            }

            db.Purchases.Add(p);
            db.SaveChanges();

            for (int i = 0; i < p.Lines.Count; i++)
            {
                var line = p.Lines[i];
                var item = items[line.ItemId];
                Ledger.StockIn(db, item, line.Qty, line.LandedTotal, StockMovementType.Purchase, p.Id, p.PurchaseNo, now, actor.UserId);
                item.LastPurchaseCost = line.LandedUnitCost;
                var newPrice = req.Lines[i].NewSalePrice;
                if (newPrice is > 0 && newPrice.Value != item.SalePrice)
                {
                    Ledger.Audit(db, actor.UserId, "PriceChange", $"{item.Code} {item.Name}: {item.SalePrice:N2} → {newPrice.Value:N2} ({p.PurchaseNo})", now);
                    item.SalePrice = Money.Round(newPrice.Value);
                }
                var r = req.Lines[i];
                if (r.SetPlace && (item.Shelf != r.Shelf || item.Row != r.Row || item.Cabin != r.Cabin))
                {
                    var from = item.HasLocation ? item.LocationText : "not placed";
                    item.Shelf = r.Shelf;
                    item.Row = r.Row;
                    item.Cabin = r.Cabin;
                    Ledger.Audit(db, actor.UserId, "ItemPlace", $"{item.Code} {item.Name}: {from} → {(item.HasLocation ? item.LocationText : "not placed")} ({p.PurchaseNo})", now);
                }
            }

            if (account != null)
                Ledger.MoneyEntry(db, account, 0, p.PaidAmount, MoneyTxnType.Purchase, now, actor.UserId, p.Id, p.PurchaseNo,
                    supplier?.Id, supplier == null ? "Cash purchase" : $"Purchase from {supplier.Name}", shiftId);
            if (supplier != null)
            {
                Ledger.PartyEntry(db, supplier, 0, p.Total, PartyTxnType.Purchase, now, actor.UserId, p.Id, p.PurchaseNo,
                    string.IsNullOrEmpty(p.SupplierInvoiceNo) ? "Purchase" : $"Purchase, bill {p.SupplierInvoiceNo}");
                if (p.PaidAmount > 0)
                    Ledger.PartyEntry(db, supplier, p.PaidAmount, 0, PartyTxnType.Payment, now, actor.UserId, p.Id, p.PurchaseNo, "Paid with purchase");
            }
            return p;
    }

    public PurchaseReturn ReturnPurchase(Actor actor, PurchaseReturnRequest req)
    {
        actor.Demand(Permission.ManagePurchases);
        var lines = req.Lines.Where(l => l.Qty != 0).ToList();
        if (lines.Count == 0) throw new BusinessException("Enter the quantity to return.");

        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var shiftId = Ledger.OpenShiftId(db);
            Purchase? purchase = null;
            Party? supplier = null;
            if (req.PurchaseId != null)
            {
                purchase = db.Purchases.Include(x => x.Lines).FirstOrDefault(x => x.Id == req.PurchaseId)
                           ?? throw new BusinessException("Purchase not found.");
                if (purchase.SupplierId != null) supplier = db.Parties.Find(purchase.SupplierId.Value);
            }
            else if (req.SupplierId != null)
            {
                supplier = db.Parties.Find(req.SupplierId.Value);
                if (supplier == null || supplier.Type != PartyType.Supplier) throw new BusinessException("Supplier not found.");
            }

            var items = Ledger.LoadItems(db, lines.Select(l => l.ItemId)
                .Concat(purchase?.Lines.Select(x => x.ItemId) ?? Enumerable.Empty<int>()));
            var ret = new PurchaseReturn
            {
                ReturnNo = Ledger.NextNumber(db, "PR"),
                Date = now, PurchaseId = purchase?.Id, SupplierId = supplier?.Id, UserId = actor.UserId,
                Reason = CleanText(req.Reason, 60), Notes = CleanText(req.Notes, 200)
            };

            var stockFactor = new Dictionary<int, decimal>();
            foreach (var l in lines)
            {
                PurchaseLine? pl = null;
                int itemId = l.ItemId;
                if (purchase != null)
                {
                    pl = purchase.Lines.FirstOrDefault(x => x.Id == l.PurchaseLineId)
                         ?? throw new BusinessException("Purchase line not found.");
                    itemId = pl.ItemId;
                    var remaining = pl.Qty - pl.ReturnedQty;
                    if (l.Qty > remaining)
                        throw new BusinessException($"\"{pl.ItemName}\": only {remaining:0.###} can be returned.");
                    pl.ReturnedQty += l.Qty;
                }
                if (!items.TryGetValue(itemId, out var item)) throw new BusinessException("Item not found.");
                // The purchase may be in an older unit of the item.
                var factor = purchase != null ? Ledger.UnitFactorSince(db, item.Id, purchase.Date, pl?.UnitSymbol) : 1;
                if (factor == 1) Ledger.ValidateQty(item, item.Unit, l.Qty);
                else
                {
                    if (l.Qty <= 0 || Money.RoundQty(l.Qty) != l.Qty) throw new BusinessException($"Enter a valid quantity for \"{item.Name}\".");
                    Ledger.ValidateQty(item, item.Unit, Money.RoundQty(l.Qty * factor));
                }
                stockFactor[ret.Lines.Count] = factor;
                if (l.UnitPrice < 0) throw new BusinessException("Return price cannot be negative.");
                ret.Lines.Add(new PurchaseReturnLine
                {
                    PurchaseLineId = pl?.Id, ItemId = item.Id, ItemName = item.Name, Qty = l.Qty,
                    UnitPrice = Money.RoundCost(l.UnitPrice), LineTotal = Money.Round(l.Qty * l.UnitPrice)
                });
            }
            ret.Total = ret.Lines.Sum(x => x.LineTotal);
            ret.RefundAmount = Money.Round(req.RefundAmount);
            if (ret.RefundAmount < 0 || ret.RefundAmount > ret.Total)
                throw new BusinessException($"Refund must be between 0 and {ret.Total:N2}.");
            ret.CreditAmount = ret.Total - ret.RefundAmount;
            if (ret.CreditAmount > 0 && supplier == null)
                throw new BusinessException("Without a supplier the full amount must be received back.");
            PaymentAccount? account = null;
            if (ret.RefundAmount > 0)
            {
                account = req.RefundAccountId != null ? Ledger.ActiveAccount(db, req.RefundAccountId.Value) : Ledger.CashAccount(db);
                ret.RefundAccountId = account.Id;
            }

            db.PurchaseReturns.Add(ret);
            db.SaveChanges();

            for (int i = 0; i < ret.Lines.Count; i++)
            {
                var rl = ret.Lines[i];
                var stockQty = stockFactor.TryGetValue(i, out var f) ? Money.RoundQty(rl.Qty * f) : rl.Qty;
                rl.CostTotal = Ledger.StockOut(db, items[rl.ItemId], stockQty, StockMovementType.PurchaseReturn, ret.Id, ret.ReturnNo, now, actor.UserId);
            }
            ret.CostTotal = ret.Lines.Sum(x => x.CostTotal);

            if (account != null)
                Ledger.MoneyEntry(db, account, ret.RefundAmount, 0, MoneyTxnType.PurchaseReturn, now, actor.UserId, ret.Id, ret.ReturnNo,
                    supplier?.Id, "Purchase return refund", shiftId);
            if (supplier != null)
            {
                Ledger.PartyEntry(db, supplier, ret.Total, 0, PartyTxnType.PurchaseReturn, now, actor.UserId, ret.Id, ret.ReturnNo,
                    (purchase != null ? $"Return against {purchase.PurchaseNo}" : "Purchase return") + (ret.Reason != null ? $" · {ret.Reason}" : ""));
                if (ret.RefundAmount > 0)
                    Ledger.PartyEntry(db, supplier, 0, ret.RefundAmount, PartyTxnType.Receipt, now, actor.UserId, ret.Id, ret.ReturnNo, "Refund received");
            }
            Ledger.Audit(db, actor.UserId, "PurchaseReturn", $"{ret.ReturnNo} total {ret.Total:N2}" + (ret.Reason != null ? $" · {ret.Reason}" : ""), now);
            return ret;
        });
    }

    private static string? CleanText(string? text, int max)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        return t.Length > max ? t[..max] : t;
    }

    public PurchaseReturn? GetPurchaseReturn(int id)
    {
        using var db = _db.Create();
        return db.PurchaseReturns.AsNoTracking().Include(r => r.Lines).ThenInclude(l => l.Item).ThenInclude(i => i!.Unit)
            .Include(r => r.Supplier).Include(r => r.Purchase).Include(r => r.RefundAccount).Include(r => r.User)
            .AsSplitQuery().FirstOrDefault(r => r.Id == id);
    }

    public Purchase? GetPurchase(int id)
    {
        using var db = _db.Create();
        return db.Purchases.AsNoTracking().Include(p => p.Lines).ThenInclude(l => l.Item)
            .Include(p => p.Supplier).Include(p => p.PaidAccount).Include(p => p.User)
            .AsSplitQuery().FirstOrDefault(p => p.Id == id);
    }

    public List<Purchase> Search(DateTime from, DateTime to, string? text)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var q = db.Purchases.AsNoTracking().Include(p => p.Supplier).Where(p => p.Date >= start && p.Date < end);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var t = $"%{text.Trim()}%";
            q = q.Where(p => EF.Functions.Like(p.PurchaseNo, t) || (p.SupplierInvoiceNo != null && EF.Functions.Like(p.SupplierInvoiceNo, t))
                             || (p.Supplier != null && EF.Functions.Like(p.Supplier.Name, t)));
        }
        return q.OrderByDescending(p => p.Id).ToList();
    }

    public List<PurchaseReturn> SearchReturns(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        return db.PurchaseReturns.AsNoTracking().Include(r => r.Supplier).Include(r => r.Purchase)
            .Where(r => r.Date >= start && r.Date < end).OrderByDescending(r => r.Id).ToList();
    }
}
