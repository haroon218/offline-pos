using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

public enum ImportStatus { New, Update, Skip, Error }

public sealed class ImportRow
{
    public string Sheet { get; init; } = "";
    public int RowNo { get; init; }
    public ImportStatus Status { get; set; }
    public string Message { get; set; } = "";
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Detail { get; set; } = "";
    public string StatusText => Status switch
    {
        ImportStatus.New => "New",
        ImportStatus.Update => "Update",
        ImportStatus.Skip => "Skip",
        _ => "Error"
    };

    // Parsed values
    internal ItemInput? Item;
    internal string CategoryName = "";
    internal Party? Party;
    internal decimal Opening;
}

public sealed class ImportPreview
{
    public List<ImportRow> Rows { get; } = new();
    public int Count(ImportStatus s) => Rows.Count(r => r.Status == s);
    public int ToImport => Rows.Count(r => r.Status is ImportStatus.New or ImportStatus.Update);
}

public sealed class ImportResult
{
    public int ItemsAdded { get; set; }
    public int ItemsUpdated { get; set; }
    public int CustomersAdded { get; set; }
    public int SuppliersAdded { get; set; }
    public int CategoriesAdded { get; set; }
    public List<string> Failed { get; } = new();
}

/// <summary>
/// Bulk import of items, customers and suppliers from the Excel template. Read first (preview with a status for
/// every row), then import the rows that are valid. Existing items (same code) are updated; their stock is not touched.
/// </summary>
public sealed class ImportService
{
    public const string ItemsSheet = "Items";
    public const string CustomersSheet = "Customers";
    public const string SuppliersSheet = "Suppliers";

    private static readonly string[] ItemHeaders =
        { "Code", "Item name *", "Sale price", "Cost price", "Opening stock", "Unit", "Category", "Barcode", "Max discount", "Low stock alert at", "Notes", "Shelf", "Row", "Cabin" };
    private static readonly string[] CustomerHeaders = { "Name *", "Phone", "Address", "Credit limit", "Opening balance (they owe us)" };
    private static readonly string[] SupplierHeaders = { "Name *", "Phone", "Address", "Opening balance (we owe them)" };

    /// <summary>Common ways people write units, mapped to the unit symbols in the program.</summary>
    private static readonly Dictionary<string, string> UnitAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pcs"] = "pcs", ["pc"] = "pcs", ["piece"] = "pcs", ["pieces"] = "pcs", ["nos"] = "pcs", ["no"] = "pcs", ["number"] = "pcs", ["adad"] = "pcs", ["qty"] = "pcs",
        ["kg"] = "kg", ["kgs"] = "kg", ["kilo"] = "kg", ["kilogram"] = "kg",
        ["g"] = "g", ["gm"] = "g", ["gram"] = "g", ["grams"] = "g",
        ["ltr"] = "ltr", ["l"] = "ltr", ["lt"] = "ltr", ["litre"] = "ltr", ["liter"] = "ltr", ["litres"] = "ltr", ["liters"] = "ltr",
        ["m"] = "m", ["meter"] = "m", ["metre"] = "m", ["meters"] = "m", ["metres"] = "m", ["mtr"] = "m",
        ["box"] = "box", ["boxes"] = "box", ["carton"] = "box", ["ctn"] = "box",
        ["dz"] = "dz", ["dozen"] = "dz", ["doz"] = "dz",
        ["pack"] = "pack", ["pkt"] = "pack", ["packet"] = "pack",
        ["set"] = "set", ["sets"] = "set", ["kit"] = "set",
        ["pair"] = "pair", ["pairs"] = "pair", ["jora"] = "pair",
    };

    private readonly Database _db;
    private readonly CatalogService _catalog;
    private readonly PartyService _parties;

    public ImportService(Database db, CatalogService catalog, PartyService parties)
    {
        _db = db;
        _catalog = catalog;
        _parties = parties;
    }

    // =====================================================================
    // Template
    // =====================================================================
    public static void CreateTemplate(string path, string shopName = "")
    {
        using var wb = new XLWorkbook();
        var dark = XLColor.FromHtml("#1D2939");
        var accent = XLColor.FromHtml("#F5A524");
        var soft = XLColor.FromHtml("#FFF3DC");

        // ---- Instructions ----
        var ins = wb.Worksheets.Add("How to fill");
        ins.ShowGridLines = false;
        ins.Column(1).Width = 3;
        ins.Column(2).Width = 26;
        ins.Column(3).Width = 92;
        ins.Cell(2, 2).Value = (string.IsNullOrWhiteSpace(shopName) ? "" : shopName.ToUpperInvariant() + "  ·  ") + "STOCK & CUSTOMER IMPORT SHEET";
        ins.Cell(2, 2).Style.Font.SetBold().Font.SetFontSize(16).Font.SetFontColor(dark);
        ins.Range(3, 2, 3, 3).Style.Border.SetBottomBorder(XLBorderStyleValues.Thick).Border.SetBottomBorderColor(accent);
        var lines = new (string, string)[]
        {
            ("1. Items", "One row per item. Only Item name is required. Leave the rest empty if you don't know them."),
            ("Code", "Your own short code (e.g. FL01). Leave empty and the program makes one (IT-0001, IT-0002 ...). Must not repeat."),
            ("Sale price / Cost price", "Numbers only, in rupees (e.g. 850). Cost price is used for profit; if empty, it is taken as 0. No sale price yet? Leave it empty: it is asked the first time the item is sold."),
            ("Opening stock", "How many you have in the shop today (e.g. 25 or 7.5 for litres / kg / metres)."),
            ("Unit", "pcs, kg, g, ltr, m, box, dz, pack, set or pair. 'piece', 'litre', 'meter', 'dozen' also work. Empty = pcs."),
            ("Category", "Optional. Any name you like (Filters, Oils ...). Empty = General. New names are created automatically."),
            ("Barcode", "Optional. Scan the product barcode into this cell, or leave empty and print labels from the program later."),
            ("Max discount", "Optional. Empty = any discount allowed. To limit it write 10% or 200 (rupees per unit). Write 0 for no discount."),
            ("Low stock alert at", "Optional. Warn when stock falls to this number."),
            ("Shelf / Row / Cabin", "Optional. Where the item is kept in the shop (e.g. Shelf A, Row 3, Cabin 12). The cashier sees it when searching. Max 20 letters each. Empty on update = keep the old place."),
            ("2. Customers", "Optional. Customers who buy on credit. Opening balance = what they owe you today."),
            ("3. Suppliers", "Optional. Opening balance = what you owe the supplier today."),
            ("Importing", "In the program: Items → Import from Excel → choose this file. You see every row first; nothing is saved until you click Import."),
            ("Again later", "You can import the same file again: items with the same code are updated (name, prices, category). Stock is never changed by an update."),
        };
        int r = 5;
        foreach (var (k, v) in lines)
        {
            ins.Cell(r, 2).Value = k;
            ins.Cell(r, 3).Value = v;
            ins.Cell(r, 2).Style.Font.SetBold();
            if (k.StartsWith("1.") || k.StartsWith("2.") || k.StartsWith("3.") || k == "Importing")
                ins.Range(r, 2, r, 3).Style.Fill.SetBackgroundColor(soft);
            ins.Cell(r, 3).Style.Alignment.SetWrapText();
            r++;
        }
        r += 1;
        ins.Cell(r, 2).Value = "Example item rows";
        ins.Cell(r, 2).Style.Font.SetBold().Font.SetFontSize(12);
        r++;
        var ex = new object[][]
        {
            new object[] { "FL01", "Oil Filter (MF-240)", 850, 620, 40, "pcs", "Filters", "", "10%", 10, "", "A", 2, 5 },
            new object[] { "OL01", "Engine Oil 20W-50 (loose)", 1150, 980, 200, "ltr", "Oils", "", 20, 50, "", "Oil rack", "", "" },
            new object[] { "", "Bearing 6205", 650, 480, 60, "", "", "", "", "", "", "", "", "" },
        };
        for (int c = 0; c < ItemHeaders.Length; c++) ins.Cell(r, 2 + c).Value = ItemHeaders[c];
        ins.Range(r, 2, r, 1 + ItemHeaders.Length).Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(dark);
        foreach (var row in ex)
        {
            r++;
            for (int c = 0; c < row.Length; c++) ins.Cell(r, 2 + c).Value = XLCellValue.FromObject(row[c]);
        }
        for (int c = 4; c <= 1 + ItemHeaders.Length; c++) if (ins.Column(c).Width < 14) ins.Column(c).Width = 14;

        // ---- Data sheets ----
        IXLWorksheet Sheet(string name, string[] headers, double[] widths, string note)
        {
            var ws = wb.Worksheets.Add(name);
            for (int c = 0; c < headers.Length; c++)
            {
                var cell = ws.Cell(1, c + 1);
                cell.Value = headers[c];
                ws.Column(c + 1).Width = widths[c];
            }
            var head = ws.Range(1, 1, 1, headers.Length);
            head.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(dark)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center).Alignment.SetWrapText();
            ws.Row(1).Height = 30;
            ws.SheetView.FreezeRows(1);
            ws.Cell(1, 1).CreateComment().AddText(note);
            // Light banding for 500 rows so the sheet is easy to fill on a laptop.
            for (int i = 3; i <= 501; i += 2) ws.Range(i, 1, i, headers.Length).Style.Fill.SetBackgroundColor(XLColor.FromHtml("#F9FAFB"));
            return ws;
        }
        var items = Sheet(ItemsSheet, ItemHeaders, new double[] { 12, 38, 13, 13, 14, 10, 20, 18, 14, 14, 24, 12, 10, 10 },
            "Only 'Item name' is required. See the 'How to fill' sheet.");
        var units = string.Join(",", new[] { "pcs", "kg", "g", "ltr", "m", "box", "dz", "pack", "set", "pair" });
        var unitList = items.Range("F2:F2000").CreateDataValidation();
        unitList.List("\"" + units + "\"");
        unitList.ErrorStyle = XLErrorStyle.Information; // other spellings (piece, litre ...) are still allowed
        unitList.ShowErrorMessage = false;
        items.Range("C2:E2000").Style.NumberFormat.Format = "#,##0.##";
        items.Range("H2:H2000").Style.NumberFormat.Format = "@"; // keep leading zeros of barcodes
        items.Range("A2:A2000").Style.NumberFormat.Format = "@";
        Sheet(CustomersSheet, CustomerHeaders, new double[] { 32, 18, 32, 14, 20 }, "Opening balance = what the customer owes you today.");
        Sheet(SuppliersSheet, SupplierHeaders, new double[] { 34, 18, 32, 20 }, "Opening balance = what you owe the supplier today.");
        wb.Worksheet(ItemsSheet).SetTabActive();
        wb.Worksheet("How to fill").SetTabColor(accent);
        wb.SaveAs(path);
    }

    // =====================================================================
    // Read + validate
    // =====================================================================
    public ImportPreview Read(string path)
    {
        var preview = new ImportPreview();
        XLWorkbook wb;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            wb = new XLWorkbook(fs);
        }
        catch (IOException)
        {
            throw new BusinessException("The file is open in another program or cannot be read. Close it in Excel and try again.");
        }
        catch (Exception)
        {
            throw new BusinessException("This is not an Excel file (.xlsx). Save it from Excel as 'Excel Workbook' and try again.");
        }
        using (wb)
        {
            bool any = false;
            if (wb.TryGetWorksheet(ItemsSheet, out var items)) { any = true; ReadItems(items, preview); }
            if (wb.TryGetWorksheet(CustomersSheet, out var cust)) { any = true; ReadParties(cust, PartyType.Customer, preview); }
            if (wb.TryGetWorksheet(SuppliersSheet, out var sup)) { any = true; ReadParties(sup, PartyType.Supplier, preview); }
            if (!any) throw new BusinessException("No 'Items', 'Customers' or 'Suppliers' sheet was found. Use the import template.");
        }
        return preview;
    }

    private static Dictionary<string, int> HeaderMap(IXLWorksheet ws)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var last = ws.Row(1).LastCellUsed()?.Address.ColumnNumber ?? 0;
        for (int c = 1; c <= last; c++)
        {
            var h = ws.Cell(1, c).GetString().Replace("*", "").Trim();
            if (h.Length > 0 && !map.ContainsKey(h)) map[h] = c;
        }
        return map;
    }

    private static string Text(IXLWorksheet ws, int row, Dictionary<string, int> map, string header)
    {
        if (!map.TryGetValue(header, out var c)) return "";
        var cell = ws.Cell(row, c);
        // Numbers typed into text columns (codes, barcodes, phones) must not turn into 1.23E+12.
        if (cell.DataType == XLDataType.Number) return cell.GetDouble().ToString("0.############", CultureInfo.InvariantCulture);
        return cell.GetFormattedString().Trim();
    }

    /// <summary>Parses a number that may contain commas, "Rs" or spaces. Empty → null.</summary>
    private static bool Number(IXLWorksheet ws, int row, Dictionary<string, int> map, string header, out decimal? value, out string raw)
    {
        value = null;
        raw = "";
        if (!map.TryGetValue(header, out var c)) return true;
        var cell = ws.Cell(row, c);
        if (cell.IsEmpty()) return true;
        if (cell.DataType == XLDataType.Number) { value = (decimal)cell.GetDouble(); raw = value.Value.ToString(CultureInfo.InvariantCulture); return true; }
        raw = cell.GetString().Trim();
        var cleaned = raw.Replace(",", "").Replace("Rs.", "", StringComparison.OrdinalIgnoreCase).Replace("Rs", "", StringComparison.OrdinalIgnoreCase).Replace("/-", "").Trim();
        if (cleaned.Length == 0) return true;
        if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) { value = d; return true; }
        return false;
    }

    private static bool RowEmpty(IXLWorksheet ws, int row, int cols)
    {
        for (int c = 1; c <= cols; c++) if (!ws.Cell(row, c).IsEmpty() && ws.Cell(row, c).GetString().Trim().Length > 0) return false;
        return true;
    }

    private void ReadItems(IXLWorksheet ws, ImportPreview preview)
    {
        var map = HeaderMap(ws);
        if (!map.ContainsKey("Item name"))
            throw new BusinessException("The Items sheet must have the column 'Item name' in row 1. Use the import template.");
        using var db = _db.Create();
        var units = db.Units.AsNoTracking().Where(u => u.IsActive).ToList();
        var existing = db.Items.AsNoTracking().Include(i => i.Unit).ToList();
        var byCode = existing.ToDictionary(i => i.Code, StringComparer.OrdinalIgnoreCase);
        var cats = db.Categories.AsNoTracking().ToList();
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenBarcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int nextAuto = 1;
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 1;
        var cols = map.Values.DefaultIfEmpty(1).Max();

        for (int r = 2; r <= lastRow; r++)
        {
            if (RowEmpty(ws, r, cols)) continue;
            var row = new ImportRow { Sheet = ItemsSheet, RowNo = r };
            preview.Rows.Add(row);
            var errors = new List<string>();
            var notes = new List<string>();

            var code = Text(ws, r, map, "Code");
            var name = Text(ws, r, map, "Item name");
            row.Name = name;
            if (name.Length == 0) errors.Add("Item name is empty");
            if (!Number(ws, r, map, "Sale price", out var sale, out var sraw)) errors.Add($"Sale price '{sraw}' is not a number");
            else if (sale < 0) errors.Add("Sale price cannot be negative");
            if (!Number(ws, r, map, "Cost price", out var cost, out var craw)) errors.Add($"Cost price '{craw}' is not a number");
            else if (cost < 0) errors.Add("Cost price cannot be negative");
            if (!Number(ws, r, map, "Opening stock", out var qty, out var qraw)) errors.Add($"Opening stock '{qraw}' is not a number");
            else if (qty < 0) errors.Add("Opening stock cannot be negative");
            if (!Number(ws, r, map, "Low stock alert at", out var reorder, out var rraw)) errors.Add($"Low stock alert '{rraw}' is not a number");

            // Unit
            var unitText = Text(ws, r, map, "Unit");
            Unit? unit = null;
            var symbol = unitText.Length == 0 ? "pcs" : UnitAliases.TryGetValue(unitText.TrimEnd('.'), out var al) ? al : unitText;
            unit = units.FirstOrDefault(u => string.Equals(u.Symbol, symbol, StringComparison.OrdinalIgnoreCase) || string.Equals(u.Name, symbol, StringComparison.OrdinalIgnoreCase));
            if (unit == null) errors.Add($"Unknown unit '{unitText}' (use {string.Join(", ", units.Select(u => u.Symbol))})");
            else if (qty is { } q && !unit.AllowDecimal && q != decimal.Truncate(q)) errors.Add($"Opening stock {q:0.###} must be a whole number for unit {unit.Symbol}");

            // Discount: "10%" = percent, "200" = rupees per unit
            var discText = Text(ws, r, map, "Max discount").Replace(" ", "");
            // Empty = keep what an existing item has; a new item allows any discount.
            var dtype = DiscountType.Unlimited;
            decimal dval = 0;
            if (discText.Equals("none", StringComparison.OrdinalIgnoreCase) || discText.Equals("no", StringComparison.OrdinalIgnoreCase))
                dtype = DiscountType.None;
            else if (discText.Length > 0 && !discText.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                bool pct = discText.EndsWith("%");
                var num = discText.TrimEnd('%').Replace(",", "").Replace("Rs", "", StringComparison.OrdinalIgnoreCase);
                if (map.TryGetValue("Max discount", out var dc) && ws.Cell(r, dc).DataType == XLDataType.Number && ws.Cell(r, dc).Style.NumberFormat.Format.Contains('%'))
                {
                    pct = true;
                    num = (ws.Cell(r, dc).GetDouble() * 100).ToString(CultureInfo.InvariantCulture);
                }
                if (!decimal.TryParse(num, NumberStyles.Number, CultureInfo.InvariantCulture, out dval) || dval < 0) errors.Add($"Max discount '{discText}' is not valid (write 10% or 200)");
                else if (dval == 0) dtype = DiscountType.None;
                else
                {
                    dtype = pct ? DiscountType.Percent : DiscountType.Fixed;
                    if (pct && dval > 100) errors.Add("Max discount cannot be more than 100%");
                    if (!pct && sale is > 0 && dval > sale) errors.Add("Max discount cannot be more than the sale price");
                }
            }

            // Place in the shop: empty cell = keep what the item already has.
            string? Place(string header)
            {
                var t = Text(ws, r, map, header);
                try { return ShopLocation.Clean(t, header); }
                catch (BusinessException ex) { errors.Add(ex.Message); return null; }
            }
            var shelf = Place("Shelf");
            var rowPart = Place("Row");
            var cabin = Place("Cabin");

            var barcode = Text(ws, r, map, "Barcode");
            if (barcode.Length > 0 && !seenBarcodes.Add(barcode)) errors.Add($"Barcode {barcode} is repeated in the file");

            // Code: existing → update, empty → automatic
            Item? match = null;
            if (code.Length == 0)
            {
                // Same name as an existing item without a code in the file: treat as that item.
                match = existing.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
                if (match != null) code = match.Code;
                else
                {
                    do code = $"IT-{nextAuto++:0000}"; while (byCode.ContainsKey(code) || seenCodes.Contains(code));
                    notes.Add("code made automatically");
                }
            }
            else match = byCode.GetValueOrDefault(code);
            if (!seenCodes.Add(code)) errors.Add($"Code {code} is repeated in the file");
            if (match == null && existing.Any(i => string.Equals(i.Barcode, code, StringComparison.OrdinalIgnoreCase))) errors.Add($"Code {code} is already another item's barcode");
            if (barcode.Length > 0 && existing.Any(i => i.Id != (match?.Id ?? 0) && (string.Equals(i.Barcode, barcode, StringComparison.OrdinalIgnoreCase) || string.Equals(i.Code, barcode, StringComparison.OrdinalIgnoreCase))))
                errors.Add($"Barcode {barcode} is already used by another item");

            var catName = Text(ws, r, map, "Category");
            if (catName.Length == 0) catName = match != null ? cats.FirstOrDefault(c => c.Id == match.CategoryId)?.Name ?? "General" : "General";
            if (!cats.Any(c => string.Equals(c.Name, catName, StringComparison.OrdinalIgnoreCase))) notes.Add($"new category {catName}");

            if (match != null)
            {
                if (unit != null && match.UnitId != unit.Id && map.ContainsKey("Unit") && unitText.Length > 0)
                {
                    if (match.StockQty != 0 || db.StockMovements.Any(m => m.ItemId == match.Id))
                        errors.Add($"Unit change {match.Unit?.Symbol} → {unit.Symbol}: do this in the item screen (it asks how many {unit.Symbol} make one {match.Unit?.Symbol})");
                }
                if (qty is > 0) notes.Add("opening stock ignored (item already exists; use Purchases or Stock adjustment)");
            }

            if (match != null)
            {
                if (discText.Length == 0) { dtype = match.MaxDiscountType; dval = match.MaxDiscountValue; }
                sale ??= match.SalePrice;
            }
            if ((sale ?? 0) == 0) notes.Add("no sale price yet: asked at the first sale");

            row.Key = code;
            row.Detail = $"{sale ?? 0:N2}" + (unit != null ? $" / {unit.Symbol}" : "") + (qty is > 0 && match == null ? $"  ·  stock {qty:0.###}" : "") + $"  ·  {catName}";
            var place = ShopLocation.Format(shelf ?? match?.Shelf, rowPart ?? match?.Row, cabin ?? match?.Cabin);
            if (place.Length > 0) row.Detail += "  ·  " + place;
            if (errors.Count > 0)
            {
                row.Status = ImportStatus.Error;
                row.Message = string.Join("; ", errors);
                continue;
            }
            row.Status = match == null ? ImportStatus.New : ImportStatus.Update;
            row.Message = string.Join("; ", notes);
            row.CategoryName = catName;
            row.Item = new ItemInput
            {
                Id = match?.Id ?? 0, Code = code, Name = name, Barcode = barcode.Length > 0 ? barcode : match?.Barcode,
                SalePrice = sale ?? 0, CostPrice = cost ?? match?.LastPurchaseCost ?? 0,
                UnitId = (match != null && (unitText.Length == 0 || !map.ContainsKey("Unit"))) ? match.UnitId : unit!.Id,
                MaxDiscountType = dtype, MaxDiscountValue = dval, ReorderLevel = reorder ?? match?.ReorderLevel ?? 0,
                Notes = map.ContainsKey("Notes") ? NullIfEmpty(Text(ws, r, map, "Notes")) ?? match?.Notes : match?.Notes,
                IsActive = true, OpeningQty = match == null ? qty ?? 0 : 0,
                Shelf = shelf ?? match?.Shelf, Row = rowPart ?? match?.Row, Cabin = cabin ?? match?.Cabin
            };
        }
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;

    private void ReadParties(IXLWorksheet ws, PartyType type, ImportPreview preview)
    {
        var map = HeaderMap(ws);
        if (!map.ContainsKey("Name")) return;
        using var db = _db.Create();
        var existing = db.Parties.AsNoTracking().Where(p => p.Type == type).Select(p => p.Name).ToList()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var balanceHeader = map.Keys.FirstOrDefault(k => k.StartsWith("Opening balance", StringComparison.OrdinalIgnoreCase)) ?? "Opening balance";
        var lastRow = ws.LastRowUsed()?.RowNumber() ?? 1;
        var cols = map.Values.DefaultIfEmpty(1).Max();
        var sheet = type == PartyType.Customer ? CustomersSheet : SuppliersSheet;
        for (int r = 2; r <= lastRow; r++)
        {
            if (RowEmpty(ws, r, cols)) continue;
            var row = new ImportRow { Sheet = sheet, RowNo = r };
            preview.Rows.Add(row);
            var name = Text(ws, r, map, "Name");
            row.Name = name;
            row.Key = Text(ws, r, map, "Phone");
            var errors = new List<string>();
            if (name.Length == 0) errors.Add("Name is empty");
            if (!Number(ws, r, map, "Credit limit", out var limit, out var lraw)) errors.Add($"Credit limit '{lraw}' is not a number");
            else if (limit < 0) errors.Add("Credit limit cannot be negative");
            if (!Number(ws, r, map, balanceHeader, out var opening, out var oraw)) errors.Add($"Opening balance '{oraw}' is not a number");
            if (name.Length > 0 && !seen.Add(name)) errors.Add("Name is repeated in the file");
            row.Detail = (opening is { } o && o != 0 ? $"opening {o:N2}" : "") + (limit is > 0 ? $"  ·  limit {limit:N2}" : "");
            if (errors.Count > 0) { row.Status = ImportStatus.Error; row.Message = string.Join("; ", errors); continue; }
            if (existing.Contains(name)) { row.Status = ImportStatus.Skip; row.Message = "already in the program"; continue; }
            row.Status = ImportStatus.New;
            row.Opening = opening ?? 0;
            row.Party = new Party
            {
                Type = type, Name = name, Phone = NullIfEmpty(row.Key), Address = NullIfEmpty(Text(ws, r, map, "Address")), CreditLimit = limit ?? 0, IsActive = true
            };
        }
    }

    // =====================================================================
    // Import
    // =====================================================================
    public ImportResult Import(Actor actor, ImportPreview preview)
    {
        actor.Demand(Permission.ManageItems);
        actor.Demand(Permission.ManageParties);
        var result = new ImportResult();
        var cats = _catalog.GetCategories(includeInactive: true).ToDictionary(c => c.Name, c => c.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var row in preview.Rows.Where(r => r.Status is ImportStatus.New or ImportStatus.Update))
        {
            try
            {
                if (row.Item != null)
                {
                    if (!cats.TryGetValue(row.CategoryName, out var catId))
                    {
                        catId = _catalog.SaveCategory(actor, new Category { Name = row.CategoryName }).Id;
                        cats[row.CategoryName] = catId;
                        result.CategoriesAdded++;
                    }
                    row.Item.CategoryId = catId;
                    _catalog.SaveItem(actor, row.Item);
                    if (row.Status == ImportStatus.New) result.ItemsAdded++; else result.ItemsUpdated++;
                }
                else if (row.Party != null)
                {
                    _parties.SaveParty(actor, row.Party, row.Opening);
                    if (row.Party.Type == PartyType.Customer) result.CustomersAdded++; else result.SuppliersAdded++;
                }
            }
            catch (BusinessException ex)
            {
                result.Failed.Add($"{row.Sheet} row {row.RowNo} ({row.Name}): {ex.Message}");
            }
        }
        return result;
    }
}
