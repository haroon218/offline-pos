using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

/// <summary>
/// The shop layout: shelves set up once (with how many rows and cabins they have) fill the place drop-downs
/// even before any item has been placed.
/// </summary>
public class ShopLayoutTests
{
    [Fact]
    public void Shelf_names_accept_ranges_and_lists()
    {
        Assert.Equal(new[] { "A", "B", "C", "D" }, ShopLocation.ParseNames("A-D"));
        Assert.Equal(new[] { "1", "2", "3" }, ShopLocation.ParseNames("1-3"));
        Assert.Equal(new[] { "R1", "R2", "R3" }, ShopLocation.ParseNames("R1-R3"));
        Assert.Equal(new[] { "A", "B", "Oil rack", "Counter" }, ShopLocation.ParseNames(" A-B, Oil   rack ,Counter, a, counter "));
        Assert.Empty(ShopLocation.ParseNames("  "));
        Assert.Throws<BusinessException>(() => ShopLocation.ParseNames("1-500"));
        Assert.Throws<BusinessException>(() => ShopLocation.ParseNames(new string('X', ShopLocation.MaxLength + 1)));
    }

    [Fact]
    public void Shelves_set_up_fill_the_drop_downs_before_any_item_is_placed()
    {
        using var s = new TestShop();
        var (shelves0, rows0, cabins0) = s.Catalog.GetLocationParts();
        Assert.Empty(shelves0);

        var (added, skipped) = s.Catalog.AddShopShelves(s.Admin, "A-C", 4, 6);
        Assert.Equal(3, added);
        Assert.Empty(skipped);

        var (shelves, rows, cabins) = s.Catalog.GetLocationParts();
        Assert.Equal(new[] { "A", "B", "C" }, shelves);
        Assert.Equal(new[] { "1", "2", "3", "4" }, rows);
        Assert.Equal(6, cabins.Count);

        // Each shelf keeps its own size.
        s.Catalog.AddShopShelves(s.Admin, "Oil rack", 2, 0);
        var oil = s.Catalog.GetLocationParts("oil rack");
        Assert.Equal(new[] { "1", "2" }, oil.Rows);
        Assert.Empty(oil.Cabins);
        Assert.Equal(4, s.Catalog.GetLocationParts("B").Rows.Count);

        // The Shelves tab lists them, even with no items yet.
        var summary = s.Catalog.GetShelves();
        Assert.Contains(summary, x => x.Shelf == "A" && x.Items == 0 && x.Rows == 4 && x.LayoutId != null);
    }

    [Fact]
    public void Adding_shelves_again_skips_the_ones_already_there()
    {
        using var s = new TestShop();
        s.Catalog.AddShopShelves(s.Admin, "A-B", 3, 5);
        var (added, skipped) = s.Catalog.AddShopShelves(s.Admin, "b-D", 3, 5);
        Assert.Equal(2, added);
        Assert.Equal(new[] { "B" }, skipped, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(4, s.Catalog.GetShopShelves().Count);
    }

    [Fact]
    public void Rows_and_cabins_are_kept_in_range_and_names_unique()
    {
        using var s = new TestShop();
        Assert.Throws<BusinessException>(() => s.Catalog.AddShopShelves(s.Admin, "A", 51, 5));
        Assert.Throws<BusinessException>(() => s.Catalog.AddShopShelves(s.Admin, "A", 5, 201));
        Assert.Throws<BusinessException>(() => s.Catalog.AddShopShelves(s.Admin, "", 5, 5));
        s.Catalog.AddShopShelves(s.Admin, "A, B", 5, 5);
        var b = s.Catalog.GetShopShelves().Single(x => x.Name == "B");
        Assert.Throws<BusinessException>(() => s.Catalog.SaveShopShelf(s.Admin, new ShopShelf { Id = b.Id, Name = "a", Rows = 5, Cabins = 5, IsActive = true }));
    }

    [Fact]
    public void Renaming_a_shelf_moves_its_items_and_old_places_still_show()
    {
        using var s = new TestShop();
        s.Catalog.AddShopShelves(s.Admin, "A", 3, 4);
        var item = s.NewItem("Oil Filter", 850);
        var input = new ItemInput
        {
            Id = item.Id, Code = item.Code, Barcode = item.Barcode, Name = item.Name, CategoryId = item.CategoryId, UnitId = item.UnitId,
            SalePrice = item.SalePrice, CostPrice = item.AverageCost, ReorderLevel = item.ReorderLevel, IsActive = true,
            Shelf = "A", Row = "9", Cabin = "2"
        };
        s.Catalog.SaveItem(s.Admin, input);

        // A row typed on an item but not in the layout still shows in that shelf's list.
        Assert.Contains("9", s.Catalog.GetLocationParts("A").Rows);

        var a = s.Catalog.GetShopShelves().Single();
        a.Name = "Front";
        s.Catalog.SaveShopShelf(s.Admin, a);
        Assert.Equal("Front", s.Item(item.Id).Shelf);
        Assert.Equal("Shelf Front · Row 9 · Cabin 2", s.Item(item.Id).LocationText);
        Assert.DoesNotContain("A", s.Catalog.GetLocationParts().Shelves);
    }

    [Fact]
    public void Only_managers_set_up_shelves()
    {
        using var s = new TestShop();
        Assert.ThrowsAny<Exception>(() => s.Catalog.AddShopShelves(s.Cashier, "A", 3, 3));
    }
}
