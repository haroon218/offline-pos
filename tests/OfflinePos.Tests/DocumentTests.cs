using System.Text;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

/// <summary>Every document number opens its document; payment slips show how it was paid and the balance after it.</summary>
public class DocumentTests
{
    [Fact]
    public void Every_document_number_in_the_books_can_be_found()
    {
        using var s = new TestShop();
        var docs = new DocumentService(s.Db);
        var item = s.NewItem("Clutch plate", 4000, openingQty: 10, cost: 2800);
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Lahore Spares" });
        var customer = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Bashir Tractors", CreditLimit = 50000 });

        s.HandShiftTo(s.Admin);
        var sale = s.Sales.CompleteSale(s.Admin, new SaleRequest { CustomerId = customer.Id, Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 2 } } }).Sale;
        var line = s.Sales.GetSale(sale.Id)!.Lines.Single();
        var ret = s.Sales.ReturnSale(s.Admin, new SaleReturnRequest { SaleId = sale.Id, Lines = { new SaleReturnLineRequest { SaleLineId = line.Id, ItemId = item.Id, Qty = 1 } }, RefundAmount = 0 });
        var pur = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest { SupplierId = supplier.Id, Lines = { new PurchaseLineRequest { ItemId = item.Id, Qty = 5, UnitCost = 2800 } } });
        var rcv = s.Parties.ReceiveFromCustomer(s.Admin, customer.Id, s.BankId, 1500, "TXN 7781");
        var pay = s.Parties.PaySupplier(s.Admin, supplier.Id, s.CashId, 2000, null);
        s.Accounts.RecordOther(s.Admin, s.CashId, MoneyTxnType.OwnerDeposit, 10000, null);
        var exp = s.Expenses.AddExpense(s.Admin, s.Expenses.GetCategories().First().Id, s.CashId, 300, "Tea");

        Assert.Equal(DocKind.Sale, docs.Find(sale.InvoiceNo)!.Kind);
        Assert.Equal(sale.Id, docs.Find(sale.InvoiceNo.ToLowerInvariant())!.Id);
        Assert.Equal(DocKind.SaleReturn, docs.Find(ret.ReturnNo)!.Kind);
        Assert.Equal(DocKind.Purchase, docs.Find(pur.PurchaseNo)!.Kind);
        Assert.Equal(DocKind.Voucher, docs.Find(rcv.RefNo)!.Kind);
        Assert.Equal(DocKind.Voucher, docs.Find(pay.RefNo)!.Kind);
        Assert.Equal(DocKind.Voucher, docs.Find(exp.ExpenseNo)!.Kind);
        Assert.Null(docs.Find("INV-999999"));
        Assert.Null(docs.Find("Opening balance"));
        Assert.False(DocumentService.IsOpenable("OPENING"));

        // Every reference in the customer statement and the cash book points at something that opens.
        var refs = new[] { ReportKindRefs(s, Core.Reports.ReportKind.PartyLedger, party: customer.Id), ReportKindRefs(s, Core.Reports.ReportKind.AccountBook, account: s.CashId) }
            .SelectMany(x => x).Where(DocumentService.IsOpenable).ToList();
        Assert.NotEmpty(refs);
        Assert.All(refs, r => Assert.NotNull(docs.Find(r)));
    }

    private static IEnumerable<string> ReportKindRefs(TestShop s, Core.Reports.ReportKind kind, int? party = null, int? account = null) =>
        s.Reports.Run(s.Admin, new Core.Reports.ReportParameters { Kind = kind, From = s.Clock.Now.Date, To = s.Clock.Now.Date, PartyId = party, AccountId = account })
            .Sections.SelectMany(x => x.Rows).SelectMany(r => r).OfType<string>();

    [Fact]
    public void Payment_receipt_shows_method_note_and_balance_before_and_after()
    {
        using var s = new TestShop();
        var docs = new DocumentService(s.Db);
        var item = s.NewItem("Fuel pump", 9000, openingQty: 5, cost: 6500);
        var customer = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Haji Rafiq", Phone = "0300-1112223", CreditLimit = 100000 }, 2000);
        s.HandShiftTo(s.Admin);
        s.Sales.CompleteSale(s.Admin, new SaleRequest { CustomerId = customer.Id, Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 1 } } }); // 9,000 on credit → owes 11,000

        var first = s.Parties.ReceiveFromCustomer(s.Admin, customer.Id, s.BankId, 5000, "Meezan slip 4471");
        var second = s.Parties.ReceiveFromCustomer(s.Admin, customer.Id, s.CashId, 1000, null);

        var v1 = docs.GetVoucher(first.RefNo!);
        Assert.Equal("PAYMENT RECEIPT", v1.Title);
        Assert.True(v1.MoneyIn);
        Assert.Equal(5000, v1.Amount);
        Assert.Equal(AccountType.Bank, v1.AccountType);
        Assert.Equal("Haji Rafiq", v1.PartyName);
        Assert.Equal("0300-1112223", v1.PartyPhone);
        Assert.Equal("Meezan slip 4471", v1.Note);
        Assert.Equal(11000, v1.BalanceBefore);
        Assert.Equal(6000, v1.BalanceAfter);

        // A later slip continues from the first one, and reprinting the first later still shows its own balances.
        var v2 = docs.GetVoucher(second.RefNo!);
        Assert.Equal(AccountType.Cash, v2.AccountType);
        Assert.Equal(6000, v2.BalanceBefore);
        Assert.Equal(5000, v2.BalanceAfter);
        Assert.Equal(6000, docs.GetVoucher(first.RefNo!).BalanceAfter);
        Assert.Equal(5000, s.Parties.GetParty(customer.Id)!.Balance);
    }

    [Fact]
    public void Supplier_payment_expense_and_transfer_slips()
    {
        using var s = new TestShop();
        var docs = new DocumentService(s.Db);
        var item = s.NewItem("Oil seal", 400);
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Faisalabad Traders" });
        s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest { SupplierId = supplier.Id, Lines = { new PurchaseLineRequest { ItemId = item.Id, Qty = 100, UnitCost = 250 } } }); // owe 25,000
        s.Accounts.RecordOther(s.Admin, s.CashId, MoneyTxnType.OwnerDeposit, 50000, null);

        var pay = docs.GetVoucher(s.Parties.PaySupplier(s.Admin, supplier.Id, s.CashId, 10000, null).RefNo!);
        Assert.Equal("PAYMENT VOUCHER", pay.Title);
        Assert.False(pay.MoneyIn);
        Assert.Equal(25000, pay.BalanceBefore);
        Assert.Equal(15000, pay.BalanceAfter);
        Assert.Equal("Payment made", pay.Note);

        var cat = s.Expenses.GetCategories().First();
        var exp = docs.GetVoucher(s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 750, "Electricity bill").ExpenseNo);
        Assert.Equal("EXPENSE VOUCHER", exp.Title);
        Assert.Equal(cat.Name, exp.Category);
        Assert.Equal("Electricity bill", exp.Note);
        Assert.Null(exp.BalanceAfter);

        s.Accounts.Transfer(s.Admin, s.CashId, s.BankId, 5000, null);
        var trf = s.Reports.Run(s.Admin, new Core.Reports.ReportParameters { Kind = Core.Reports.ReportKind.AccountBook, AccountId = s.BankId, From = s.Clock.Now.Date, To = s.Clock.Now.Date })
            .Sections.SelectMany(x => x.Rows).SelectMany(r => r).OfType<string>().First(x => x.StartsWith("TRF-"));
        var tv = docs.GetVoucher(trf);
        Assert.Equal("TRANSFER VOUCHER", tv.Title);
        Assert.Equal(5000, tv.Amount);
        Assert.Equal("Bank / Card", tv.ToAccountName);
        Assert.Throws<BusinessException>(() => docs.GetVoucher("RCV-999999"));
    }

    [Fact]
    public void Pdf_file_is_well_formed()
    {
        // Two pages: a 2x2 red picture on A4 and a 3x1 picture on an 80 mm roll.
        var pages = new[]
        {
            new PdfPage(2, 2, Enumerable.Repeat(new byte[] { 255, 0, 0 }, 4).SelectMany(b => b).ToArray(), 210, 297),
            new PdfPage(3, 1, new byte[9], 80, 120.5),
        };
        using var ms = new MemoryStream();
        PdfWriter.Write(ms, pages, "Invoice INV-000001 — قیمت");
        var bytes = ms.ToArray();
        var text = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.Contains("/Count 2", text);
        Assert.Contains("/MediaBox [0 0 595.28 841.89]", text); // A4 in points
        Assert.Contains("/MediaBox [0 0 226.77 341.57]", text);  // 80 mm roll
        Assert.Contains("/Title <FEFF", text);                   // non-ASCII title as UTF-16

        // The cross-reference table points at each object exactly.
        var xrefAt = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        Assert.StartsWith("xref", text[xrefAt..]);
        var entries = text[xrefAt..].Split('\n').Skip(3).TakeWhile(l => l.EndsWith(" n ")).ToList();
        Assert.Equal(9, entries.Count); // catalog, pages, info + 3 per page
        for (int i = 0; i < entries.Count; i++)
            Assert.StartsWith($"{i + 1} 0 obj", text[int.Parse(entries[i][..10])..]);

        Assert.Throws<ArgumentException>(() => PdfWriter.Write(new MemoryStream(), new[] { new PdfPage(2, 2, new byte[5], 10, 10) }, "x"));
        Assert.Throws<BusinessException>(() => PdfWriter.Write(new MemoryStream(), Array.Empty<PdfPage>(), "x"));
    }
}
