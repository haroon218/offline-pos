using ClosedXML.Excel;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

/// <summary>Bulk import from the Excel template: what the owner fills in is what ends up in the shop.</summary>
public class ImportTests
{
    private static string FillTemplate(TestShop s, Action<XLWorkbook> fill)
    {
        var path = Path.Combine(s.Folder, Guid.NewGuid().ToString("N") + ".xlsx");
        ImportService.CreateTemplate(path, "CH Aslam Autos");
        using (var wb = new XLWorkbook(path))
        {
            fill(wb);
            wb.Save();
        }
        return path;
    }

    private static void Row(IXLWorksheet ws, int r, params object?[] values)
    {
        for (int c = 0; c < values.Length; c++)
            if (values[c] != null) ws.Cell(r, c + 1).Value = XLCellValue.FromObject(values[c]);
    }

    [Fact]
    public void Template_has_the_sheets_and_headers_the_importer_reads()
    {
        using var s = new TestShop();
        var path = FillTemplate(s, _ => { });
        using var wb = new XLWorkbook(path);
        Assert.True(wb.TryGetWorksheet("How to fill", out _));
        Assert.Equal("Item name *", wb.Worksheet("Items").Cell(1, 2).GetString());
        Assert.Equal("Sale price", wb.Worksheet("Items").Cell(1, 3).GetString());
        Assert.Equal("Name *", wb.Worksheet("Customers").Cell(1, 1).GetString());
        // An empty template imports nothing and reports nothing.
        var p = s.Import.Read(path);
        Assert.Empty(p.Rows);
    }

    [Fact]
    public void Items_customers_and_suppliers_import_with_stock_and_opening_balances()
    {
        using var s = new TestShop();
        var path = FillTemplate(s, wb =>
        {
            var it = wb.Worksheet("Items");
            //        Code    Name                         Sale   Cost  Open   Unit     Category   Barcode          MaxDisc Reorder Notes
            Row(it, 2, "FL01", "Oil Filter (MF-240)",       850,   620,  40,    "pcs",   "Filters", "2200000000015", "10%",  10,     null);
            Row(it, 3, "OL01", "Engine Oil 20W-50 (loose)", 1150,  980,  "7.5", "litre", "Oils",    null,            20,     50,     "loose");
            Row(it, 4, null,   "Bearing 6205",              "1,100", null, 60, null,     null,      null,            null,   null,   null);
            Row(it, 5, null,   "Fan Belt",                  "Rs. 1250", 950, 12, "Piece", "",     null,            "5 %",  null,   null);
            var cu = wb.Worksheet("Customers");
            Row(cu, 2, "Haji Akram", "0301-2233445", "Chak 12", 100000, 18500);
            Row(cu, 3, "Zahid Mechanic", 3341122334, null, null, null);
            var su = wb.Worksheet("Suppliers");
            Row(su, 2, "Punjab Tractor Parts", "0300-4567123", "Tractor Market", 185000);
        });

        var preview = s.Import.Read(path);
        Assert.Equal(7, preview.Rows.Count);
        Assert.All(preview.Rows, r => Assert.Equal(ImportStatus.New, r.Status));
        var result = s.Import.Import(s.Admin, preview);
        Assert.Empty(result.Failed);
        Assert.Equal(4, result.ItemsAdded);
        Assert.Equal(2, result.CustomersAdded);
        Assert.Equal(1, result.SuppliersAdded);
        Assert.Equal(2, result.CategoriesAdded); // Filters, Oils (General already exists)

        var items = s.Catalog.GetItems();
        var filter = items.Single(i => i.Code == "FL01");
        Assert.Equal(40m, filter.StockQty);
        Assert.Equal(40m * 620, filter.StockValue);
        Assert.Equal("2200000000015", filter.Barcode);
        Assert.Equal(DiscountType.Percent, filter.MaxDiscountType);
        Assert.Equal(10m, filter.MaxDiscountValue);
        Assert.Equal(10m, filter.ReorderLevel);

        var oil = items.Single(i => i.Code == "OL01");
        Assert.Equal(7.5m, oil.StockQty);
        Assert.Equal("ltr", oil.Unit!.Symbol);
        Assert.Equal(DiscountType.Fixed, oil.MaxDiscountType);
        Assert.Equal(20m, oil.MaxDiscountValue);

        var bearing = items.Single(i => i.Name == "Bearing 6205");
        Assert.Equal("IT-0001", bearing.Code);
        Assert.Equal(1100m, bearing.SalePrice);
        Assert.Equal("pcs", bearing.Unit!.Symbol);
        Assert.Equal("General", s.Catalog.GetCategories().Single(c => c.Id == bearing.CategoryId).Name);
        Assert.Equal(0m, bearing.StockValue); // no cost given → valued at 0

        var belt = items.Single(i => i.Name == "Fan Belt");
        Assert.Equal("IT-0002", belt.Code);
        Assert.Equal(1250m, belt.SalePrice);
        Assert.Equal(DiscountType.Percent, belt.MaxDiscountType);

        var haji = s.Parties.GetParties(PartyType.Customer).Single(p => p.Name == "Haji Akram");
        Assert.Equal(18500m, haji.Balance);
        Assert.Equal(100000m, haji.CreditLimit);
        Assert.Equal("3341122334", s.Parties.GetParties(PartyType.Customer).Single(p => p.Name == "Zahid Mechanic").Phone);
        Assert.Equal(185000m, s.Parties.GetParties(PartyType.Supplier).Single().Balance);

        // Imported stock sells like any other.
        s.HandShiftTo(s.Admin);
        s.CashSale(s.Admin, (filter.Id, 2));
        Assert.Equal(38m, s.Catalog.GetItem(filter.Id)!.StockQty);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Bad_rows_are_reported_and_skipped_good_rows_still_import()
    {
        using var s = new TestShop();
        var path = FillTemplate(s, wb =>
        {
            var it = wb.Worksheet("Items");
            Row(it, 2, "A1", "Good item", 100, 60, 5);
            Row(it, 3, "A2", null, 100);                          // no name
            Row(it, 4, "A3", "No price");                          // no price
            Row(it, 5, "A4", "Bad price", "abc");
            Row(it, 6, "A1", "Repeated code", 100);
            Row(it, 7, "A6", "Half a piece", 100, 50, 2.5, "pcs"); // fraction of a piece
            Row(it, 8, "A7", "Weird unit", 100, 50, 1, "bucket");
            Row(it, 9, "A8", "Too much discount", 100, 50, 1, "pcs", null, null, "150%");
            Row(it, 10, "A9", "Discount above price", 100, 50, 1, "pcs", null, null, 120);
            Row(it, 11, "B1", "Negative stock", 100, 50, -3);
        });
        var p = s.Import.Read(path);
        Assert.Equal(10, p.Rows.Count);
        Assert.Equal(2, p.Count(ImportStatus.New));
        Assert.Equal(8, p.Count(ImportStatus.Error));
        string Msg(int row) => p.Rows.Single(r => r.RowNo == row).Message;
        Assert.Contains("name is empty", Msg(3));
        Assert.Contains("no sale price yet", Msg(4));
        Assert.Contains("not a number", Msg(5));
        Assert.Contains("repeated", Msg(6));
        Assert.Contains("whole number", Msg(7));
        Assert.Contains("Unknown unit 'bucket'", Msg(8));
        Assert.Contains("100%", Msg(9));
        Assert.Contains("more than the sale price", Msg(10));
        Assert.Contains("negative", Msg(11));

        var r = s.Import.Import(s.Admin, p);
        Assert.Equal(2, r.ItemsAdded);
        Assert.Equal(2, s.Catalog.GetItems().Count);
    }

    [Fact]
    public void Importing_again_updates_prices_but_never_touches_stock()
    {
        using var s = new TestShop();
        var first = FillTemplate(s, wb => Row(wb.Worksheet("Items"), 2, "FL01", "Oil Filter", 850, 620, 40, "pcs", "Filters"));
        s.Import.Import(s.Admin, s.Import.Read(first));
        var id = s.Catalog.GetItems().Single().Id;
        s.HandShiftTo(s.Admin);
        s.CashSale(s.Admin, (id, 5));

        var second = FillTemplate(s, wb =>
        {
            Row(wb.Worksheet("Items"), 2, "fl01", "Oil Filter MF-240", 900, 640, 100, null, "Filters");
            Row(wb.Worksheet("Customers"), 2, "Haji Akram", null, null, null, 500);
        });
        s.Import.Import(s.Admin, s.Import.Read(first)); // the same file again is a harmless update
        var p = s.Import.Read(second);
        var row = p.Rows.Single(r => r.Sheet == "Items");
        Assert.Equal(ImportStatus.Update, row.Status);
        Assert.Contains("opening stock ignored", row.Message);
        s.Import.Import(s.Admin, p);

        var item = s.Catalog.GetItem(id)!;
        Assert.Equal("Oil Filter MF-240", item.Name);
        Assert.Equal(900m, item.SalePrice);
        Assert.Equal(35m, item.StockQty); // 40 - 5 sold; the 100 in the file is ignored
        Assert.Single(s.Catalog.GetItems());

        // Customers already in the program are skipped, not duplicated.
        var again = s.Import.Read(second);
        Assert.Equal(ImportStatus.Skip, again.Rows.Single(r => r.Sheet == "Customers").Status);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Unit_change_of_an_item_with_stock_is_refused_in_import()
    {
        using var s = new TestShop();
        var first = FillTemplate(s, wb => Row(wb.Worksheet("Items"), 2, "W1", "Washers", 900, 650, 10, "box"));
        s.Import.Import(s.Admin, s.Import.Read(first));
        var second = FillTemplate(s, wb => Row(wb.Worksheet("Items"), 2, "W1", "Washers", 10, 7, null, "pcs"));
        var p = s.Import.Read(second);
        Assert.Equal(ImportStatus.Error, p.Rows.Single().Status);
        Assert.Contains("Unit change", p.Rows.Single().Message);
    }

    [Fact]
    public void Cashier_cannot_import_and_non_excel_files_give_a_clear_message()
    {
        using var s = new TestShop();
        var path = FillTemplate(s, wb => Row(wb.Worksheet("Items"), 2, "A1", "Item", 100));
        Assert.Throws<BusinessException>(() => s.Import.Import(s.Cashier, s.Import.Read(path)));
        var txt = Path.Combine(s.Folder, "notes.xlsx");
        File.WriteAllText(txt, "not a workbook");
        var ex = Assert.Throws<BusinessException>(() => s.Import.Read(txt));
        Assert.Contains("not an Excel file", ex.Message);
    }

    [Fact]
    public void Amount_in_words_uses_lakh_and_crore()
    {
        Assert.Equal("Rupees One Lakh Twenty Five Thousand Four Hundred Fifty Only", AmountWords.Rupees(125450));
        Assert.Equal("Rupees Two Crore Five Lakh Only", AmountWords.Rupees(20500000));
        Assert.Equal("Rupees Eight Hundred Fifty and Fifty Paisa Only", AmountWords.Rupees(850.50m));
        Assert.Equal("Rupees Zero Only", AmountWords.Rupees(0));
        Assert.Equal("Rupees Nineteen Only", AmountWords.Rupees(19));
    }
}
