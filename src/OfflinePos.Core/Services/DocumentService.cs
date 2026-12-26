using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

public enum DocKind
{
    None,
    Sale,
    SaleReturn,
    Purchase,
    PurchaseReturn,
    Voucher,
    Adjustment
}

/// <summary>What a document number (INV-000012, RCV-000003 …) points to.</summary>
public sealed record DocTarget(DocKind Kind, int Id, string Number);

/// <summary>A money slip: payment received, payment made, expense, deposit, withdrawal, income or transfer.</summary>
public sealed class Voucher
{
    public string Number { get; init; } = "";
    public DateTime Date { get; init; }
    /// <summary>Printed heading, e.g. "PAYMENT RECEIPT".</summary>
    public string Title { get; init; } = "";
    /// <summary>True when money came into the shop.</summary>
    public bool MoneyIn { get; init; }
    public decimal Amount { get; init; }
    /// <summary>How it was paid: the cash / bank / wallet account.</summary>
    public string AccountName { get; init; } = "";
    public AccountType AccountType { get; init; }
    /// <summary>Transfers only: the account the money went to.</summary>
    public string? ToAccountName { get; init; }
    public string? PartyName { get; init; }
    public string? PartyPhone { get; init; }
    public PartyType? PartyType { get; init; }
    public string? Category { get; init; }
    public string? Note { get; init; }
    public string? UserName { get; init; }
    /// <summary>Customer / supplier balance just before and just after this payment.</summary>
    public decimal? BalanceBefore { get; init; }
    public decimal? BalanceAfter { get; init; }
}

/// <summary>Finds any document by its number, and builds money slips for printing.</summary>
public sealed class DocumentService
{
    private readonly Database _db;

    public DocumentService(Database db) => _db = db;

    private static readonly string[] VoucherPrefixes = { "RCV", "PAY", "EXP", "DEP", "WDL", "INC", "TRF" };

    public static string Prefix(string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return "";
        var i = number.IndexOf('-');
        return i <= 0 ? "" : number[..i].Trim().ToUpperInvariant();
    }

    /// <summary>True when the number belongs to a document that can be opened (used to show the View button).</summary>
    public static bool IsOpenable(string? number) =>
        Prefix(number) is "INV" or "SR" or "PUR" or "PR" || VoucherPrefixes.Contains(Prefix(number));

    public DocTarget? Find(string? number)
    {
        if (!IsOpenable(number)) return null;
        var no = number!.Trim().ToUpperInvariant();
        using var db = _db.Create();
        switch (Prefix(no))
        {
            case "INV":
                var sale = db.Sales.AsNoTracking().Where(s => s.InvoiceNo == no).Select(s => (int?)s.Id).FirstOrDefault();
                return sale == null ? null : new DocTarget(DocKind.Sale, sale.Value, no);
            case "SR":
                var ret = db.SaleReturns.AsNoTracking().Where(s => s.ReturnNo == no).Select(s => (int?)s.Id).FirstOrDefault();
                return ret == null ? null : new DocTarget(DocKind.SaleReturn, ret.Value, no);
            case "PUR":
                var pur = db.Purchases.AsNoTracking().Where(s => s.PurchaseNo == no).Select(s => (int?)s.Id).FirstOrDefault();
                return pur == null ? null : new DocTarget(DocKind.Purchase, pur.Value, no);
            case "PR":
                var pr = db.PurchaseReturns.AsNoTracking().Where(s => s.ReturnNo == no).Select(s => (int?)s.Id).FirstOrDefault();
                return pr == null ? null : new DocTarget(DocKind.PurchaseReturn, pr.Value, no);
            default:
                return db.MoneyTransactions.AsNoTracking().Any(t => t.RefNo == no) ? new DocTarget(DocKind.Voucher, 0, no) : null;
        }
    }

    public Voucher GetVoucher(string number)
    {
        var no = number.Trim().ToUpperInvariant();
        using var db = _db.Create();
        var money = db.MoneyTransactions.AsNoTracking().Include(t => t.Account).Include(t => t.Party)
            .Where(t => t.RefNo == no).OrderBy(t => t.Id).ToList();
        if (money.Count == 0) throw new BusinessException($"{no} was not found.");
        var first = money[0];
        var user = db.Users.AsNoTracking().Where(u => u.Id == first.UserId).Select(u => u.FullName).FirstOrDefault();

        if (Prefix(no) == "TRF")
        {
            var outTxn = money.FirstOrDefault(t => t.Type == MoneyTxnType.TransferOut) ?? first;
            var inTxn = money.FirstOrDefault(t => t.Type == MoneyTxnType.TransferIn);
            return new Voucher
            {
                Number = no, Date = first.Date, Title = "TRANSFER VOUCHER", MoneyIn = false, Amount = outTxn.AmountOut + outTxn.AmountIn,
                AccountName = outTxn.Account?.Name ?? "", AccountType = outTxn.Account?.Type ?? AccountType.Cash,
                ToAccountName = inTxn?.Account?.Name, Note = outTxn.Description, UserName = user
            };
        }

        var txn = first;
        bool moneyIn = txn.AmountIn > 0;
        string title = txn.Type switch
        {
            MoneyTxnType.CustomerReceipt => "PAYMENT RECEIPT",
            MoneyTxnType.CustomerAdvance => "CASH GIVEN VOUCHER",
            MoneyTxnType.SupplierPayment => "PAYMENT VOUCHER",
            MoneyTxnType.Expense => "EXPENSE VOUCHER",
            MoneyTxnType.OwnerDeposit => "OWNER DEPOSIT",
            MoneyTxnType.OwnerWithdrawal => "OWNER WITHDRAWAL",
            MoneyTxnType.OtherIncome => "OTHER INCOME",
            _ => moneyIn ? "MONEY RECEIVED" : "MONEY PAID"
        };

        string? note = txn.Description, category = null;
        decimal? before = null, after = null;
        Party? party = txn.Party;
        if (party != null)
        {
            var ptxn = db.PartyTransactions.AsNoTracking().Where(t => t.PartyId == party.Id && t.RefNo == no).OrderBy(t => t.Id).FirstOrDefault();
            if (ptxn != null)
            {
                note = ptxn.Description;
                var upTo = db.PartyTransactions.AsNoTracking().Where(t => t.PartyId == party.Id && t.Id <= ptxn.Id)
                    .Select(t => new { t.Debit, t.Credit }).ToList();
                after = upTo.Sum(t => LedgerMath.Signed(party.Type, t.Debit, t.Credit));
                before = after - LedgerMath.Signed(party.Type, ptxn.Debit, ptxn.Credit);
            }
        }
        if (txn.Type == MoneyTxnType.Expense)
        {
            var exp = db.Expenses.AsNoTracking().Include(e => e.Category).FirstOrDefault(e => e.ExpenseNo == no);
            category = exp?.Category?.Name;
            note = exp?.Description ?? note;
        }

        return new Voucher
        {
            Number = no, Date = txn.Date, Title = title, MoneyIn = moneyIn, Amount = txn.AmountIn + txn.AmountOut,
            AccountName = txn.Account?.Name ?? "", AccountType = txn.Account?.Type ?? AccountType.Cash,
            PartyName = party?.Name, PartyPhone = party?.Phone, PartyType = party?.Type,
            Category = category, Note = string.IsNullOrWhiteSpace(note) ? null : note, UserName = user,
            BalanceBefore = before, BalanceAfter = after
        };
    }
}
