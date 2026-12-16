using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.Tests;

/// <summary>Cash counted when a shift opens: the very first count is the shop's starting money, never profit.</summary>
public class OpeningCashTests
{
    [Fact]
    public void First_count_of_the_drawer_is_opening_cash_not_profit()
    {
        using var s = new TestShop(openShift: false);
        Assert.False(s.Shifts.CashHasHistory());

        s.Shifts.Open(s.Cashier, 36_000, null);

        Assert.True(s.Shifts.CashHasHistory());
        Assert.Equal(36_000m, s.Balance(s.CashId));
        var d = s.Reports.Dashboard();
        Assert.Equal(0m, d.TodayNetProfit);
        Assert.Equal(0m, d.MonthNetProfit);
        Assert.Equal(36_000m, d.CashInHand);
        Assert.Equal(0m, s.Reports.ComputeProfit(s.Clock.Now.Date, s.Clock.Now.Date).CashShortExcess);
    }

    [Fact]
    public void Later_difference_can_be_owner_money_or_short_excess()
    {
        using var s = new TestShop(openShift: false);
        s.Shifts.Open(s.Cashier, 10_000, null);
        var first = s.Shifts.GetOpenShift()!;
        s.Shifts.Close(s.Cashier, 10_000, null);

        // Owner put 5,000 in overnight: not profit.
        s.Shifts.Open(s.Cashier, 15_000, null, OpeningDifference.OwnerMoney);
        Assert.Equal(0m, s.Reports.Dashboard().TodayNetProfit);
        Assert.Equal(15_000m, s.Balance(s.CashId));
        s.Shifts.Close(s.Cashier, 15_000, null);

        // Owner took 3,000 home: not a loss.
        s.Shifts.Open(s.Cashier, 12_000, null, OpeningDifference.OwnerMoney);
        Assert.Equal(0m, s.Reports.Dashboard().TodayNetProfit);
        s.Shifts.Close(s.Cashier, 12_000, null);

        // 500 genuinely missing: a loss.
        s.Shifts.Open(s.Cashier, 11_500, null, OpeningDifference.ShortExcess);
        Assert.Equal(-500m, s.Reports.Dashboard().TodayNetProfit);
        Assert.Equal(11_500m, s.Balance(s.CashId));
        Assert.NotNull(first);
    }

    [Fact]
    public void Old_first_count_recorded_as_excess_is_repaired_on_start()
    {
        using var s = new TestShop(openShift: false);
        s.Shifts.Open(s.Cashier, 36_000, null);
        // Make it look like an older version wrote it.
        using (var db = s.Db.Create())
        {
            var t = db.MoneyTransactions.Single(x => x.RefNo == "SHIFT-OPEN");
            t.Type = MoneyTxnType.CashShortExcess;
            t.Description = "Cash excess at shift opening";
            db.SaveChanges();
        }
        Assert.Equal(36_000m, s.Reports.Dashboard().TodayNetProfit);

        s.Db.Initialize(s.Clock);   // next start of the program

        Assert.Equal(0m, s.Reports.Dashboard().TodayNetProfit);
        Assert.Equal(36_000m, s.Balance(s.CashId));
        using var db2 = s.Db.Create();
        Assert.Equal(MoneyTxnType.OpeningBalance, db2.MoneyTransactions.AsNoTracking().Single(x => x.RefNo == "SHIFT-OPEN").Type);
    }
}
