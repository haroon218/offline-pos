using OfflinePos.Core.Data;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.Tests;

/// <summary>A shift belongs to the user who opened it: others hand it over before selling, and lists/reports can be filtered per user.</summary>
public class UserShiftTests
{
    [Fact]
    public void Cashier_cannot_sell_on_the_admins_shift_until_taking_it_over()
    {
        using var s = new TestShop(openShift: false);
        var item = s.NewItem("Brake shoe", 1000, openingQty: 10);
        s.Shifts.Open(s.Admin, 0, null);
        s.CashSale(s.Admin, (item.Id, 1));                       // drawer now 1000

        var ex = Assert.Throws<BusinessException>(() => s.CashSale(s.Cashier, (item.Id, 1)));
        Assert.Contains("Take over", ex.Message);
        Assert.Equal(9m, s.Item(item.Id).StockQty);

        // Cashier counts 990: the admin's shift closes 10 short and the cashier's opens with 990.
        var adminShift = s.Shifts.GetOpenShift()!;
        var mine = s.Shifts.TakeOver(s.Cashier, 990, null);
        var closed = s.Shifts.GetShifts(s.Clock.Now.Date, s.Clock.Now.Date).Single(x => x.Id == adminShift.Id);
        Assert.Equal(ShiftStatus.Closed, closed.Status);
        Assert.Equal(1000m, closed.ExpectedCash);
        Assert.Equal(-10m, closed.Difference);
        Assert.Equal(s.Cashier.UserId, closed.ClosedByUserId);
        Assert.Contains("Handed over", closed.Notes);

        Assert.Equal(s.Cashier.UserId, mine.UserId);
        Assert.Equal(990m, mine.OpeningCash);
        Assert.Equal(990m, s.Balance(s.CashId));

        s.CashSale(s.Cashier, (item.Id, 2));
        Assert.Throws<BusinessException>(() => s.CashSale(s.Admin, (item.Id, 1)));
        var sum = s.Shifts.GetSummary(mine.Id);
        Assert.Equal(1, sum.InvoiceCount);
        Assert.Equal(2990m, sum.ExpectedCash);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Take_over_rules()
    {
        using var s = new TestShop(openShift: false);
        Assert.Throws<BusinessException>(() => s.Shifts.TakeOver(s.Cashier, 0, null));   // nothing open
        s.Shifts.Open(s.Cashier, 0, null);
        Assert.Throws<BusinessException>(() => s.Shifts.TakeOver(s.Cashier, 0, null));   // already mine
        Assert.Throws<BusinessException>(() => s.Shifts.TakeOver(s.Admin, -5, null));
        Assert.Equal(s.Cashier.UserId, s.Shifts.GetOpenShift()!.UserId);                   // failed take-over changed nothing

        var other = s.Users.SaveUser(s.Admin, new User { Username = "cashier2", FullName = "Cashier Two", Role = Role.Cashier, IsActive = true }, "1234");
        var two = new Actor(other.Id, Role.Cashier, "Cashier Two");
        Assert.Throws<BusinessException>(() => s.Shifts.Close(two, 0, null));              // plain close needs owner or manager
        s.Shifts.TakeOver(two, 0, null);
        Assert.Equal(other.Id, s.Shifts.GetOpenShift()!.UserId);
        s.Shifts.Close(s.Admin, 0, null);                                                   // manager may close anyone's shift
        Assert.Null(s.Shifts.GetOpenShift());
        Assert.Single(s.Shifts.GetShifts(s.Clock.Now.Date, s.Clock.Now.Date, s.Cashier.UserId));
        Assert.Equal(2, s.Shifts.GetShifts(s.Clock.Now.Date, s.Clock.Now.Date).Count);
    }

    [Fact]
    public void Without_required_shift_anyone_can_sell()
    {
        using var s = new TestShop(openShift: false);
        s.Settings.Save(s.Admin, new Dictionary<string, string> { [SettingKeys.RequireShiftForSales] = "false" });
        var item = s.NewItem("Fan belt", 500, openingQty: 5);
        s.CashSale(s.Cashier, (item.Id, 1));
        s.Shifts.Open(s.Admin, s.Shifts.SystemCash(), null);
        s.CashSale(s.Cashier, (item.Id, 1));
        Assert.Equal(3m, s.Item(item.Id).StockQty);
    }

    [Fact]
    public void Sales_lists_and_reports_can_be_limited_to_one_user()
    {
        using var s = new TestShop(openShift: false);
        var item = s.NewItem("Oil seal", 200, openingQty: 20, cost: 120);
        s.Shifts.Open(s.Admin, 0, null);
        var a1 = s.CashSale(s.Admin, (item.Id, 1));
        s.CashSale(s.Admin, (item.Id, 2));
        s.Shifts.TakeOver(s.Cashier, s.Shifts.SystemCash(), null);
        var c1 = s.CashSale(s.Cashier, (item.Id, 3));
        s.Sales.ReturnSale(s.Admin, new SaleReturnRequest
        {
            SaleId = a1.Sale.Id, RefundAccountId = s.CashId, RefundAmount = 200,
            Lines = { new() { SaleLineId = s.Sales.GetSale(a1.Sale.Id)!.Lines.Single().Id, ItemId = item.Id, Qty = 1 } }
        });

        var d = s.Clock.Now.Date;
        Assert.Equal(3, s.Sales.Search(d, d, null).Count);
        Assert.Equal(2, s.Sales.Search(d, d, null, userId: s.Admin.UserId).Count);
        Assert.Equal(c1.Sale.Id, s.Sales.Search(d, d, null, userId: s.Cashier.UserId).Single().Id);
        Assert.Single(s.Sales.SearchReturns(d, d, s.Admin.UserId));
        Assert.Empty(s.Sales.SearchReturns(d, d, s.Cashier.UserId));

        ReportResult Run(ReportKind k, int? user) => s.Reports.Run(s.Admin, new ReportParameters { Kind = k, From = d, To = d, UserId = user });
        Assert.Equal(3, Run(ReportKind.SalesRegister, null).Sections[0].Rows.Count);
        var reg = Run(ReportKind.SalesRegister, s.Cashier.UserId);
        Assert.Single(reg.Sections[0].Rows);
        Assert.Contains("Cashier One", reg.Period);
        Assert.Equal(600m, reg.Kpis.Single(k => k.Label == "Sales").Value);
        Assert.Single(Run(ReportKind.Shifts, s.Cashier.UserId).Sections[0].Rows);
        Assert.Equal(2, Run(ReportKind.Shifts, null).Sections[0].Rows.Count);
        Assert.Empty(Run(ReportKind.SaleReturns, s.Cashier.UserId).Sections[0].Rows);
        var items = Run(ReportKind.ItemSales, s.Admin.UserId).Sections[0];
        var net = items.Columns.FindIndex(c => c.Header == "Net qty");
        Assert.Equal(2m, items.Rows.Single()[net]);                                   // 3 sold by admin − 1 returned
        Assert.Equal(3m, Run(ReportKind.ItemSales, s.Cashier.UserId).Sections[0].Rows.Single()[net]);
    }
}
