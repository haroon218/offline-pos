using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

/// <summary>When the cash drawer opens, and who may open it by hand.</summary>
public class CashDrawerTests
{
    [Fact]
    public void Cash_sales_open_the_drawer_card_and_credit_sales_do_not()
    {
        using var s = new TestShop();
        var item = s.NewItem("Oil filter", 500, openingQty: 20, cost: 300);

        // Cash, with change
        var cash = s.Sales.GetSale(s.CashSale(s.Cashier, (item.Id, 1)).Sale.Id)!;
        Assert.True(cash.Change > 0);
        Assert.True(CashDrawerRules.OpensForSale(cash, s.CashId));

        // Card / bank only
        var bank = s.Sales.GetSale(s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 1 } },
            Payments = { new PaymentRequest { AccountId = s.BankId, Amount = 500 } }
        }).Sale.Id)!;
        Assert.False(CashDrawerRules.OpensForSale(bank, s.CashId));

        // Split card + cash opens it (cash went in)
        var split = s.Sales.GetSale(s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 2 } },
            Payments = { new PaymentRequest { AccountId = s.BankId, Amount = 600 }, new PaymentRequest { AccountId = s.CashId, Amount = 400 } }
        }).Sale.Id)!;
        Assert.True(CashDrawerRules.OpensForSale(split, s.CashId));

        // Full credit: nothing paid, no change
        var credit = new Sale { Total = 500, CreditAmount = 500 };
        Assert.False(CashDrawerRules.OpensForSale(credit, s.CashId));
    }

    [Fact]
    public void Refunds_and_receipts_open_only_for_cash()
    {
        Assert.True(CashDrawerRules.OpensForAccount(1, 250, 1));
        Assert.False(CashDrawerRules.OpensForAccount(2, 250, 1));   // bank
        Assert.False(CashDrawerRules.OpensForAccount(null, 250, 1)); // credited to customer balance
        Assert.False(CashDrawerRules.OpensForAccount(1, 0, 1));     // nothing refunded
    }

    [Fact]
    public void Kick_command_pulses_both_drawer_pins_and_feeds_no_paper()
    {
        var k = CashDrawerRules.KickCommand;
        Assert.Equal(new byte[] { 0x1B, 0x40, 0x1B, 0x70, 0x00, 0x19, 0xFA, 0x1B, 0x70, 0x01, 0x19, 0xFA }, k);
        Assert.DoesNotContain((byte)0x0A, k); // no line feed
    }

    [Fact]
    public void Drawer_is_off_until_turned_on_in_settings()
    {
        using var s = new TestShop();
        Assert.Equal("off", s.Settings.Get(SettingKeys.CashDrawer));
        s.Settings.Save(s.Admin, new Dictionary<string, string> { [SettingKeys.CashDrawer] = "on" });
        Assert.Equal("on", s.Settings.Get(SettingKeys.CashDrawer));
    }

    [Fact]
    public void Only_admin_and_manager_may_open_the_drawer_and_every_opening_is_logged()
    {
        using var s = new TestShop();
        var audit = new AuditService(s.Db, s.Clock);
        var mgrUser = s.Users.SaveUser(s.Admin, new User { Username = "manager", FullName = "Manager", Role = Role.Manager, IsActive = true }, "1234");
        var manager = new Actor(mgrUser.Id, Role.Manager, "manager");

        Assert.Throws<BusinessException>(() => audit.LogDrawerOpen(s.Cashier, "change"));
        audit.LogDrawerOpen(manager, "Change for customer");
        audit.LogDrawerOpen(s.Admin, "  ");

        var logs = audit.Get(s.Clock.Now.Date, s.Clock.Now.Date)
            .Where(l => l.Log.Action == CashDrawerRules.ManualOpenAction).ToList();
        Assert.Equal(2, logs.Count);
        Assert.Contains(logs, l => l.User.Contains("Manager", StringComparison.OrdinalIgnoreCase) && l.Log.Details == "Change for customer");
        Assert.Contains(logs, l => l.Log.Details == "No reason given");
        Assert.DoesNotContain(logs, l => l.Log.UserId == s.Cashier.UserId);
    }
}
