using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

/// <summary>
/// The only code that writes stock, money and party ledger entries and their cached balances.
/// Always called inside a database transaction owned by a service.
/// </summary>
internal static class Ledger
{
    public static void StockIn(PosDbContext db, Item item, decimal qty, decimal value, StockMovementType type,
        int refId, string refNo, DateTime date, int userId)
    {
        if (qty <= 0) throw new BusinessException($"Quantity for {item.Name} must be greater than zero.");
        if (value < 0) throw new BusinessException($"Value for {item.Name} cannot be negative.");
        value = Money.Round(value);
        item.StockQty = Money.RoundQty(item.StockQty + qty);
        item.StockValue = Money.Round(item.StockValue + value);
        item.UpdatedAt = date;
        db.StockMovements.Add(new StockMovement
        {
            Date = date, ItemId = item.Id, Type = type, RefId = refId, RefNo = refNo,
            QtyIn = qty, ValueIn = value, UserId = userId
        });
    }

    /// <summary>Removes stock at moving average cost. Returns the value removed.</summary>
    public static decimal StockOut(PosDbContext db, Item item, decimal qty, StockMovementType type,
        int refId, string refNo, DateTime date, int userId)
    {
        if (qty <= 0) throw new BusinessException($"Quantity for {item.Name} must be greater than zero.");
        if (qty > item.StockQty)
            throw new BusinessException(
                $"Not enough stock for \"{item.Name}\". Available: {item.StockQty:0.###}, required: {qty:0.###}.");

        decimal value = qty == item.StockQty
            ? item.StockValue // take everything: no rounding drift
            : Money.Round(item.StockValue * qty / item.StockQty);

        item.StockQty = Money.RoundQty(item.StockQty - qty);
        item.StockValue = item.StockQty == 0 ? 0 : Money.Round(item.StockValue - value);
        item.UpdatedAt = date;
        db.StockMovements.Add(new StockMovement
        {
            Date = date, ItemId = item.Id, Type = type, RefId = refId, RefNo = refNo,
            QtyOut = qty, ValueOut = value, UserId = userId
        });
        return value;
    }

    /// <summary>Takes out a given quantity and value (reversing a document at its own cost, not the average).</summary>
    public static void StockOutAt(PosDbContext db, Item item, decimal qty, decimal value, StockMovementType type,
        int refId, string refNo, DateTime date, int userId)
    {
        if (qty > item.StockQty) throw new BusinessException($"Not enough stock for \"{item.Name}\".");
        item.StockQty = Money.RoundQty(item.StockQty - qty);
        item.StockValue = Money.Round(item.StockValue - value);
        item.UpdatedAt = date;
        db.StockMovements.Add(new StockMovement
        {
            Date = date, ItemId = item.Id, Type = type, RefId = refId, RefNo = refNo,
            QtyOut = qty, ValueOut = value, UserId = userId
        });
    }

    public static void MoneyEntry(PosDbContext db, PaymentAccount account, decimal amountIn, decimal amountOut,
        MoneyTxnType type, DateTime date, int userId, int? refId, string? refNo, int? partyId, string? description,
        int? shiftId)
    {
        if (amountIn < 0 || amountOut < 0) throw new BusinessException("Amounts cannot be negative.");
        if (amountIn == 0 && amountOut == 0) return;
        amountIn = Domain.Money.Round(amountIn);
        amountOut = Domain.Money.Round(amountOut);
        account.Balance = Domain.Money.Round(account.Balance + amountIn - amountOut);
        db.MoneyTransactions.Add(new MoneyTransaction
        {
            Date = date, AccountId = account.Id, Type = type, AmountIn = amountIn, AmountOut = amountOut,
            RefId = refId, RefNo = refNo, PartyId = partyId, Description = description, UserId = userId,
            ShiftId = shiftId
        });
    }

    /// <summary>
    /// Debit: customer owes more / supplier is owed less. Credit: customer owes less / supplier is owed more.
    /// </summary>
    public static void PartyEntry(PosDbContext db, Party party, decimal debit, decimal credit, PartyTxnType type,
        DateTime date, int userId, int? refId, string? refNo, string? description)
    {
        if (debit < 0 || credit < 0) throw new BusinessException("Amounts cannot be negative.");
        if (debit == 0 && credit == 0) return;
        debit = Domain.Money.Round(debit);
        credit = Domain.Money.Round(credit);
        party.Balance = Domain.Money.Round(party.Balance + SignedBalanceChange(party.Type, debit, credit));
        db.PartyTransactions.Add(new PartyTransaction
        {
            Date = date, PartyId = party.Id, Type = type, Debit = debit, Credit = credit,
            RefId = refId, RefNo = refNo, Description = description, UserId = userId
        });
    }

    public static decimal SignedBalanceChange(PartyType type, decimal debit, decimal credit) =>
        type == PartyType.Customer ? debit - credit : credit - debit;

    public static string NextNumber(PosDbContext db, string prefix)
    {
        var seq = db.DocumentSequences.Find(prefix);
        if (seq == null)
        {
            seq = new DocumentSequence { Prefix = prefix, NextNumber = 1 };
            db.DocumentSequences.Add(seq);
        }
        var number = seq.NextNumber;
        seq.NextNumber++;
        return $"{prefix}-{number:000000}";
    }

    public static int? OpenShiftId(PosDbContext db) =>
        db.Shifts.Where(s => s.Status == ShiftStatus.Open).Select(s => (int?)s.Id).FirstOrDefault();

    /// <summary>The open shift with the name of the user it belongs to, or null.</summary>
    public static (int Id, int UserId, string UserName)? OpenShiftOwner(PosDbContext db)
    {
        var x = db.Shifts.Where(s => s.Status == ShiftStatus.Open)
            .Select(s => new { s.Id, s.UserId, Name = s.User != null ? s.User.FullName : "" }).FirstOrDefault();
        return x == null ? null : (x.Id, x.UserId, x.Name);
    }

    public static PaymentAccount CashAccount(PosDbContext db) =>
        db.Accounts.FirstOrDefault(a => a.IsSystem) ?? throw new BusinessException("Cash account is missing.");

    public static PaymentAccount ActiveAccount(PosDbContext db, int id)
    {
        var acc = db.Accounts.Find(id) ?? throw new BusinessException("Payment account not found.");
        if (!acc.IsActive) throw new BusinessException($"Account \"{acc.Name}\" is inactive.");
        return acc;
    }

    public static void Audit(PosDbContext db, int? userId, string action, string? details, DateTime date) =>
        db.AuditLogs.Add(new AuditLog { Date = date, UserId = userId, Action = action, Details = details });

    /// <summary>
    /// Multiplier from the unit an old document line was made in (<paramref name="lineUnit"/>) to the item's current unit.
    /// Follows the chain of unit changes made after the document; 1 if the unit has not changed.
    /// </summary>
    public static decimal UnitFactorSince(PosDbContext db, int itemId, DateTime since, string? lineUnit)
    {
        var changes = db.ItemUnitChanges.Where(c => c.ItemId == itemId && c.Date >= since).OrderBy(c => c.Id).ToList();
        decimal f = 1;
        if (string.IsNullOrEmpty(lineUnit))
        {
            // Older lines without a unit: every change strictly after the document applies.
            foreach (var c in changes.Where(c => c.Date > since)) f *= c.Factor;
            return f;
        }
        var unit = lineUnit;
        foreach (var c in changes)
        {
            if (!string.Equals(c.FromUnit, unit, StringComparison.OrdinalIgnoreCase)) continue;
            f *= c.Factor;
            unit = c.ToUnit;
        }
        return f;
    }

    public static void ValidateQty(Item item, Unit? unit, decimal qty)
    {
        if (qty <= 0) throw new BusinessException($"Quantity for \"{item.Name}\" must be greater than zero.");
        if (Domain.Money.RoundQty(qty) != qty)
            throw new BusinessException($"Quantity for \"{item.Name}\" can have at most 3 decimal places.");
        if (unit != null && !unit.AllowDecimal && qty != decimal.Truncate(qty))
            throw new BusinessException($"\"{item.Name}\" is sold in {unit.Name}; quantity must be a whole number.");
    }

    public static T InTransaction<T>(PosDbContext db, Func<T> work)
    {
        using var tx = db.Database.BeginTransaction();
        var result = work();
        db.SaveChanges();
        tx.Commit();
        return result;
    }

    public static void InTransaction(PosDbContext db, Action work) => InTransaction(db, () => { work(); return 0; });

    public static Dictionary<int, Item> LoadItems(PosDbContext db, IEnumerable<int> ids)
    {
        var list = ids.Distinct().ToList();
        return db.Items.Include(i => i.Unit).Where(i => list.Contains(i.Id)).ToDictionary(i => i.Id);
    }
}

public static class LedgerMath
{
    /// <summary>Balance change for a party entry: customers owe (debit − credit), suppliers are owed (credit − debit).</summary>
    public static decimal Signed(PartyType type, decimal debit, decimal credit) => Ledger.SignedBalanceChange(type, debit, credit);
}
