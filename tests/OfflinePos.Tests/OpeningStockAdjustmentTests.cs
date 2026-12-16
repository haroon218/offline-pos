using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.Tests;

/// <summary>
/// Stock entered for an item before its first purchase or sale is its opening balance (at cost, not income).
/// After trading starts, new goods come only through Purchases and corrections are gains or losses.
/// </summary>
public class OpeningStockAdjustmentTests
{
    [Fact]
    public void Stock_added_before_any_trading_is_opening_stock_not_profit()
    {
        using var s = new TestShop();
        var item = s.NewItem("Hydraulic filter", 1200);
        var adj = s.Catalog.AdjustStock(s.Admin, item.Id, 40, AdjustmentReason.Found, null, 900);

        Assert.Equal(AdjustmentReason.OpeningStock, adj.Reason);
        Assert.Equal(36_000m, adj.ValueChange);
        Assert.Equal(900m, s.Item(item.Id).AverageCost);
        var d = s.Reports.Dashboard();
        Assert.Equal(0m, d.TodayNetProfit);
        Assert.Equal(36_000m, d.StockValue);

        // Count correction before trading also only fixes the opening balance.
        s.Catalog.AdjustStock(s.Admin, item.Id, -2, AdjustmentReason.CountCorrection, null);
        Assert.Equal(0m, s.Reports.Dashboard().TodayNetProfit);
        Assert.Equal(38m, s.Item(item.Id).StockQty);

        // Selling afterwards uses that cost.
        s.CashSale(s.Cashier, (item.Id, 2));
        Assert.Equal(600m, s.Reports.Dashboard().TodayNetProfit);

        // Now the item has traded: found stock is a gain, and opening stock is refused.
        var found = s.Catalog.AdjustStock(s.Admin, item.Id, 1, AdjustmentReason.Found, null);
        Assert.Equal(AdjustmentReason.Found, found.Reason);
        Assert.Equal(1_500m, s.Reports.Dashboard().TodayNetProfit);
        Assert.Throws<BusinessException>(() => s.Catalog.AdjustStock(s.Admin, item.Id, 1, AdjustmentReason.OpeningStock, null));
    }

    [Fact]
    public void Damage_is_always_a_loss()
    {
        using var s = new TestShop();
        var item = s.NewItem("Bearing", 650, openingQty: 10, cost: 480);
        s.Catalog.AdjustStock(s.Admin, item.Id, -2, AdjustmentReason.Damaged, null);
        Assert.Equal(-960m, s.Reports.Dashboard().TodayNetProfit);
        Assert.Throws<BusinessException>(() => s.Catalog.AdjustStock(s.Admin, item.Id, 2, AdjustmentReason.Damaged, null));
    }

    [Fact]
    public void Older_adjustments_before_trading_are_classified_as_opening_stock_on_start()
    {
        using var s = new TestShop();
        var before = s.NewItem("Fan belt", 1250);
        var traded = s.NewItem("Oil filter", 800, openingQty: 5, cost: 600);
        s.CashSale(s.Cashier, (traded.Id, 1));
        var a1 = s.Catalog.AdjustStock(s.Admin, before.Id, 40, AdjustmentReason.Found, null, 900);
        var a2 = s.Catalog.AdjustStock(s.Admin, traded.Id, 2, AdjustmentReason.Found, null);
        // Make the first one look like an older version wrote it.
        using (var db = s.Db.Create())
        {
            db.StockAdjustments.Single(a => a.Id == a1.Id).Reason = AdjustmentReason.Found;
            db.StockMovements.Single(m => m.RefNo == a1.AdjustmentNo).Type = StockMovementType.AdjustmentIn;
            db.SaveChanges();
        }
        Assert.Equal(36_000m + 200m + 1_200m, s.Reports.Dashboard().TodayNetProfit);

        s.Db.Initialize(s.Clock);   // next start of the program

        var list = s.Catalog.GetAdjustments(s.Clock.Now, s.Clock.Now);
        Assert.Equal(AdjustmentReason.OpeningStock, list.Single(a => a.Id == a1.Id).Reason);
        Assert.Equal(AdjustmentReason.Found, list.Single(a => a.Id == a2.Id).Reason);
        Assert.Equal(200m + 1_200m, s.Reports.Dashboard().TodayNetProfit);   // sale profit + found after trading
        Assert.Equal(40m, s.Item(before.Id).StockQty);
        Assert.Empty(s.Integrity.Check());
    }
}
