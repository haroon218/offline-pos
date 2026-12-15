using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

/// <summary>Slip / transaction numbers on card, bank and wallet payments.</summary>
public class PaymentReferenceTests
{
    [Fact]
    public void Card_slip_number_is_saved_with_the_sale_shown_in_the_bank_book_and_searchable()
    {
        using var s = new TestShop();
        var item = s.NewItem("Hydraulic filter", 1500, openingQty: 10, cost: 1000);

        var sale = s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 2 } },
            Payments =
            {
                new PaymentRequest { AccountId = s.CashId, Amount = 1000, Reference = "ignored for cash" },
                new PaymentRequest { AccountId = s.BankId, Amount = 2000, Reference = "  SLIP   004512 " },
            }
        }).Sale;

        var loaded = s.Sales.GetSale(sale.Id)!;
        Assert.Null(loaded.Payments.Single(p => p.AccountId == s.CashId).Reference);
        Assert.Equal("SLIP 004512", loaded.Payments.Single(p => p.AccountId == s.BankId).Reference);

        // Bank book line carries the reference; balances are untouched by it.
        Assert.Equal(2000, s.Balance(s.BankId));
        var book = s.Reports.Run(s.Admin, new ReportParameters { Kind = ReportKind.AccountBook, AccountId = s.BankId, From = s.Clock.Now.Date, To = s.Clock.Now.Date });
        Assert.Contains(book.Sections.SelectMany(x => x.Rows), r => r.Any(c => c?.ToString()?.Contains("Ref SLIP 004512") == true));

        // Find the invoice by its slip number.
        var found = s.Sales.Search(s.Clock.Now.Date, s.Clock.Now.Date, "004512");
        Assert.Equal(sale.Id, Assert.Single(found).Id);
    }

    [Fact]
    public void Blank_reference_is_fine_and_card_numbers_are_refused()
    {
        Assert.Null(SalesService.CleanReference(null));
        Assert.Null(SalesService.CleanReference("   "));
        Assert.Equal("TXN 88213", SalesService.CleanReference(" TXN  88213 "));
        Assert.Equal("012345678901", SalesService.CleanReference("012345678901")); // 12 digits: a JazzCash / bank ID is fine

        Assert.Throws<BusinessException>(() => SalesService.CleanReference("4111 1111 1111 1111"));
        Assert.Throws<BusinessException>(() => SalesService.CleanReference("5500-0000-0000-0004"));
        Assert.Throws<BusinessException>(() => SalesService.CleanReference(new string('A', 41)));
    }

    [Fact]
    public void A_refused_reference_saves_nothing()
    {
        using var s = new TestShop();
        var item = s.NewItem("Seal kit", 800, openingQty: 5, cost: 500);
        Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 1 } },
            Payments = { new PaymentRequest { AccountId = s.BankId, Amount = 800, Reference = "4111111111111111" } }
        }));
        Assert.Equal(5, s.Item(item.Id).StockQty);
        Assert.Equal(0, s.Balance(s.BankId));
        Assert.Empty(s.Sales.Search(s.Clock.Now.Date, s.Clock.Now.Date, null));
    }
}
