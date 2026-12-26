using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

public sealed class PartyService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public PartyService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public List<Party> GetParties(PartyType type, string? search = null, bool includeInactive = false)
    {
        using var db = _db.Create();
        var q = db.Parties.AsNoTracking().Where(p => p.Type == type);
        if (!includeInactive) q = q.Where(p => p.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = $"%{search.Trim()}%";
            q = q.Where(p => EF.Functions.Like(p.Name, t) || (p.Phone != null && EF.Functions.Like(p.Phone, t)));
        }
        return q.OrderBy(p => p.Name).ToList();
    }

    public Party? GetParty(int id)
    {
        using var db = _db.Create();
        return db.Parties.AsNoTracking().FirstOrDefault(p => p.Id == id);
    }

    /// <param name="openingBalance">For new parties only. Customers: amount they owe. Suppliers: amount owed to them.</param>
    public Party SaveParty(Actor actor, Party input, decimal openingBalance = 0)
    {
        if (input.Type == PartyType.Supplier) actor.Demand(Permission.ManageParties);
        else actor.Demand(Permission.Pos);
        var name = input.Name.Trim();
        if (name.Length == 0) throw new BusinessException("Name is required.");
        if (input.CreditLimit < 0) throw new BusinessException("Credit limit cannot be negative.");
        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            Party party;
            if (input.Id == 0)
            {
                party = new Party { Type = input.Type, CreatedAt = now };
                db.Parties.Add(party);
            }
            else
            {
                if (input.Type == PartyType.Customer && !actor.Can(Permission.ManageParties))
                    throw new BusinessException("You do not have permission to edit customers.");
                party = db.Parties.Find(input.Id) ?? throw new BusinessException("Not found.");
            }
            party.Name = name;
            party.Phone = input.Phone?.Trim();
            party.Address = input.Address?.Trim();
            party.CreditLimit = Money.Round(input.CreditLimit);
            party.IsActive = input.IsActive;
            db.SaveChanges();

            if (input.Id == 0 && openingBalance != 0)
            {
                actor.Demand(Permission.ManageParties);
                var amt = Math.Abs(Money.Round(openingBalance));
                bool increases = openingBalance > 0;
                // Customer owes us → debit. Supplier we owe → credit.
                decimal debit = (party.Type == PartyType.Customer) == increases ? amt : 0;
                decimal credit = debit == 0 ? amt : 0;
                Ledger.PartyEntry(db, party, debit, credit, PartyTxnType.OpeningBalance, now, actor.UserId, null, "OPENING", "Opening balance");
            }
            return party;
        });
    }

    /// <summary>Customer pays money towards their balance.</summary>
    public PartyTransaction ReceiveFromCustomer(Actor actor, int customerId, int accountId, decimal amount, string? note)
    {
        actor.Demand(Permission.ReceiveCustomerPayment);
        return Settle(actor, customerId, PartyType.Customer, accountId, amount, note);
    }

    /// <summary>Shop pays money to a supplier.</summary>
    public PartyTransaction PaySupplier(Actor actor, int supplierId, int accountId, decimal amount, string? note)
    {
        actor.Demand(Permission.ManageParties);
        return Settle(actor, supplierId, PartyType.Supplier, accountId, amount, note);
    }

    /// <summary>
    /// Cash given to a customer without goods (a loan or advance). It is not an expense: the customer owes it,
    /// and pays it back through "Receive payment".
    /// </summary>
    public PartyTransaction GiveCashToCustomer(Actor actor, int customerId, int accountId, decimal amount, string? note)
    {
        actor.Demand(Permission.ManageParties);
        amount = Money.Round(amount);
        if (amount <= 0) throw new BusinessException("Amount must be greater than zero.");
        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var customer = db.Parties.Find(customerId);
            if (customer == null || customer.Type != PartyType.Customer) throw new BusinessException("Customer not found.");
            if (!customer.IsActive) throw new BusinessException("This customer is inactive.");
            if (customer.CreditLimit > 0 && customer.Balance + amount > customer.CreditLimit)
                throw new BusinessException($"Credit limit exceeded for {customer.Name}. Limit: {customer.CreditLimit:N2}, current balance: {customer.Balance:N2}.");
            var account = Ledger.ActiveAccount(db, accountId);
            if (amount > account.Balance)
                throw new BusinessException($"{account.Name} has only {account.Balance:N2}.");
            var refNo = Ledger.NextNumber(db, "ADV");
            Ledger.MoneyEntry(db, account, 0, amount, MoneyTxnType.CustomerAdvance, now, actor.UserId, null, refNo, customer.Id, $"Cash given to {customer.Name}", Ledger.OpenShiftId(db));
            Ledger.PartyEntry(db, customer, amount, 0, PartyTxnType.CashGiven, now, actor.UserId, null, refNo, string.IsNullOrWhiteSpace(note) ? "Cash given" : note.Trim());
            db.SaveChanges();
            return db.PartyTransactions.Local.Last();
        });
    }

    private PartyTransaction Settle(Actor actor, int partyId, PartyType type, int accountId, decimal amount, string? note)
    {
        amount = Money.Round(amount);
        if (amount <= 0) throw new BusinessException("Amount must be greater than zero.");
        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var party = db.Parties.Find(partyId);
            if (party == null || party.Type != type) throw new BusinessException("Not found.");
            var account = Ledger.ActiveAccount(db, accountId);
            var refNo = Ledger.NextNumber(db, type == PartyType.Customer ? "RCV" : "PAY");
            var shiftId = Ledger.OpenShiftId(db);
            if (type == PartyType.Customer)
            {
                Ledger.MoneyEntry(db, account, amount, 0, MoneyTxnType.CustomerReceipt, now, actor.UserId, null, refNo, party.Id, $"Received from {party.Name}", shiftId);
                Ledger.PartyEntry(db, party, 0, amount, PartyTxnType.Receipt, now, actor.UserId, null, refNo, string.IsNullOrWhiteSpace(note) ? "Payment received" : note.Trim());
            }
            else
            {
                Ledger.MoneyEntry(db, account, 0, amount, MoneyTxnType.SupplierPayment, now, actor.UserId, null, refNo, party.Id, $"Paid to {party.Name}", shiftId);
                Ledger.PartyEntry(db, party, amount, 0, PartyTxnType.Payment, now, actor.UserId, null, refNo, string.IsNullOrWhiteSpace(note) ? "Payment made" : note.Trim());
            }
            db.SaveChanges();
            return db.PartyTransactions.Local.Last();
        });
    }
}

public sealed class AccountService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public AccountService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public List<PaymentAccount> GetAccounts(bool includeInactive = false)
    {
        using var db = _db.Create();
        return db.Accounts.AsNoTracking().Where(a => includeInactive || a.IsActive)
            .OrderByDescending(a => a.IsSystem).ThenBy(a => a.Name).ToList();
    }

    public PaymentAccount SaveAccount(Actor actor, PaymentAccount input, decimal openingBalance = 0)
    {
        actor.Demand(Permission.ManageAccounts);
        var name = input.Name.Trim();
        if (name.Length == 0) throw new BusinessException("Account name is required.");
        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            if (db.Accounts.Any(a => a.Name == name && a.Id != input.Id)) throw new BusinessException("An account with this name already exists.");
            PaymentAccount acc;
            if (input.Id == 0)
            {
                acc = new PaymentAccount { Type = input.Type == AccountType.Cash ? AccountType.Bank : input.Type };
                db.Accounts.Add(acc);
            }
            else
            {
                acc = db.Accounts.Find(input.Id) ?? throw new BusinessException("Account not found.");
                if (acc.IsSystem && !input.IsActive) throw new BusinessException("The main cash account cannot be deactivated.");
                if (!acc.IsSystem) acc.Type = input.Type == AccountType.Cash ? AccountType.Bank : input.Type;
            }
            acc.Name = name;
            acc.IsActive = input.IsActive;
            db.SaveChanges();
            if (input.Id == 0 && openingBalance != 0)
            {
                if (openingBalance < 0) throw new BusinessException("Opening balance cannot be negative.");
                Ledger.MoneyEntry(db, acc, openingBalance, 0, MoneyTxnType.OpeningBalance, now, actor.UserId, null, "OPENING", null, "Opening balance", null);
            }
            return acc;
        });
    }

    public void Transfer(Actor actor, int fromId, int toId, decimal amount, string? note)
    {
        actor.Demand(Permission.ManageAccounts);
        amount = Money.Round(amount);
        if (amount <= 0) throw new BusinessException("Amount must be greater than zero.");
        if (fromId == toId) throw new BusinessException("Choose two different accounts.");
        using var db = _db.Create();
        Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var from = Ledger.ActiveAccount(db, fromId);
            var to = Ledger.ActiveAccount(db, toId);
            if (from.Balance < amount) throw new BusinessException($"Not enough balance in {from.Name}. Available: {from.Balance:N2}.");
            var refNo = Ledger.NextNumber(db, "TRF");
            var shiftId = Ledger.OpenShiftId(db);
            var desc = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            Ledger.MoneyEntry(db, from, 0, amount, MoneyTxnType.TransferOut, now, actor.UserId, null, refNo, null, desc ?? $"Transfer to {to.Name}", shiftId);
            Ledger.MoneyEntry(db, to, amount, 0, MoneyTxnType.TransferIn, now, actor.UserId, null, refNo, null, desc ?? $"Transfer from {from.Name}", shiftId);
        });
    }

    /// <summary>Owner deposit, owner withdrawal or other income.</summary>
    public void RecordOther(Actor actor, int accountId, MoneyTxnType type, decimal amount, string? note)
    {
        actor.Demand(Permission.ManageAccounts);
        if (type is not (MoneyTxnType.OwnerDeposit or MoneyTxnType.OwnerWithdrawal or MoneyTxnType.OtherIncome))
            throw new BusinessException("Unsupported transaction type.");
        amount = Money.Round(amount);
        if (amount <= 0) throw new BusinessException("Amount must be greater than zero.");
        using var db = _db.Create();
        Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var acc = Ledger.ActiveAccount(db, accountId);
            if (type == MoneyTxnType.OwnerWithdrawal && acc.Balance < amount)
                throw new BusinessException($"Not enough balance in {acc.Name}. Available: {acc.Balance:N2}.");
            var prefix = type switch { MoneyTxnType.OwnerDeposit => "DEP", MoneyTxnType.OwnerWithdrawal => "WDL", _ => "INC" };
            var refNo = Ledger.NextNumber(db, prefix);
            var desc = string.IsNullOrWhiteSpace(note) ? type switch
            {
                MoneyTxnType.OwnerDeposit => "Owner deposit",
                MoneyTxnType.OwnerWithdrawal => "Owner withdrawal",
                _ => "Other income"
            } : note.Trim();
            bool isIn = type != MoneyTxnType.OwnerWithdrawal;
            Ledger.MoneyEntry(db, acc, isIn ? amount : 0, isIn ? 0 : amount, type, now, actor.UserId, null, refNo, null, desc, Ledger.OpenShiftId(db));
        });
    }
}

public sealed class ExpenseService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public ExpenseService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public List<ExpenseCategory> GetCategories(bool includeInactive = false)
    {
        using var db = _db.Create();
        return db.ExpenseCategories.AsNoTracking().Where(c => includeInactive || c.IsActive).OrderBy(c => c.Name).ToList();
    }

    public ExpenseCategory SaveCategory(Actor actor, ExpenseCategory input)
    {
        actor.Demand(Permission.ManageExpenses);
        var name = input.Name.Trim();
        if (name.Length == 0) throw new BusinessException("Name is required.");
        using var db = _db.Create();
        if (db.ExpenseCategories.Any(c => c.Name == name && c.Id != input.Id)) throw new BusinessException("This category already exists.");
        var cat = input.Id == 0 ? db.ExpenseCategories.Add(new ExpenseCategory()).Entity
            : db.ExpenseCategories.Find(input.Id) ?? throw new BusinessException("Not found.");
        cat.Name = name;
        cat.IsActive = input.IsActive;
        db.SaveChanges();
        return cat;
    }

    public Expense AddExpense(Actor actor, int categoryId, int accountId, decimal amount, string? description)
    {
        actor.Demand(Permission.AddExpense);
        amount = Money.Round(amount);
        if (amount <= 0) throw new BusinessException("Amount must be greater than zero.");
        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var cat = db.ExpenseCategories.Find(categoryId) ?? throw new BusinessException("Select an expense category.");
            var acc = Ledger.ActiveAccount(db, accountId);
            // A cashier pays expenses only from the cash drawer (bank and wallet accounts are the manager's).
            if (!actor.Can(Permission.ManageAccounts) && acc.Id != Ledger.CashAccount(db).Id)
                throw new BusinessException("A cashier can pay expenses from the cash drawer only.");
            var shiftId = Ledger.OpenShiftId(db);
            var e = new Expense
            {
                ExpenseNo = Ledger.NextNumber(db, "EXP"), Date = now, CategoryId = cat.Id, AccountId = acc.Id,
                Amount = amount, Description = description?.Trim(), UserId = actor.UserId, ShiftId = shiftId
            };
            db.Expenses.Add(e);
            db.SaveChanges();
            Ledger.MoneyEntry(db, acc, 0, amount, MoneyTxnType.Expense, now, actor.UserId, e.Id, e.ExpenseNo, null,
                string.IsNullOrWhiteSpace(e.Description) ? cat.Name : $"{cat.Name}: {e.Description}", shiftId);
            return e;
        });
    }

    /// <summary>Admin only, same day only. Removes the expense and its money entry.</summary>
    public void DeleteExpense(Actor actor, int expenseId)
    {
        actor.Demand(Permission.ManageSettings);
        using var db = _db.Create();
        Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var e = db.Expenses.Find(expenseId) ?? throw new BusinessException("Expense not found.");
            if (e.Date.Date != now.Date) throw new BusinessException("Only today's expenses can be deleted.");
            var txn = db.MoneyTransactions.FirstOrDefault(t => t.Type == MoneyTxnType.Expense && t.RefId == e.Id)
                      ?? throw new BusinessException("Expense ledger entry is missing.");
            var acc = db.Accounts.Find(txn.AccountId)!;
            acc.Balance = Money.Round(acc.Balance + txn.AmountOut - txn.AmountIn);
            db.MoneyTransactions.Remove(txn);
            db.Expenses.Remove(e);
            Ledger.Audit(db, actor.UserId, "ExpenseDeleted", $"{e.ExpenseNo} {e.Amount:N2} {e.Description}", now);
        });
    }

    /// <param name="userId">Only this user's expenses (a cashier sees only their own).</param>
    public List<Expense> GetExpenses(DateTime from, DateTime to, int? categoryId = null, int? userId = null)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var q = db.Expenses.AsNoTracking().Include(e => e.Category).Include(e => e.Account).Include(e => e.User)
            .Where(e => e.Date >= start && e.Date < end);
        if (categoryId != null) q = q.Where(e => e.CategoryId == categoryId);
        if (userId != null) q = q.Where(e => e.UserId == userId);
        return q.OrderByDescending(e => e.Id).ToList();
    }
}

public sealed class ShiftSummary
{
    public required Shift Shift { get; init; }
    public decimal CashSales { get; set; }
    public decimal CustomerReceipts { get; set; }
    public decimal OtherCashIn { get; set; }
    public decimal CashRefunds { get; set; }
    public decimal CashExpenses { get; set; }
    public decimal CashPurchasesAndPayments { get; set; }
    public decimal OtherCashOut { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal TotalSales { get; set; }
    public decimal CreditSales { get; set; }
    public decimal NonCashSales { get; set; }
    public int InvoiceCount { get; set; }
    public decimal Returns { get; set; }
}

/// <summary>What a difference between the counted drawer and the books means when a shift is opened.</summary>
public enum OpeningDifference
{
    /// <summary>Cash short or excess: shows in profit and loss.</summary>
    ShortExcess,
    /// <summary>The owner put money in or took it out between shifts: not profit.</summary>
    OwnerMoney
}

public sealed class ShiftService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public ShiftService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public Shift? GetOpenShift()
    {
        using var db = _db.Create();
        return db.Shifts.AsNoTracking().Include(s => s.User).FirstOrDefault(s => s.Status == ShiftStatus.Open);
    }

    public decimal SystemCash()
    {
        using var db = _db.Create();
        return Ledger.CashAccount(db).Balance;
    }

    /// <summary>
    /// False until the cash account has any entry. The first count of the drawer is then the shop's opening cash,
    /// not a short or excess.
    /// </summary>
    public bool CashHasHistory()
    {
        using var db = _db.Create();
        var cashId = Ledger.CashAccount(db).Id;
        return db.MoneyTransactions.Any(t => t.AccountId == cashId);
    }

    public Shift Open(Actor actor, decimal countedCash, string? notes, OpeningDifference difference = OpeningDifference.ShortExcess)
    {
        actor.Demand(Permission.Pos);
        countedCash = Money.Round(countedCash);
        if (countedCash < 0) throw new BusinessException("Cash cannot be negative.");
        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            if (db.Shifts.Any(s => s.Status == ShiftStatus.Open)) throw new BusinessException("A shift is already open.");
            var cash = Ledger.CashAccount(db);
            var diff = countedCash - cash.Balance;
            if (diff != 0)
            {
                // Bring the system cash in line with the drawer before the shift starts.
                if (!db.MoneyTransactions.Any(t => t.AccountId == cash.Id))
                    // Very first count: this is the money the shop starts with, not a profit.
                    Ledger.MoneyEntry(db, cash, diff, 0, MoneyTxnType.OpeningBalance, now, actor.UserId,
                        null, "SHIFT-OPEN", null, "Opening cash in drawer", null);
                else if (difference == OpeningDifference.OwnerMoney)
                    Ledger.MoneyEntry(db, cash, diff > 0 ? diff : 0, diff < 0 ? -diff : 0,
                        diff > 0 ? MoneyTxnType.OwnerDeposit : MoneyTxnType.OwnerWithdrawal, now, actor.UserId,
                        null, "SHIFT-OPEN", null, diff > 0 ? "Owner put cash in the drawer" : "Owner took cash from the drawer", null);
                else
                    Ledger.MoneyEntry(db, cash, diff > 0 ? diff : 0, diff < 0 ? -diff : 0, MoneyTxnType.CashShortExcess, now, actor.UserId,
                        null, "SHIFT-OPEN", null, diff > 0 ? "Cash excess at shift opening" : "Cash short at shift opening", null);
            }
            var shift = new Shift
            {
                UserId = actor.UserId, OpenedAt = now, OpeningCash = countedCash, Status = ShiftStatus.Open, Notes = notes?.Trim()
            };
            db.Shifts.Add(shift);
            Ledger.Audit(db, actor.UserId, "ShiftOpen", $"Opening cash {countedCash:N2} (system {cash.Balance - diff:N2})", now);
            return shift;
        });
    }

    public ShiftSummary GetSummary(int shiftId)
    {
        using var db = _db.Create();
        var shift = db.Shifts.AsNoTracking().Include(s => s.User).FirstOrDefault(s => s.Id == shiftId)
                    ?? throw new BusinessException("Shift not found.");
        var cashId = Ledger.CashAccount(db).Id;
        var txns = db.MoneyTransactions.AsNoTracking().Where(t => t.ShiftId == shiftId).ToList();
        var cash = txns.Where(t => t.AccountId == cashId).ToList();
        var sales = db.Sales.AsNoTracking().Where(s => s.ShiftId == shiftId).ToList();
        var returns = db.SaleReturns.AsNoTracking().Where(r => r.ShiftId == shiftId).ToList();

        decimal Sum(IEnumerable<MoneyTransaction> list, Func<MoneyTransaction, decimal> f) => list.Sum(f);
        var s = new ShiftSummary
        {
            Shift = shift,
            CashSales = Sum(cash.Where(t => t.Type == MoneyTxnType.Sale), t => t.AmountIn),
            CustomerReceipts = Sum(cash.Where(t => t.Type == MoneyTxnType.CustomerReceipt), t => t.AmountIn),
            CashRefunds = Sum(cash.Where(t => t.Type == MoneyTxnType.SaleReturn), t => t.AmountOut),
            CashExpenses = Sum(cash.Where(t => t.Type == MoneyTxnType.Expense), t => t.AmountOut),
            CashPurchasesAndPayments = Sum(cash.Where(t => t.Type is MoneyTxnType.Purchase or MoneyTxnType.SupplierPayment), t => t.AmountOut),
            TotalSales = sales.Sum(x => x.Total),
            CreditSales = sales.Sum(x => x.CreditAmount),
            InvoiceCount = sales.Count,
            Returns = returns.Sum(x => x.Total)
        };
        var known = new[] { MoneyTxnType.Sale, MoneyTxnType.CustomerReceipt, MoneyTxnType.SaleReturn, MoneyTxnType.Expense,
                            MoneyTxnType.Purchase, MoneyTxnType.SupplierPayment };
        if (shift.Status == ShiftStatus.Closed)
        {
            // The closing short/excess entry is not part of the expected amount.
            cash = cash.Where(t => !(t.Type == MoneyTxnType.CashShortExcess && t.RefNo == "SHIFT-CLOSE")).ToList();
        }
        s.OtherCashIn = Sum(cash.Where(t => !known.Contains(t.Type)), t => t.AmountIn);
        s.OtherCashOut = Sum(cash.Where(t => !known.Contains(t.Type)), t => t.AmountOut);
        s.ExpectedCash = shift.OpeningCash + Sum(cash, t => t.AmountIn) - Sum(cash, t => t.AmountOut);
        s.NonCashSales = Sum(txns.Where(t => t.Type == MoneyTxnType.Sale && t.AccountId != cashId), t => t.AmountIn);
        return s;
    }

    public Shift Close(Actor actor, decimal countedCash, string? notes) => Close(actor, countedCash, notes, false);

    /// <summary>
    /// Hand the drawer over: the cash is counted, the other user's shift is closed with that count
    /// and a new shift opens in the actor's name with the same cash. Any user who can sell may do this,
    /// so the next cashier is never stuck behind somebody else's shift.
    /// </summary>
    public Shift TakeOver(Actor actor, decimal countedCash, string? notes)
    {
        actor.Demand(Permission.Pos);
        var current = GetOpenShift() ?? throw new BusinessException("No shift is open. Open a new shift instead.");
        if (current.UserId == actor.UserId) throw new BusinessException("This shift is already yours.");
        var from = current.User?.FullName ?? "";
        Close(actor, countedCash, string.IsNullOrWhiteSpace(notes) ? $"Handed over to {actor.Name}" : $"Handed over to {actor.Name}: {notes.Trim()}", true);
        return Open(actor, countedCash, $"Taken over from {from}");
    }

    private Shift Close(Actor actor, decimal countedCash, string? notes, bool handover)
    {
        actor.Demand(Permission.Pos);
        countedCash = Money.Round(countedCash);
        if (countedCash < 0) throw new BusinessException("Cash cannot be negative.");
        using var db = _db.Create();
        var open = db.Shifts.AsNoTracking().FirstOrDefault(s => s.Status == ShiftStatus.Open)
                   ?? throw new BusinessException("No shift is open.");
        if (open.UserId != actor.UserId && !handover && !actor.Can(Permission.CloseAnyShift))
            throw new BusinessException("Only the cashier who opened this shift or a manager can close it. You can take it over instead.");
        var summary = GetSummary(open.Id);
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var shift = db.Shifts.Find(open.Id)!;
            var cash = Ledger.CashAccount(db);
            var diff = countedCash - summary.ExpectedCash;
            if (diff != 0)
                Ledger.MoneyEntry(db, cash, diff > 0 ? diff : 0, diff < 0 ? -diff : 0, MoneyTxnType.CashShortExcess, now, actor.UserId,
                    shift.Id, "SHIFT-CLOSE", null, diff > 0 ? "Cash excess at shift closing" : "Cash short at shift closing", shift.Id);
            shift.ExpectedCash = summary.ExpectedCash;
            shift.CountedCash = countedCash;
            shift.Difference = diff;
            shift.ClosedAt = now;
            shift.ClosedByUserId = actor.UserId;
            shift.Status = ShiftStatus.Closed;
            if (!string.IsNullOrWhiteSpace(notes)) shift.Notes = string.IsNullOrEmpty(shift.Notes) ? notes.Trim() : shift.Notes + " | " + notes.Trim();
            Ledger.Audit(db, actor.UserId, handover ? "ShiftHandover" : "ShiftClose", $"Shift #{shift.Id}: expected {summary.ExpectedCash:N2}, counted {countedCash:N2}, diff {diff:N2}", now);
            return shift;
        });
    }

    public List<Shift> GetShifts(DateTime from, DateTime to, int? userId = null)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        return db.Shifts.AsNoTracking().Include(s => s.User)
            .Where(s => s.OpenedAt >= start && s.OpenedAt < end && (userId == null || s.UserId == userId)).OrderByDescending(s => s.Id).ToList();
    }
}
