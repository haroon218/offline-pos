using ClosedXML.Excel;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

/// <summary>
/// Where an item is kept in the shop (shelf → row → cabin): saved with the item, shown to the cashier, used to
/// sort count sheets and filled from the Excel sheet.
/// </summary>
public class ItemLocationTests
{
    private static Item Place(TestShop s, Item item, string? shelf, string? row, string? cabin) =>
        s.Catalog.SaveItem(s.Admin, new ItemInput
        {
            Id = item.Id, Code = item.Code, Barcode = item.Barcode, Name = item.Name, CategoryId = item.CategoryId, UnitId = item.UnitId,
            SalePrice = item.SalePrice, CostPrice = item.AverageCost, MaxDiscountType = item.MaxDiscountType, MaxDiscountValue = item.MaxDiscountValue,
            ReorderLevel = item.ReorderLevel, Notes = item.Notes, IsActive = item.IsActive,
            Shelf = shelf, Row = row, Cabin = cabin
        });

    [Fact]
    public void Place_is_saved_cleaned_and_shown_as_one_line()
    {
        using var s = new TestShop();
        var item = s.NewItem("Oil Filter (MF-240)", 850);
        Assert.False(s.Item(item.Id).HasLocation);
        Assert.Equal("", s.Item(item.Id).LocationText);

        Place(s, item, "  A ", " 3", "12  ");
        var saved = s.Item(item.Id);
        Assert.Equal("A", saved.Shelf);
        Assert.Equal("3", saved.Row);
        Assert.Equal("12", saved.Cabin);
        Assert.True(saved.HasLocation);
        Assert.Equal("Shelf A · Row 3 · Cabin 12", saved.LocationText);

        // Extra spaces inside are squeezed; a shop may use only a shelf.
        Place(s, item, "Oil   rack", "", null);
        saved = s.Item(item.Id);
        Assert.Equal("Oil rack", saved.Shelf);
        Assert.Null(saved.Row);
        Assert.Null(saved.Cabin);
        Assert.Equal("Shelf Oil rack", saved.LocationText);

        // Clearing every part removes the place.
        Place(s, item, " ", null, "");
        Assert.False(s.Item(item.Id).HasLocation);
    }

    [Fact]
    public void Place_longer_than_twenty_letters_is_refused_and_nothing_changes()
    {
        using var s = new TestShop();
        var item = Place(s, s.NewItem("Bearing 6205", 650), "B", "1", "4");
        var ex = Assert.Throws<BusinessException>(() => Place(s, item, new string('X', ShopLocation.MaxLength + 1), "1", "4"));
        Assert.Contains("Shelf", ex.Message);
        Assert.Throws<BusinessException>(() => Place(s, item, "B", "1", new string('9', 21)));
        Assert.Equal("Shelf B · Row 1 · Cabin 4", s.Item(item.Id).LocationText);
        // Exactly twenty is fine.
        Place(s, item, new string('Y', 20), null, null);
        Assert.Equal(new string('Y', 20), s.Item(item.Id).Shelf);
    }

    [Fact]
    public void Places_sort_the_way_a_person_walks_the_shop()
    {
        Assert.True(ShopLocation.CompareParts("2", "10") < 0);
        Assert.True(ShopLocation.CompareParts("A2", "A10") < 0);
        Assert.True(ShopLocation.CompareParts("a", "B") < 0);
        Assert.Equal(0, ShopLocation.CompareParts("b", "B"));
        Assert.Equal(0, ShopLocation.CompareParts("07", "7"));
        Assert.True(ShopLocation.CompareParts("Z", null) < 0); // not placed comes last
        Assert.True(ShopLocation.CompareParts("", "A") > 0);

        using var s = new TestShop();
        Place(s, s.NewItem("Cabin 10 part", 100), "A", "1", "10");
        Place(s, s.NewItem("Cabin 2 part", 100), "A", "1", "2");
        Place(s, s.NewItem("Row 2 part", 100), "A", "2", "1");
        Place(s, s.NewItem("Shelf B part", 100), "B", "1", "1");
        Place(s, s.NewItem("Shelf A10 part", 100), "A10", null, null);
        s.NewItem("Loose part", 100);

        var (shelves, rows, cabins) = s.Catalog.GetLocationParts();
        Assert.Equal(new[] { "A", "A10", "B" }, shelves);
        Assert.Equal(new[] { "1", "2" }, rows);
        Assert.Equal(new[] { "1", "2", "10" }, cabins);

        var onA = s.Catalog.GetItemsOnShelf("a"); // shelf names ignore case
        Assert.Equal(new[] { "Cabin 2 part", "Cabin 10 part", "Row 2 part" }, onA.Select(i => i.Name));
        Assert.Equal(new[] { "Loose part" }, s.Catalog.GetItemsOnShelf("").Select(i => i.Name));

        var summary = s.Catalog.GetShelves();
        Assert.Equal(new[] { "A", "A10", "B", "" }, summary.Select(x => x.Shelf));
        Assert.Equal(3, summary[0].Items);
        Assert.Equal(2, summary[0].Rows);
        Assert.True(summary[^1].IsUnplaced);
        Assert.Equal("Not placed", summary[^1].Title);
        Assert.Equal("Shelf A", summary[0].Title);
    }

    [Fact]
    public void Shelf_summary_counts_low_and_out_of_stock_items()
    {
        using var s = new TestShop();
        Place(s, s.NewItem("Full", 100, openingQty: 20, cost: 60, reorder: 5), "C", "1", "1");
        Place(s, s.NewItem("Low", 100, openingQty: 2, cost: 60, reorder: 5), "C", "1", "2");
        Place(s, s.NewItem("Empty", 100, reorder: 1), "c", "2", "1"); // same shelf written in small letters
        var c = Assert.Single(s.Catalog.GetShelves());
        Assert.Equal("C", c.Shelf.ToUpperInvariant());
        Assert.Equal(3, c.Items);
        Assert.Equal(2, c.LowStock);
        Assert.Equal(1, c.OutOfStock);
        Assert.Equal(20 * 60m + 2 * 60m, c.StockValue);
    }

    [Fact]
    public void Search_finds_items_by_shelf_too()
    {
        using var s = new TestShop();
        Place(s, s.NewItem("Hydraulic Filter", 1200), "Hyd rack", "1", "1");
        s.NewItem("Fan Belt", 900);
        Assert.Single(s.Catalog.GetItems("hyd rack"));
        Assert.Equal("Hydraulic Filter", s.Catalog.GetItems("hyd rack")[0].Name);
    }

    [Fact]
    public void Shelf_count_sheet_lists_each_shelf_in_row_and_cabin_order_with_not_placed_last()
    {
        using var s = new TestShop();
        Place(s, s.NewItem("Seal kit", 300, openingQty: 4, cost: 200), "B", "1", "3");
        Place(s, s.NewItem("Gasket", 150, openingQty: 10, cost: 90), "A", "2", "1");
        Place(s, s.NewItem("Bolt M10", 20, openingQty: 100, cost: 12), "A", "1", "10");
        Place(s, s.NewItem("Nut M10", 10, openingQty: 200, cost: 5), "A", "1", "9");
        s.NewItem("Grease gun", 1800, openingQty: 1, cost: 1400);

        var r = s.Reports.Run(s.Admin, new ReportParameters { Kind = ReportKind.ShelfCountSheet });
        Assert.Equal(new[] { "Shelf A", "Shelf B", "Not placed" }, r.Sections.Select(x => x.Title));
        var a = r.Sections[0];
        Assert.Equal(new[] { "Row", "Cabin", "Code", "Item", "Unit", "System qty", "Counted" }, a.Columns.Select(c => c.Header));
        Assert.Equal(new[] { "Nut M10", "Bolt M10", "Gasket" }, a.Rows.Select(x => (string)x[3]!));
        Assert.Equal(200m, a.Rows[0][5]);
        Assert.All(r.Sections.SelectMany(x => x.Rows), row => Assert.Null(row[6])); // empty column to write in
        Assert.False(a.HasTotals);
        Assert.Equal(1m, r.Kpis.Single(k => k.Label == "Not placed").Value);
        Assert.Equal(5m, r.Kpis.Single(k => k.Label == "Items").Value);
        Assert.Equal(2m, r.Kpis.Single(k => k.Label == "Shelves").Value);

        // One shelf only, and the "not placed" list on its own.
        var onlyB = s.Reports.Run(s.Admin, new ReportParameters { Kind = ReportKind.ShelfCountSheet, Shelf = "b" });
        Assert.Equal("Seal kit", (string)Assert.Single(Assert.Single(onlyB.Sections).Rows)[3]!);
        Assert.Contains("Shelf b", onlyB.Title);
        var loose = s.Reports.Run(s.Admin, new ReportParameters { Kind = ReportKind.ShelfCountSheet, Shelf = ReportService.NotPlaced });
        Assert.Equal("Grease gun", (string)Assert.Single(Assert.Single(loose.Sections).Rows)[3]!);

        // Stock reports carry the place for each item.
        var stock = s.Reports.Run(s.Admin, new ReportParameters { Kind = ReportKind.CurrentStock }).Sections[0];
        var loc = stock.Columns.FindIndex(c => c.Header == "Location");
        Assert.Contains(stock.Rows, row => (string)row[1]! == "Gasket" && (string)row[loc]! == "Shelf A · Row 2 · Cabin 1");
    }

    [Fact]
    public void Low_stock_report_tells_where_to_look()
    {
        using var s = new TestShop();
        Place(s, s.NewItem("Wiper blade", 400, openingQty: 1, cost: 250, reorder: 3), "D", "4", "2");
        var low = s.Reports.Run(s.Admin, new ReportParameters { Kind = ReportKind.LowStock }).Sections[0];
        var loc = low.Columns.FindIndex(c => c.Header == "Location");
        Assert.True(loc > 0);
        Assert.Equal("Shelf D · Row 4 · Cabin 2", Assert.Single(low.Rows)[loc]);
    }

    private static string Sheet(TestShop s, Action<IXLWorksheet> fill)
    {
        var path = Path.Combine(s.Folder, Guid.NewGuid().ToString("N") + ".xlsx");
        ImportService.CreateTemplate(path, "CH Aslam Autos");
        using (var wb = new XLWorkbook(path))
        {
            fill(wb.Worksheet("Items"));
            wb.Save();
        }
        return path;
    }

    private static int Col(IXLWorksheet ws, string header) =>
        ws.Row(1).CellsUsed().First(c => c.GetString().Replace("*", "").Trim() == header).Address.ColumnNumber;

    [Fact]
    public void Excel_import_sets_the_place_and_an_empty_cell_keeps_it_on_update()
    {
        using var s = new TestShop();
        var path = Sheet(s, ws =>
        {
            Assert.Equal("Shelf", ws.Cell(1, Col(ws, "Shelf")).GetString());
            ws.Cell(2, 1).Value = "FL01"; ws.Cell(2, 2).Value = "Oil Filter"; ws.Cell(2, 3).Value = 850;
            ws.Cell(2, Col(ws, "Shelf")).Value = "A"; ws.Cell(2, Col(ws, "Row")).Value = 2; ws.Cell(2, Col(ws, "Cabin")).Value = 5;
            ws.Cell(3, 1).Value = "FB01"; ws.Cell(3, 2).Value = "Fan Belt"; ws.Cell(3, 3).Value = 900;
            ws.Cell(4, 1).Value = "BAD"; ws.Cell(4, 2).Value = "Too long place"; ws.Cell(4, 3).Value = 100;
            ws.Cell(4, Col(ws, "Cabin")).Value = new string('7', 25);
        });
        var p = s.Import.Read(path);
        Assert.Contains("Shelf A · Row 2 · Cabin 5", p.Rows.Single(r => r.Key == "FL01").Detail);
        var bad = p.Rows.Single(r => r.Name == "Too long place");
        Assert.Equal(ImportStatus.Error, bad.Status);
        Assert.Contains("Cabin", bad.Message);
        s.Import.Import(s.Admin, p);
        var filter = s.Catalog.GetItems("Oil Filter").Single();
        Assert.Equal("Shelf A · Row 2 · Cabin 5", filter.LocationText);
        Assert.False(s.Catalog.GetItems("Fan Belt").Single().HasLocation);

        // Second import: new price, place cells empty → the place stays; the belt gets a place now.
        var again = Sheet(s, ws =>
        {
            ws.Cell(2, 1).Value = "FL01"; ws.Cell(2, 2).Value = "Oil Filter"; ws.Cell(2, 3).Value = 900;
            ws.Cell(3, 1).Value = "FB01"; ws.Cell(3, 2).Value = "Fan Belt"; ws.Cell(3, 3).Value = 900;
            ws.Cell(3, Col(ws, "Shelf")).Value = "B";
        });
        s.Import.Import(s.Admin, s.Import.Read(again));
        filter = s.Item(filter.Id);
        Assert.Equal(900m, filter.SalePrice);
        Assert.Equal("Shelf A · Row 2 · Cabin 5", filter.LocationText);
        Assert.Equal("Shelf B", s.Catalog.GetItems("Fan Belt").Single().LocationText);
    }

    [Fact]
    public void Template_explains_the_place_columns()
    {
        using var s = new TestShop();
        var path = Sheet(s, _ => { });
        using var wb = new XLWorkbook(path);
        var items = wb.Worksheet("Items");
        Assert.True(Col(items, "Shelf") > 0 && Col(items, "Row") > 0 && Col(items, "Cabin") > 0);
        Assert.Contains(wb.Worksheet("How to fill").CellsUsed(), c => c.GetString() == "Shelf / Row / Cabin");
        // A template without these columns (made by an older version) still imports.
        var old = Path.Combine(s.Folder, "old.xlsx");
        using (var o = new XLWorkbook())
        {
            var ws = o.Worksheets.Add("Items");
            ws.Cell(1, 1).Value = "Item name"; ws.Cell(1, 2).Value = "Sale price";
            ws.Cell(2, 1).Value = "Clutch plate"; ws.Cell(2, 2).Value = 4500;
            o.SaveAs(old);
        }
        var p = s.Import.Read(old);
        Assert.Equal(ImportStatus.New, Assert.Single(p.Rows).Status);
    }

    // ---------------------------------------------------------------------------------------
    // Purchases: goods are put away, and a place can be given while receiving them.

    [Fact]
    public void Purchase_can_give_items_a_place_and_keeps_the_others()
    {
        using var s = new TestShop();
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Lahore Spares" });
        var placed = Place(s, s.NewItem("Oil Filter", 850), "A", "1", "4");
        var newOne = s.NewItem("Fan Belt", 900);
        var moved = Place(s, s.NewItem("Bearing 6205", 650), "B", "2", "1");

        var p = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = supplier.Id,
            Lines =
            {
                new PurchaseLineRequest { ItemId = placed.Id, Qty = 10, UnitCost = 600 },                        // keeps A-1-4
                new PurchaseLineRequest { ItemId = newOne.Id, Qty = 5, UnitCost = 700, SetPlace = true, Shelf = " C ", Row = "3", Cabin = "2" },
                new PurchaseLineRequest { ItemId = moved.Id, Qty = 20, UnitCost = 480, SetPlace = true, Shelf = "B", Row = "4", Cabin = null },
            }
        });
        Assert.Equal("Shelf A · Row 1 · Cabin 4", s.Item(placed.Id).LocationText);
        Assert.Equal("Shelf C · Row 3 · Cabin 2", s.Item(newOne.Id).LocationText);
        Assert.Equal("Shelf B · Row 4", s.Item(moved.Id).LocationText);
        Assert.Equal(5m, s.Item(newOne.Id).StockQty);

        // Every change of place is in the audit log with the purchase number.
        var logs = new AuditService(s.Db, s.Clock).Get(s.Clock.Now.Date, s.Clock.Now.Date).Where(l => l.Log.Action == "ItemPlace").Select(l => l.Log).ToList();
        Assert.Equal(2, logs.Count);
        Assert.Contains(logs, l => l.Details!.Contains("Fan Belt: not placed → Shelf C · Row 3 · Cabin 2") && l.Details.Contains(p.PurchaseNo));
        Assert.Contains(logs, l => l.Details!.Contains("Shelf B · Row 2 · Cabin 1 → Shelf B · Row 4"));
    }

    [Fact]
    public void A_bad_place_stops_the_whole_purchase()
    {
        using var s = new TestShop();
        var item = s.NewItem("Seal kit", 300);
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Lahore Spares" });
        var ex = Assert.Throws<BusinessException>(() => s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = supplier.Id,
            Lines = { new PurchaseLineRequest { ItemId = item.Id, Qty = 2, UnitCost = 200, SetPlace = true, Shelf = new string('S', 21) } }
        }));
        Assert.Contains("Shelf", ex.Message);
        Assert.Equal(0m, s.Item(item.Id).StockQty);
        Assert.Empty(s.Purchases.Search(s.Clock.Now.Date.AddDays(-1), s.Clock.Now.Date.AddDays(1), null));
        Assert.False(s.Item(item.Id).HasLocation);
    }

    [Fact]
    public void Put_away_list_follows_the_shelves_and_shows_what_was_received()
    {
        using var s = new TestShop();
        var a10 = Place(s, s.NewItem("Bolt M10", 20, openingQty: 50, cost: 12), "A", "1", "10");
        var a2 = Place(s, s.NewItem("Nut M10", 10), "A", "1", "2");
        var b = Place(s, s.NewItem("Gasket", 150), "B", "1", "1");
        var loose = s.NewItem("Grease gun", 1800);
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Karachi Bearing House" });
        var p = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = supplier.Id,
            SupplierInvoiceNo = "INV-77",
            Lines =
            {
                new PurchaseLineRequest { ItemId = loose.Id, Qty = 1, UnitCost = 1400 },
                new PurchaseLineRequest { ItemId = b.Id, Qty = 12, UnitCost = 90 },
                new PurchaseLineRequest { ItemId = a10.Id, Qty = 100, UnitCost = 12 },
                new PurchaseLineRequest { ItemId = a2.Id, Qty = 200, UnitCost = 5 },
            }
        });
        var r = s.Reports.Run(s.Admin, new ReportParameters { Kind = ReportKind.PutAwayList, PurchaseId = p.Id });
        Assert.Equal($"Put-away List — {p.PurchaseNo}", r.Title);
        Assert.Contains("Bill INV-77", r.Period);
        Assert.Contains("Karachi Bearing House", r.Period);
        Assert.Equal(new[] { "Shelf A", "Shelf B", "Not placed" }, r.Sections.Select(x => x.Title));
        Assert.Equal(new[] { "Row", "Cabin", "Code", "Item", "Received", "Unit", "Now in stock", "Done" }, r.Sections[0].Columns.Select(c => c.Header));
        Assert.Equal(new[] { "Nut M10", "Bolt M10" }, r.Sections[0].Rows.Select(x => (string)x[3]!));
        var bolt = r.Sections[0].Rows[1];
        Assert.Equal(100m, bolt[4]);   // received in this purchase
        Assert.Equal(150m, bolt[6]);   // stock now (50 opening + 100)
        Assert.Null(bolt[7]);          // tick box
        Assert.Equal(RowStyle.Warning, r.Sections[2].Styles[0]);
        Assert.Equal(1m, r.Kpis.Single(k => k.Label == "Not placed").Value);
        Assert.Contains(r.Notes, n => n.Contains("Not placed"));
        Assert.Throws<BusinessException>(() => s.Reports.Run(s.Admin, new ReportParameters { Kind = ReportKind.PutAwayList }));
    }
}
