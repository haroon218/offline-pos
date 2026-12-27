using OfflinePos.Core.Common;
using Xunit;

namespace OfflinePos.Tests;

public class MissingCostTests
{
    [Fact]
    public void A_cashier_can_give_zero_cost_stock_its_cost_once()
    {
        using var s = new TestShop();
        var item = s.NewItem("Bearing", 100, openingQty: 4, cost: 0);

        s.Catalog.SetMissingCost(s.Cashier, item.Id, 60);

        Assert.Equal((4m, 240m), (s.Item(item.Id).StockQty, s.Item(item.Id).StockValue));
        Assert.Throws<BusinessException>(() => s.Catalog.SetMissingCost(s.Cashier, item.Id, 70));
        s.CashSale(s.Cashier, (item.Id, 1));
        var p = s.Reports.ComputeProfit(DateTime.Today.AddYears(-1), DateTime.Today.AddYears(1));
        Assert.Equal(40m, p.GrossProfit);
        Assert.Equal(40m, p.NetProfit);
        Assert.Empty(s.Integrity.Check());
    }
}
