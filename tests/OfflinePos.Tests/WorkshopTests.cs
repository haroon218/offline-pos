using OfflinePos.Core.Common;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

public class WorkshopTests
{
    private static SaleRequest Bill(TestShop s, decimal service, decimal cash, params (int Item, decimal Qty)[] lines) => new()
    {
        Lines = lines.Select(l => new SaleLineRequest { ItemId = l.Item, Qty = l.Qty }).ToList(),
        ServiceCharge = service, ServiceNote = "Engine repair", WalkInName = "  Haji Sahib ",
        Payments = { new PaymentRequest { AccountId = s.CashId, Amount = cash } }
    };

    [Fact]
    public void Service_charges_are_billed_with_items_and_reported_as_service_revenue()
    {
        using var s = new TestShop();
        var item = s.NewItem("Gasket", 100, openingQty: 5, cost: 60);

        var sale = s.Sales.CompleteSale(s.Cashier, Bill(s, 500, 1000, (item.Id, 2))).Sale;

        Assert.Equal(700m, sale.Total);
        Assert.Equal(300m, sale.Change);
        var saved = s.Sales.GetSale(sale.Id)!;
        Assert.Equal("Haji Sahib", saved.BuyerName);
        Assert.Equal("Engine repair", saved.ServiceNote);
        var p = s.Reports.ComputeProfit(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(1));
        Assert.Equal((200m, 500m, 700m, 580m), (p.Sales, p.ServiceCharges, p.NetSales, p.GrossProfit));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void A_repair_bill_needs_no_items_and_the_charge_can_be_given_back_once()
    {
        using var s = new TestShop();
        var sale = s.Sales.CompleteSale(s.Cashier, Bill(s, 800, 800)).Sale;
        Assert.Equal(800m, sale.Total);
        Assert.Throws<BusinessException>(() => s.Sales.CompleteSale(s.Cashier, Bill(s, 0, 0)));
        s.HandShiftTo(s.Admin);

        var back = new SaleReturnRequest { SaleId = sale.Id, ServiceRefund = 300, RefundAccountId = s.CashId };
        var ret = s.Sales.ReturnSale(s.Admin, back);
        Assert.Equal(300m, ret.Total);
        back.ServiceRefund = 600;
        Assert.Throws<BusinessException>(() => s.Sales.ReturnSale(s.Admin, back));

        var p = s.Reports.ComputeProfit(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(1));
        Assert.Equal(500m, p.NetSales);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void A_credit_sale_records_who_was_sent_to_collect_it()
    {
        using var s = new TestShop();
        var item = s.NewItem("Gasket", 100, openingQty: 5, cost: 60);
        var customer = s.Parties.SaveParty(s.Admin, new OfflinePos.Core.Domain.Party { Type = OfflinePos.Core.Domain.PartyType.Customer, Name = "Akram" });
        var req = Bill(s, 0, 0, (item.Id, 1));
        req.CustomerId = customer.Id;
        req.Payments.Clear();
        req.WalkInName = "Bilal (driver)";

        var sale = s.Sales.GetSale(s.Sales.CompleteSale(s.Cashier, req).Sale.Id)!;

        Assert.Equal("Akram (Bilal (driver))", sale.BuyerName);
        Assert.Equal(100m, s.Parties.GetParty(customer.Id)!.Balance);
        Assert.Single(s.Sales.Search(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(1), "Bilal"));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Cash_given_to_a_customer_is_owed_back_and_is_not_an_expense()
    {
        using var s = new TestShop();
        var item = s.NewItem("Gasket", 1000, openingQty: 5, cost: 60);
        s.CashSale(s.Cashier, (item.Id, 1));
        var customer = s.Parties.SaveParty(s.Admin, new OfflinePos.Core.Domain.Party { Type = OfflinePos.Core.Domain.PartyType.Customer, Name = "Akram" });
        var cashBefore = s.Shifts.SystemCash();

        Assert.Throws<BusinessException>(() => s.Parties.GiveCashToCustomer(s.Cashier, customer.Id, s.CashId, 100, null));
        Assert.Throws<BusinessException>(() => s.Parties.GiveCashToCustomer(s.Admin, customer.Id, s.CashId, cashBefore + 1, null));
        s.Parties.GiveCashToCustomer(s.Admin, customer.Id, s.CashId, 400, "Urgent need");

        Assert.Equal(400m, s.Parties.GetParty(customer.Id)!.Balance);
        Assert.Equal(cashBefore - 400, s.Shifts.SystemCash());
        var p = s.Reports.ComputeProfit(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(1));
        Assert.Equal(0m, p.TotalExpenses);
        Assert.Equal(940m, p.NetProfit);
        s.Parties.ReceiveFromCustomer(s.Cashier, customer.Id, s.CashId, 400, null);
        Assert.Equal(0m, s.Parties.GetParty(customer.Id)!.Balance);
        Assert.Empty(s.Integrity.Check());
    }
}
