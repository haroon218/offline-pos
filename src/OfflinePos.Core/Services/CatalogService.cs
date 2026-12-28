using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

public sealed class ItemInput
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string? Barcode { get; set; }
    public string Name { get; set; } = "";
    public int CategoryId { get; set; }
    public int UnitId { get; set; }
    public decimal SalePrice { get; set; }
    public decimal CostPrice { get; set; }
    public DiscountType MaxDiscountType { get; set; } = DiscountType.Unlimited;
    public decimal MaxDiscountValue { get; set; }
    public decimal ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public string? Shelf { get; set; }
    public string? Row { get; set; }
    public string? Cabin { get; set; }
    /// <summary>Only used when creating an item.</summary>
    public decimal OpeningQty { get; set; }
    /// <summary>
    /// When the unit of an item that already has stock or history is changed: how many NEW units one OLD unit equals
    /// (e.g. box → pcs with 12 per box = 12). Stock is converted, its value stays the same. Use 1 to just correct a wrong unit.
    /// </summary>
    public decimal UnitFactor { get; set; } = 1;
}

public sealed class CatalogService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public CatalogService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    // ---------------- Units ----------------
    public List<Unit> GetUnits(bool includeInactive = false)
    {
        using var db = _db.Create();
        return db.Units.AsNoTracking().Where(u => includeInactive || u.IsActive).OrderBy(u => u.Name).ToList();
    }

    public Unit SaveUnit(Actor actor, Unit input)
    {
        actor.Demand(Permission.ManageItems);
        var name = input.Name.Trim();
        if (name.Length == 0) throw new BusinessException("Unit name is required.");
        if (string.IsNullOrWhiteSpace(input.Symbol)) throw new BusinessException("Unit symbol is required.");
        using var db = _db.Create();
        if (db.Units.Any(u => u.Name == name && u.Id != input.Id)) throw new BusinessException("A unit with this name already exists.");
        Unit unit;
        if (input.Id == 0)
        {
            unit = new Unit();
            db.Units.Add(unit);
        }
        else
        {
            unit = db.Units.Find(input.Id) ?? throw new BusinessException("Unit not found.");
            if (unit.AllowDecimal && !input.AllowDecimal)
            {
                var hasFraction = db.Items.Where(i => i.UnitId == unit.Id).AsEnumerable().Any(i => i.StockQty != decimal.Truncate(i.StockQty));
                if (hasFraction) throw new BusinessException("Some items in this unit have fractional stock. Decimal quantities cannot be turned off.");
            }
        }
        unit.Name = name;
        unit.Symbol = input.Symbol.Trim();
        unit.AllowDecimal = input.AllowDecimal;
        unit.IsActive = input.IsActive;
        db.SaveChanges();
        return unit;
    }

    // ---------------- Categories ----------------
    public List<Category> GetCategories(bool includeInactive = false)
    {
        using var db = _db.Create();
        return db.Categories.AsNoTracking().Where(c => includeInactive || c.IsActive).OrderBy(c => c.Name).ToList();
    }

    public Category SaveCategory(Actor actor, Category input)
    {
        actor.Demand(Permission.ManageItems);
        var name = input.Name.Trim();
        if (name.Length == 0) throw new BusinessException("Category name is required.");
        using var db = _db.Create();
        if (db.Categories.Any(c => c.Name == name && c.Id != input.Id)) throw new BusinessException("A category with this name already exists.");
        Category cat;
        if (input.Id == 0)
        {
            cat = new Category();
            db.Categories.Add(cat);
        }
        else cat = db.Categories.Find(input.Id) ?? throw new BusinessException("Category not found.");
        cat.Name = name;
        cat.Description = input.Description?.Trim();
        cat.IsActive = input.IsActive;
        db.SaveChanges();
        return cat;
    }

    // ---------------- Items ----------------
    public List<Item> GetItems(string? search = null, int? categoryId = null, bool includeInactive = false, bool lowStockOnly = false)
    {
        using var db = _db.Create();
        var q = db.Items.AsNoTracking().Include(i => i.Category).Include(i => i.Unit).AsQueryable();
        if (!includeInactive) q = q.Where(i => i.IsActive);
        if (categoryId != null) q = q.Where(i => i.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = $"%{search.Trim()}%";
            q = q.Where(i => EF.Functions.Like(i.Name, t) || EF.Functions.Like(i.Code, t) || (i.Barcode != null && EF.Functions.Like(i.Barcode, t))
                             || (i.Shelf != null && EF.Functions.Like(i.Shelf, t)));
        }
        var list = q.OrderBy(i => i.Name).ToList();
        if (lowStockOnly) list = list.Where(i => i.IsLowStock).ToList();
        return list;
    }

    /// <summary>
    /// Choices for the place drop-downs: every shelf of the shop layout plus shelves already used on items; with a
    /// shelf chosen, its rows 1..n and cabins 1..n from the layout, plus rows / cabins already used on that shelf.
    /// </summary>
    public (List<string> Shelves, List<string> Rows, List<string> Cabins) GetLocationParts(string? shelf = null)
    {
        using var db = _db.Create();
        var layout = db.ShopShelves.AsNoTracking().Where(x => x.IsActive).ToList();
        var used = db.Items.AsNoTracking().Where(i => i.Shelf != null || i.Row != null || i.Cabin != null)
            .Select(i => new { i.Shelf, i.Row, i.Cabin }).ToList();
        List<string> Distinct(IEnumerable<string?> v) => v.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, ShopLocation.PartOrder).ToList();
        var shelves = Distinct(layout.Select(x => x.Name).Concat(used.Select(u => u.Shelf)));
        var key = shelf?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            // No shelf chosen yet: everything any shelf offers.
            var maxRows = layout.Select(x => x.Rows).DefaultIfEmpty(0).Max();
            var maxCabins = layout.Select(x => x.Cabins).DefaultIfEmpty(0).Max();
            return (shelves,
                Distinct(Enumerable.Range(1, maxRows).Select(n => n.ToString()).Concat(used.Select(u => u.Row))),
                Distinct(Enumerable.Range(1, maxCabins).Select(n => n.ToString()).Concat(used.Select(u => u.Cabin))));
        }
        var def = layout.FirstOrDefault(x => string.Equals(x.Name, key, StringComparison.OrdinalIgnoreCase));
        var onShelf = used.Where(u => string.Equals(u.Shelf?.Trim(), key, StringComparison.OrdinalIgnoreCase)).ToList();
        return (shelves,
            Distinct(Enumerable.Range(1, def?.Rows ?? 0).Select(n => n.ToString()).Concat(onShelf.Select(u => u.Row))),
            Distinct(Enumerable.Range(1, def?.Cabins ?? 0).Select(n => n.ToString()).Concat(onShelf.Select(u => u.Cabin))));
    }

    // ---------------- Shop layout (shelves) ----------------
    public List<ShopShelf> GetShopShelves(bool includeInactive = false)
    {
        using var db = _db.Create();
        var list = db.ShopShelves.AsNoTracking().Where(x => includeInactive || x.IsActive).ToList();
        return list.OrderBy(x => x.Name, ShopLocation.PartOrder).ToList();
    }

    private static void CheckLayout(int rows, int cabins)
    {
        if (rows is < 0 or > 50) throw new BusinessException("Rows must be between 0 and 50.");
        if (cabins is < 0 or > 200) throw new BusinessException("Cabins per row must be between 0 and 200.");
    }

    /// <summary>
    /// Adds or edits one shelf. Renaming a shelf also moves every item on it to the new name, so nothing is lost.
    /// </summary>
    public ShopShelf SaveShopShelf(Actor actor, ShopShelf input)
    {
        actor.Demand(Permission.ManageItems);
        var name = ShopLocation.Clean(input.Name, "Shelf") ?? throw new BusinessException("Shelf name is required.");
        CheckLayout(input.Rows, input.Cabins);
        using var db = _db.Create();
        if (db.ShopShelves.Any(x => x.Name == name && x.Id != input.Id)) throw new BusinessException($"Shelf {name} already exists.");
        var now = _clock.Now;
        ShopShelf shelf;
        if (input.Id == 0)
        {
            shelf = new ShopShelf();
            db.ShopShelves.Add(shelf);
            Ledger.Audit(db, actor.UserId, "ShelfAdded", $"Shelf {name}: {input.Rows} rows, {input.Cabins} cabins per row", now);
        }
        else
        {
            shelf = db.ShopShelves.Find(input.Id) ?? throw new BusinessException("Shelf not found.");
            if (!string.Equals(shelf.Name, name, StringComparison.Ordinal))
            {
                var old = shelf.Name;
                var moved = db.Items.Where(i => i.Shelf == old).ToList();
                foreach (var i in moved) i.Shelf = name;
                Ledger.Audit(db, actor.UserId, "ShelfRenamed", $"Shelf {old} → {name} ({moved.Count} items moved)", now);
            }
        }
        shelf.Name = name;
        shelf.Rows = input.Rows;
        shelf.Cabins = input.Cabins;
        shelf.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        shelf.IsActive = input.IsActive;
        db.SaveChanges();
        return shelf;
    }

    /// <summary>
    /// Quick set-up: adds many shelves at once ("A-H", "1-10", "A, B, Oil rack") with the same rows and cabins.
    /// Shelves that already exist are left as they are. Returns how many were added and which were skipped.
    /// </summary>
    public (int Added, List<string> Skipped) AddShopShelves(Actor actor, string names, int rows, int cabins)
    {
        actor.Demand(Permission.ManageItems);
        CheckLayout(rows, cabins);
        var list = ShopLocation.ParseNames(names);
        if (list.Count == 0) throw new BusinessException("Type the shelf names, e.g. A-H or A, B, Oil rack.");
        using var db = _db.Create();
        var existing = db.ShopShelves.Select(x => x.Name).ToList().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skipped = new List<string>();
        int added = 0;
        foreach (var n in list)
        {
            if (existing.Contains(n)) { skipped.Add(n); continue; }
            db.ShopShelves.Add(new ShopShelf { Name = n, Rows = rows, Cabins = cabins, IsActive = true });
            added++;
        }
        if (added > 0)
            Ledger.Audit(db, actor.UserId, "ShelfAdded", $"{added} shelves ({names.Trim()}): {rows} rows, {cabins} cabins per row", _clock.Now);
        db.SaveChanges();
        return (added, skipped);
    }

    /// <summary>
    /// Every shelf with its item count, low-stock count and stock value, in walking order; items with no shelf
    /// come last as one entry with an empty <see cref="ShelfSummary.Shelf"/>.
    /// </summary>
    public List<ShelfSummary> GetShelves()
    {
        using var db = _db.Create();
        var items = db.Items.AsNoTracking().Where(i => i.IsActive).ToList();
        var layout = db.ShopShelves.AsNoTracking().Where(x => x.IsActive).ToList()
            .ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);
        var list = items.GroupBy(i => string.IsNullOrWhiteSpace(i.Shelf) ? "" : i.Shelf!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                layout.TryGetValue(g.Key, out var def);
                var usedRows = g.Select(i => i.Row).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                return new ShelfSummary(g.Key, g.Count(), g.Count(i => i.IsLowStock), g.Count(i => i.StockQty <= 0),
                    g.Sum(i => i.StockValue), Math.Max(usedRows, def?.Rows ?? 0)) { LayoutId = def?.Id, Cabins = def?.Cabins ?? 0 };
            }).ToList();
        // Shelves of the layout with nothing on them yet still show, ready to be filled.
        foreach (var def in layout.Values.Where(d => !list.Any(x => string.Equals(x.Shelf, d.Name, StringComparison.OrdinalIgnoreCase))))
            list.Add(new ShelfSummary(def.Name, 0, 0, 0, 0, def.Rows) { LayoutId = def.Id, Cabins = def.Cabins });
        return list.OrderBy(s => s.Shelf, ShopLocation.PartOrder).ToList();
    }

    /// <summary>Active items on one shelf (empty = items with no shelf), in row then cabin order.</summary>
    public List<Item> GetItemsOnShelf(string? shelf)
    {
        using var db = _db.Create();
        var q = db.Items.AsNoTracking().Include(i => i.Category).Include(i => i.Unit).Where(i => i.IsActive);
        var key = shelf?.Trim();
        q = string.IsNullOrEmpty(key) ? q.Where(i => i.Shelf == null || i.Shelf == "") : q.Where(i => i.Shelf == key);
        var list = q.ToList();
        list.Sort(ShopLocation.ItemOrder);
        return list;
    }

    public Item? GetItem(int id)
    {
        using var db = _db.Create();
        return db.Items.AsNoTracking().Include(i => i.Category).Include(i => i.Unit).FirstOrDefault(i => i.Id == id);
    }

    /// <summary>Finds an active item by exact barcode or code (what a scanner sends).</summary>
    public Item? FindByScan(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        using var db = _db.Create();
        return db.Items.AsNoTracking().Include(i => i.Unit).Include(i => i.Category)
            .FirstOrDefault(i => i.IsActive && (i.Barcode == text || i.Code == text));
    }

    public string SuggestCode()
    {
        using var db = _db.Create();
        var codes = db.Items.Select(i => i.Code).ToList();
        int max = 0;
        foreach (var c in codes)
            if (int.TryParse(c, out var n) && n > max) max = n;
        return (max + 1).ToString("0000");
    }

    /// <summary>Generates an unused 13-digit barcode with a valid EAN-13 check digit (in-store prefix 2).</summary>
    public string GenerateBarcode()
    {
        using var db = _db.Create();
        var rnd = Random.Shared;
        for (int attempt = 0; attempt < 100; attempt++)
        {
            var body = "2" + rnd.NextInt64(0, 100_000_000_000L).ToString("00000000000");
            var code = body + Ean13CheckDigit(body);
            if (!db.Items.Any(i => i.Barcode == code || i.Code == code)) return code;
        }
        throw new BusinessException("Could not generate a unique barcode. Try again.");
    }

    public static int Ean13CheckDigit(string twelveDigits)
    {
        int sum = 0;
        for (int i = 0; i < 12; i++)
        {
            int d = twelveDigits[i] - '0';
            sum += i % 2 == 0 ? d : d * 3;
        }
        return (10 - sum % 10) % 10;
    }

    public Item SaveItem(Actor actor, ItemInput input)
    {
        // A cashier may add a missing item at the till, but not change existing ones.
        actor.Demand(input.Id == 0 ? Permission.AddItem : Permission.ManageItems);
        var code = input.Code.Trim();
        var barcode = string.IsNullOrWhiteSpace(input.Barcode) ? null : input.Barcode.Trim();
        var name = input.Name.Trim();
        if (code.Length == 0) throw new BusinessException("Item code is required.");
        if (name.Length == 0) throw new BusinessException("Item name is required.");
        // 0 = not priced yet: the price is asked the first time the item is sold.
        if (input.SalePrice < 0) throw new BusinessException("Sale price cannot be negative.");
        if (input.CostPrice < 0) throw new BusinessException("Cost price cannot be negative.");
        if (input.ReorderLevel < 0) throw new BusinessException("Reorder level cannot be negative.");
        if (input.MaxDiscountValue < 0) throw new BusinessException("Maximum discount cannot be negative.");
        if (input.MaxDiscountType == DiscountType.Percent && input.MaxDiscountValue > 100)
            throw new BusinessException("Maximum discount percent cannot be more than 100.");
        if (input.MaxDiscountType == DiscountType.Fixed && input.SalePrice > 0 && input.MaxDiscountValue > input.SalePrice)
            throw new BusinessException("Maximum discount cannot be more than the sale price.");
        if (input.OpeningQty < 0) throw new BusinessException("Opening stock cannot be negative.");
        var shelf = ShopLocation.Clean(input.Shelf, "Shelf");
        var row = ShopLocation.Clean(input.Row, "Row");
        var cabin = ShopLocation.Clean(input.Cabin, "Cabin");

        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            if (db.Items.Any(i => i.Id != input.Id && (i.Code == code || i.Barcode == code)))
                throw new BusinessException($"Code \"{code}\" is already used by another item.");
            if (barcode != null && db.Items.Any(i => i.Id != input.Id && (i.Barcode == barcode || i.Code == barcode)))
                throw new BusinessException($"Barcode \"{barcode}\" is already used by another item.");
            var unit = db.Units.Find(input.UnitId) ?? throw new BusinessException("Select a unit.");
            if (db.Categories.Find(input.CategoryId) == null) throw new BusinessException("Select a category.");

            Item item;
            bool isNew = input.Id == 0;
            if (isNew)
            {
                item = new Item { CreatedAt = now };
                db.Items.Add(item);
            }
            else
            {
                item = db.Items.Include(i => i.Unit).FirstOrDefault(i => i.Id == input.Id) ?? throw new BusinessException("Item not found.");
                if (item.UnitId != input.UnitId)
                    ConvertUnit(db, actor, item, unit, input.UnitFactor, now);
                if (item.SalePrice != Money.Round(input.SalePrice))
                    Ledger.Audit(db, actor.UserId, "PriceChange", $"{item.Code} {item.Name}: {item.SalePrice:N2} → {input.SalePrice:N2}", now);
            }
            item.Code = code;
            item.Barcode = barcode;
            item.Name = name;
            item.CategoryId = input.CategoryId;
            item.UnitId = input.UnitId;
            item.SalePrice = Money.Round(input.SalePrice);
            item.MaxDiscountType = input.MaxDiscountType == DiscountType.Unlimited ? DiscountType.Unlimited
                : input.MaxDiscountValue == 0 ? DiscountType.None : input.MaxDiscountType;
            item.MaxDiscountValue = item.MaxDiscountType is DiscountType.None or DiscountType.Unlimited ? 0 : input.MaxDiscountValue;
            item.ReorderLevel = Money.RoundQty(input.ReorderLevel);
            item.IsActive = input.IsActive;
            item.Notes = input.Notes?.Trim();
            item.Shelf = shelf;
            item.Row = row;
            item.Cabin = cabin;
            item.UpdatedAt = now;
            if (isNew || item.StockQty == 0 && !_converted) item.LastPurchaseCost = Money.RoundCost(input.CostPrice);
            _converted = false;
            db.SaveChanges();
            // The owner can see what was added without item rights, and at what price and stock.
            if (isNew && !actor.Can(Permission.ManageItems))
                Ledger.Audit(db, actor.UserId, "ItemAdded", $"{item.Code} {item.Name}: price {item.SalePrice:N2}, stock {input.OpeningQty:0.###}", now);

            if (isNew && input.OpeningQty > 0)
            {
                item.Unit = unit;
                Ledger.ValidateQty(item, unit, input.OpeningQty);
                Ledger.StockIn(db, item, input.OpeningQty, Money.Round(input.OpeningQty * input.CostPrice),
                    StockMovementType.Opening, item.Id, "OPENING", now, actor.UserId);
            }
            return item;
        });
    }

    /// <summary>Sets the price of an item that was added without one. Whoever sells it first may do this; later changes need item rights.</summary>
    public void SetFirstSalePrice(Actor actor, int itemId, decimal price)
    {
        actor.Demand(Permission.Pos);
        price = Money.Round(price);
        if (price <= 0) throw new BusinessException("Sale price must be greater than zero.");
        using var db = _db.Create();
        Ledger.InTransaction(db, () =>
        {
            var item = db.Items.Find(itemId) ?? throw new BusinessException("Item not found.");
            if (item.SalePrice > 0) throw new BusinessException($"\"{item.Name}\" already has a sale price.");
            item.SalePrice = price;
            item.UpdatedAt = _clock.Now;
            Ledger.Audit(db, actor.UserId, "PriceChange", $"{item.Code} {item.Name}: first price {price:N2}", _clock.Now);
            db.SaveChanges();
            return item;
        });
    }

    /// <summary>
    /// Gives a cost to stock that was entered without one. Whoever sells it may do this. The value is added to the
    /// stock on hand as a new movement; earlier entries and sales are not changed, and no money or profit moves now.
    /// </summary>
    public void SetMissingCost(Actor actor, int itemId, decimal unitCost)
    {
        actor.Demand(Permission.Pos);
        unitCost = Money.RoundCost(unitCost);
        if (unitCost <= 0) throw new BusinessException("Cost price must be greater than zero.");
        using var db = _db.Create();
        Ledger.InTransaction(db, () =>
        {
            var item = db.Items.Find(itemId) ?? throw new BusinessException("Item not found.");
            if (item.StockQty <= 0 || item.StockValue != 0) throw new BusinessException($"\"{item.Name}\" already has a cost price.");
            ApplyCost(db, actor, item, unitCost, _clock.Now);
            db.SaveChanges();
            return item;
        });
    }

    private static void ApplyCost(PosDbContext db, Actor actor, Item item, decimal unitCost, DateTime now)
    {
        item.LastPurchaseCost = unitCost;
        item.UpdatedAt = now;
        var value = Money.Round(item.StockQty * unitCost);
        if (value > 0)
        {
            item.StockValue = value;
            db.StockMovements.Add(new StockMovement
            {
                Date = now, ItemId = item.Id, Type = StockMovementType.Opening, RefId = item.Id, RefNo = "COST",
                ValueIn = value, UserId = actor.UserId
            });
        }
        Ledger.Audit(db, actor.UserId, "CostSet", $"{item.Code} {item.Name}: cost {unitCost:N2} × {item.StockQty:0.###} = {value:N2}", now);
    }

    /// <summary>Active items that have no cost price or no sale price yet.</summary>
    public List<Item> GetItemsMissingPrices() =>
        GetItems().Where(i => i.SalePrice <= 0 || i.AverageCost <= 0).ToList();

    /// <summary>
    /// Fills in many missing prices in one go, all or nothing. A price an item already has is never changed here.
    /// Returns how many items were updated.
    /// </summary>
    public int SetMissingPrices(Actor actor, IReadOnlyCollection<(int ItemId, decimal? Cost, decimal? SalePrice)> entries)
    {
        actor.Demand(Permission.ManageItems);
        actor.Demand(Permission.ViewCostAndProfit);
        if (entries.Any(e => e.Cost is < 0 || e.SalePrice is < 0)) throw new BusinessException("Prices cannot be negative.");
        using var db = _db.Create();
        var count = 0;
        Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            count = 0;
            var ids = entries.Select(e => e.ItemId).ToList();
            var items = db.Items.Where(i => ids.Contains(i.Id)).ToDictionary(i => i.Id);
            foreach (var e in entries)
            {
                if (!items.TryGetValue(e.ItemId, out var item)) throw new BusinessException("Item not found.");
                var changed = false;
                var price = Money.Round(e.SalePrice ?? 0);
                if (price > 0 && item.SalePrice <= 0)
                {
                    item.SalePrice = price;
                    item.UpdatedAt = now;
                    Ledger.Audit(db, actor.UserId, "PriceChange", $"{item.Code} {item.Name}: first price {price:N2}", now);
                    changed = true;
                }
                var cost = Money.RoundCost(e.Cost ?? 0);
                if (cost > 0 && item.AverageCost <= 0)
                {
                    ApplyCost(db, actor, item, cost, now);
                    changed = true;
                }
                if (changed) count++;
            }
            db.SaveChanges();
            return count;
        });
        return count;
    }

    [ThreadStatic] private static bool _converted;

    /// <summary>
    /// Changes an item's unit. Stock already on hand is re-counted in the new unit (qty × factor) at the same total value,
    /// so stock value and profit stay correct. Old invoices keep their own unit; returns against them are converted.
    /// </summary>
    private static void ConvertUnit(PosDbContext db, Actor actor, Item item, Unit newUnit, decimal factor, DateTime now)
    {
        var oldSymbol = item.Unit?.Symbol ?? "";
        bool hasHistory = item.StockQty != 0 || db.StockMovements.Any(m => m.ItemId == item.Id);
        if (!hasHistory) return; // brand-new item without stock: nothing to convert
        if (factor <= 0) throw new BusinessException("Enter how many new units make one old unit (for example 12 when 1 box = 12 pcs).");
        if (Money.RoundQty(factor) != factor) throw new BusinessException("The unit conversion can have at most 3 decimal places.");
        var before = item.StockQty;
        var after = Money.RoundQty(before * factor);
        if (!newUnit.AllowDecimal && after != decimal.Truncate(after))
            throw new BusinessException($"Stock {before:0.###} {oldSymbol} × {factor:0.###} = {after:0.###} {newUnit.Symbol}, which is not a whole number. Choose a unit that allows decimals or adjust the stock first.");
        var change = new ItemUnitChange
        {
            ItemId = item.Id, Date = now, FromUnit = oldSymbol, ToUnit = newUnit.Symbol, Factor = factor,
            StockBefore = before, StockAfter = after, UserId = actor.UserId
        };
        db.ItemUnitChanges.Add(change);
        db.SaveChanges();
        if (before > 0 && factor != 1)
        {
            var value = item.StockValue;
            Ledger.StockOut(db, item, before, StockMovementType.UnitConversion, change.Id, "UNIT", now, actor.UserId);
            Ledger.StockIn(db, item, after, value, StockMovementType.UnitConversion, change.Id, "UNIT", now, actor.UserId);
        }
        if (factor != 1)
        {
            item.LastPurchaseCost = Money.RoundCost(item.LastPurchaseCost / factor);
            _converted = true;
        }
        Ledger.Audit(db, actor.UserId, "UnitChange", $"{item.Code} {item.Name}: 1 {oldSymbol} = {factor:0.###} {newUnit.Symbol}; stock {before:0.###} → {after:0.###}", now);
    }

    /// <summary>Unit changes of an item, oldest first.</summary>
    public List<ItemUnitChange> GetUnitChanges(int itemId)
    {
        using var db = _db.Create();
        return db.ItemUnitChanges.AsNoTracking().Where(c => c.ItemId == itemId).OrderBy(c => c.Id).ToList();
    }

    public bool HasHistory(int itemId)
    {
        using var db = _db.Create();
        return db.StockMovements.Any(m => m.ItemId == itemId);
    }

    // ---------------- Stock adjustments ----------------
    /// <summary>Adds or removes stock for damage, loss, count corrections and so on.</summary>
    public StockAdjustment AdjustStock(Actor actor, int itemId, decimal qtyChange, AdjustmentReason reason, string? notes, decimal? unitCostForIncrease = null)
    {
        actor.Demand(Permission.AdjustStock);
        if (qtyChange == 0) throw new BusinessException("Quantity change cannot be zero.");
        if (!ReasonFits(reason, qtyChange)) throw new BusinessException(qtyChange > 0
            ? "This reason is for removing stock. Choose a reason for adding stock."
            : "This reason is for adding stock. Choose a reason for removing stock.");
        using var db = _db.Create();
        return Ledger.InTransaction(db, () =>
        {
            var now = _clock.Now;
            var item = db.Items.Include(i => i.Unit).FirstOrDefault(i => i.Id == itemId) ?? throw new BusinessException("Item not found.");
            Ledger.ValidateQty(item, item.Unit, Math.Abs(qtyChange));
            // Before the item's first purchase or sale, a quantity correction sets its opening balance (IAS 2: inventory
            // at cost, no income). After that, only Purchases bring in new goods and corrections are gains or losses.
            var trading = HasTrading(db, item.Id);
            if (reason == AdjustmentReason.OpeningStock && trading)
                throw new BusinessException("Opening stock can only be entered before the item's first purchase or sale. Enter new goods in Purchases.");
            if (!trading && IsCorrection(reason)) reason = AdjustmentReason.OpeningStock;
            var opening = reason == AdjustmentReason.OpeningStock;
            var adj = new StockAdjustment
            {
                AdjustmentNo = Ledger.NextNumber(db, "ADJ"), Date = now, ItemId = item.Id, ItemName = item.Name,
                QtyChange = qtyChange, Reason = reason, Notes = notes?.Trim(), UserId = actor.UserId
            };
            db.StockAdjustments.Add(adj);
            db.SaveChanges();
            if (qtyChange > 0)
            {
                var unitCost = unitCostForIncrease ?? item.AverageCost;
                if (unitCost < 0) throw new BusinessException("Cost cannot be negative.");
                var value = Money.Round(qtyChange * unitCost);
                Ledger.StockIn(db, item, qtyChange, value, opening ? StockMovementType.Opening : StockMovementType.AdjustmentIn, adj.Id, adj.AdjustmentNo, now, actor.UserId);
                adj.ValueChange = value;
            }
            else
            {
                var value = Ledger.StockOut(db, item, -qtyChange, opening ? StockMovementType.Opening : StockMovementType.AdjustmentOut, adj.Id, adj.AdjustmentNo, now, actor.UserId);
                adj.ValueChange = -value;
            }
            Ledger.Audit(db, actor.UserId, "StockAdjustment", $"{adj.AdjustmentNo} {item.Name} {qtyChange:+0.###;-0.###} ({reason})", now);
            return adj;
        });
    }

    /// <summary>Reasons that make sense for an increase (positive) or a decrease (negative).</summary>
    public static bool ReasonFits(AdjustmentReason reason, decimal qtyChange) => reason switch
    {
        AdjustmentReason.OpeningStock or AdjustmentReason.Found => qtyChange > 0,
        AdjustmentReason.Damaged or AdjustmentReason.Lost or AdjustmentReason.Expired or AdjustmentReason.InternalUse => qtyChange < 0,
        _ => true
    };

    /// <summary>
    /// True once the item has been bought, sold or returned. Until then, stock entered for it is its opening balance
    /// (valued at cost, not income), the same as opening stock entered when the item is created.
    /// </summary>
    public bool HasTrading(int itemId)
    {
        using var db = _db.Create();
        return HasTrading(db, itemId);
    }

    internal static bool HasTrading(PosDbContext db, int itemId, long beforeMovementId = long.MaxValue) =>
        db.StockMovements.Any(m => m.ItemId == itemId && m.Id < beforeMovementId &&
            (m.Type == StockMovementType.Purchase || m.Type == StockMovementType.PurchaseReturn ||
             m.Type == StockMovementType.Sale || m.Type == StockMovementType.SaleReturn));

    /// <summary>Adjustment reasons that only correct a quantity (as opposed to a damage or loss event).</summary>
    public static bool IsCorrection(AdjustmentReason r) =>
        r is AdjustmentReason.Found or AdjustmentReason.CountCorrection or AdjustmentReason.Other or AdjustmentReason.OpeningStock;

    public List<StockAdjustment> GetAdjustments(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        return db.StockAdjustments.AsNoTracking().Include(a => a.User)
            .Where(a => a.Date >= start && a.Date < end).OrderByDescending(a => a.Id).ToList();
    }
}

/// <summary>One shelf of the shop for the Shelves screen. Empty <see cref="Shelf"/> = items not placed yet.</summary>
public sealed record ShelfSummary(string Shelf, int Items, int LowStock, int OutOfStock, decimal StockValue, int Rows)
{
    public bool IsUnplaced => Shelf.Length == 0;
    /// <summary>The shelf in the shop layout (null = only typed on items, not set up).</summary>
    public int? LayoutId { get; init; }
    /// <summary>Cabins per row from the shop layout.</summary>
    public int Cabins { get; init; }
    /// <summary>Replaces the title, e.g. "All shelves" for a filter entry.</summary>
    public string? Label { get; init; }
    public string Title => Label ?? (IsUnplaced ? "Not placed" : $"Shelf {Shelf}");
}
