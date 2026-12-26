using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

public class OptionalPriceTests
{
    [Fact]
    public void Item_without_a_price_is_priced_by_the_first_seller_and_only_once()
    {
        using var s = new TestShop();
        var item = s.Catalog.SaveItem(s.Admin, new ItemInput
        {
            Code = "NP1", Name = "Unpriced part", CategoryId = s.CategoryId, UnitId = s.PcsUnit, OpeningQty = 5
        });
        Assert.Equal(0m, item.SalePrice);
        Assert.Equal(DiscountType.Unlimited, item.MaxDiscountType);
        Assert.Throws<BusinessException>(() => s.CashSale(s.Cashier, (item.Id, 1)));
        Assert.Throws<BusinessException>(() => s.Catalog.SetFirstSalePrice(s.Cashier, item.Id, 0));

        s.Catalog.SetFirstSalePrice(s.Cashier, item.Id, 250);

        Assert.Equal(250m, s.Item(item.Id).SalePrice);
        Assert.Equal(250m, s.Item(item.Id).MaxDiscountPerUnit);
        Assert.Throws<BusinessException>(() => s.Catalog.SetFirstSalePrice(s.Cashier, item.Id, 10));
        s.CashSale(s.Cashier, (item.Id, 1));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void A_cashier_can_add_a_missing_item_but_not_change_it()
    {
        using var s = new TestShop();
        var input = new ItemInput { Code = "C1", Name = "Added at till", CategoryId = s.CategoryId, UnitId = s.PcsUnit, SalePrice = 90, OpeningQty = 2 };
        var item = s.Catalog.SaveItem(s.Cashier, input);
        s.CashSale(s.Cashier, (item.Id, 1));
        input.Id = item.Id;
        input.SalePrice = 1;
        Assert.Throws<BusinessException>(() => s.Catalog.SaveItem(s.Cashier, input));
        Assert.Equal(90m, s.Item(item.Id).SalePrice);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void An_item_with_a_set_limit_keeps_it()
    {
        using var s = new TestShop();
        var none = s.NewItem("No discount", 100);
        var ten = s.NewItem("Ten percent", 100, discType: DiscountType.Percent, discValue: 10);
        Assert.Equal(0m, s.Item(none.Id).MaxDiscountPerUnit);
        Assert.Equal(10m, s.Item(ten.Id).MaxDiscountPerUnit);
    }
}
