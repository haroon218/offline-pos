using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.Tests;

/// <summary>Stock that was already in the shop, added later through Stock Adjustments, is not profit.</summary>
public class OpeningStockAdjustmentTests
{
    [Fact]
    public void Opening_stock_adds_value_but_no_profit()
    {
        using var s = new TestShop();
        var item = s.NewItem("Hydraulic filter", 1200);
        var adj = s.Catalog.AdjustStock(s.Admin, item.Id, 40, AdjustmentReason.OpeningStock, null, 900);

        Assert.Equal(36_000m, adj.ValueChange);
        Assert.Equal(40m, s.Item(item.Id).StockQty);
        Assert.Equal(900m, s.Item(item.Id).AverageCost);
        var d = s.Reports.Dashboard();
        Assert.Equal(0m, d.TodayNetProfit);
        Assert.Equal(36_000m, d.StockValue);

        // Selling afterwards uses that cost.
        s.CashSale(s.Cashier, (item.Id, 2));
        Assert.Equal(600m, s.Reports.Dashboard().TodayNetProfit);
    }

    [Fact]
    public void Found_stock_is_a_gain_and_can_be_corrected_to_opening_stock()
    {
        using var s = new TestShop();
        var item = s.NewItem("Fan belt", 1250);
        var adj = s.Catalog.AdjustStock(s.Admin, item.Id, 40, AdjustmentReason.Found, null, 900);
        Assert.Equal(36_000m, s.Reports.Dashboard().TodayNetProfit);

        s.Catalog.ChangeAdjustmentReason(s.Admin, adj.Id, AdjustmentReason.OpeningStock);

        Assert.Equal(0m, s.Reports.Dashboard().TodayNetProfit);
        Assert.Equal(40m, s.Item(item.Id).StockQty);          // stock untouched
        Assert.Equal(36_000m, s.Item(item.Id).StockValue);
        Assert.Equal(AdjustmentReason.OpeningStock, s.Catalog.GetAdjustments(s.Clock.Now, s.Clock.Now).Single().Reason);
    }

    [Fact]
    public void Reasons_must_fit_the_direction()
    {
        using var s = new TestShop();
        var item = s.NewItem("Bearing", 650, openingQty: 10, cost: 480);
        Assert.Throws<BusinessException>(() => s.Catalog.AdjustStock(s.Admin, item.Id, -2, AdjustmentReason.OpeningStock, null));
        Assert.Throws<BusinessException>(() => s.Catalog.AdjustStock(s.Admin, item.Id, 2, AdjustmentReason.Damaged, null));
        var loss = s.Catalog.AdjustStock(s.Admin, item.Id, -2, AdjustmentReason.Damaged, null);
        Assert.Throws<BusinessException>(() => s.Catalog.ChangeAdjustmentReason(s.Admin, loss.Id, AdjustmentReason.OpeningStock));
        Assert.Throws<BusinessException>(() => s.Catalog.ChangeAdjustmentReason(s.Cashier, loss.Id, AdjustmentReason.Lost));
        s.Catalog.ChangeAdjustmentReason(s.Admin, loss.Id, AdjustmentReason.Lost);
        Assert.Equal(-960m, s.Reports.Dashboard().TodayNetProfit);
    }
}
