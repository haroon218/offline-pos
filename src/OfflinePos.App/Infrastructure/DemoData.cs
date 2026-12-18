using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// A month of realistic shop history (tractor parts, customers, suppliers, daily sales, expenses), used by the
/// self-test with <c>--demo</c> so screenshots look like a real shop. Never runs on a real database.
/// </summary>
public static class DemoData
{
    private sealed record P(string Code, string Name, string Cat, string Unit, decimal Sale, decimal Cost, DiscountType DType, decimal DVal, decimal Reorder, decimal Opening, int Weight);

    private static readonly P[] Parts =
    {
        new("EN01", "Piston Ring Set (MF-240)", "Engine Parts", "set", 6500, 5200, DiscountType.Fixed, 200, 3, 14, 2),
        new("EN02", "Cylinder Liner (MF-385)", "Engine Parts", "pcs", 4800, 3900, DiscountType.Percent, 5, 4, 16, 2),
        new("EN03", "Engine Gasket Kit (Fiat 480)", "Engine Parts", "set", 3200, 2500, DiscountType.Percent, 5, 3, 12, 2),
        new("EN04", "Water Pump Assembly (MF-240)", "Engine Parts", "pcs", 8500, 7000, DiscountType.Fixed, 300, 2, 6, 1),
        new("FL01", "Oil Filter (MF-240)", "Filters", "pcs", 850, 620, DiscountType.Percent, 10, 10, 90, 9),
        new("FL02", "Diesel Filter Element", "Filters", "pcs", 650, 480, DiscountType.Percent, 10, 10, 80, 8),
        new("FL03", "Air Filter (Fiat 640)", "Filters", "pcs", 2400, 1850, DiscountType.Fixed, 100, 5, 22, 3),
        new("FL04", "Hydraulic Filter (New Holland)", "Filters", "pcs", 1800, 1400, DiscountType.Fixed, 80, 5, 9, 2),
        new("OL01", "Engine Oil 20W-50 (loose)", "Oils & Lubricants", "ltr", 1150, 980, DiscountType.Fixed, 20, 50, 420, 10),
        new("OL02", "Hydraulic Oil (loose)", "Oils & Lubricants", "ltr", 900, 760, DiscountType.Fixed, 15, 40, 260, 6),
        new("OL03", "Gear Oil 90 (loose)", "Oils & Lubricants", "ltr", 1050, 880, DiscountType.None, 0, 20, 110, 4),
        new("OL04", "Grease (loose)", "Oils & Lubricants", "kg", 1400, 1150, DiscountType.Percent, 3, 10, 45, 4),
        new("BC01", "Clutch Plate 11 inch (MF-240)", "Brake & Clutch", "pcs", 7200, 5900, DiscountType.Fixed, 250, 3, 12, 2),
        new("BC02", "Pressure Plate Assembly (MF-240)", "Brake & Clutch", "pcs", 12500, 10500, DiscountType.Fixed, 400, 2, 6, 1),
        new("BC03", "Brake Shoe Set", "Brake & Clutch", "set", 2800, 2200, DiscountType.Percent, 5, 5, 26, 3),
        new("BC04", "Clutch Cable", "Brake & Clutch", "pcs", 950, 700, DiscountType.Percent, 10, 5, 7, 2),
        new("BS01", "Bearing 6205", "Bearings & Seals", "pcs", 650, 480, DiscountType.Percent, 10, 20, 110, 7),
        new("BS02", "Bearing 6306", "Bearings & Seals", "pcs", 1100, 850, DiscountType.Percent, 10, 10, 50, 4),
        new("BS03", "Oil Seal Kit Rear Axle", "Bearings & Seals", "set", 1500, 1150, DiscountType.Fixed, 50, 5, 26, 3),
        new("EL01", "Self Starter Motor (MF-240)", "Electrical", "pcs", 28000, 24000, DiscountType.Fixed, 1000, 1, 4, 1),
        new("EL02", "Alternator (Fiat 480)", "Electrical", "pcs", 18500, 15500, DiscountType.Fixed, 700, 1, 3, 1),
        new("EL03", "Headlight Bulb 12V", "Electrical", "pcs", 350, 240, DiscountType.Percent, 10, 20, 95, 6),
        new("EL04", "Battery Cable (per metre)", "Electrical", "m", 450, 340, DiscountType.None, 0, 20, 140, 4),
        new("BH01", "Fan Belt (MF-240)", "Belts & Hoses", "pcs", 1250, 950, DiscountType.Percent, 5, 10, 45, 5),
        new("BH02", "Radiator Hose Upper", "Belts & Hoses", "pcs", 1600, 1250, DiscountType.Fixed, 50, 5, 18, 3),
        new("BH03", "Hydraulic Pipe 1/2 inch (per metre)", "Belts & Hoses", "m", 1100, 850, DiscountType.Percent, 5, 10, 70, 4),
        new("HW01", "Wheel Nut & Bolt", "Nuts, Bolts & Hardware", "pcs", 180, 120, DiscountType.None, 0, 50, 380, 6),
        new("HW02", "Spring Washers (box of 100)", "Nuts, Bolts & Hardware", "box", 900, 650, DiscountType.Percent, 5, 5, 20, 2),
        new("AC01", "Tractor Seat Cushion", "Body & Accessories", "pcs", 4500, 3600, DiscountType.Fixed, 200, 2, 8, 1),
        new("AC02", "Side Mirror", "Body & Accessories", "pair", 1800, 1350, DiscountType.Fixed, 100, 3, 12, 2),
    };

    /// <summary>Shop details shown on the login screen, receipts and invoices.</summary>
    public static void ShopSettings()
    {
        AppHost.Settings.Save(null, new Dictionary<string, string>
        {
            [SettingKeys.ShopName] = "CH Aslam Autos",
            [SettingKeys.ShopTagline] = "Tractor & Auto Parts",
            [SettingKeys.ShopAddress] = "Main Bazar, Tractor Market",
            [SettingKeys.ShopPhone] = "0300-1234567",
            [SettingKeys.ShopTaxNo] = "",
        });
        AppHost.Session.RefreshSettings();
    }

    public static void Seed(Actor actor, IList<string> log)
    {
        var clock = AppHost.Clock;
        var rnd = new Random(2186);
        var start = DateTime.Today.AddDays(-30).AddHours(9);
        clock.Offset = start - DateTime.Now;
        try
        {
            var units = AppHost.Catalog.GetUnits().ToDictionary(u => u.Symbol);
            var cats = new Dictionary<string, int>();
            foreach (var c in Parts.Select(p => p.Cat).Distinct())
                cats[c] = AppHost.Catalog.SaveCategory(actor, new Category { Name = c }).Id;
            var ids = new Dictionary<string, int>();
            // Each category has its own shelf (A, B, C ...); items fill rows 1-4 and numbered cabins.
            // The last two parts are left "not placed" so the Shelves screen shows that group too.
            var shelfOf = cats.Keys.Select((c, n) => (c, n)).ToDictionary(x => x.c, x => ((char)('A' + x.n)).ToString());
            var slot = new Dictionary<string, int>();
            // The shop layout comes first, as on a real first day: it fills the place drop-downs.
            var mostInShelf = Parts.GroupBy(p => p.Cat).Max(g => g.Count());
            AppHost.Catalog.AddShopShelves(actor, string.Join(", ", shelfOf.Values), 4, Math.Max(10, mostInShelf));
            for (int n = 0; n < Parts.Length; n++)
            {
                var p = Parts[n];
                var k = slot[p.Cat] = slot.GetValueOrDefault(p.Cat) + 1;
                bool placed = n < Parts.Length - 2;
                ids[p.Code] = AppHost.Catalog.SaveItem(actor, new ItemInput
                {
                    Code = p.Code, Name = p.Name, CategoryId = cats[p.Cat], UnitId = units[p.Unit].Id, SalePrice = p.Sale, CostPrice = p.Cost,
                    MaxDiscountType = p.DType, MaxDiscountValue = p.DVal, ReorderLevel = p.Reorder, OpeningQty = p.Opening,
                    Barcode = AppHost.Catalog.GenerateBarcode(),
                    Shelf = placed ? shelfOf[p.Cat] : null,
                    Row = placed ? ((k - 1) % 4 + 1).ToString() : null,
                    Cabin = placed ? k.ToString() : null
                }).Id;
            }

            var customers = new[]
            {
                ("Haji Akram (Farmer)", "0301-2233445", "Village Chak 12", 100000m, 18500m),
                ("Malik Tractor Workshop", "0312-5566778", "GT Road", 200000m, 42000m),
                ("Rana Agro Services", "0322-8899001", "Grain Market", 50000m, 0m),
                ("Zahid Mechanic", "0334-1122334", "Workshop Area", 15000m, 3500m),
            }.Select(c => AppHost.Parties.SaveParty(actor, new Party { Type = PartyType.Customer, Name = c.Item1, Phone = c.Item2, Address = c.Item3, CreditLimit = c.Item4 }, c.Item5).Id).ToList();
            var suppliers = new[]
            {
                ("Punjab Tractor Parts Wholesale", "0300-4567123", 185000m),
                ("Al-Faisal Oil Traders", "0321-7654321", 60000m),
                ("Star Bearings House", "0333-1239876", 0m),
            }.Select(s => AppHost.Parties.SaveParty(actor, new Party { Type = PartyType.Supplier, Name = s.Item1, Phone = s.Item2 }, s.Item3).Id).ToList();

            var accounts = AppHost.Accounts.GetAccounts();
            int cash = accounts.First(a => a.IsSystem).Id;
            int bank = accounts.FirstOrDefault(a => !a.IsSystem)?.Id ?? cash;
            var expCats = AppHost.Expenses.GetCategories().ToDictionary(c => c.Name, c => c.Id);
            var weighted = Parts.SelectMany(p => Enumerable.Repeat(p, p.Weight)).ToArray();
            int sales = 0, skipped = 0;

            bool first = true;
            for (int day = 30; day >= 0; day--)
            {
                var date = DateTime.Today.AddDays(-day);
                if (date.DayOfWeek == DayOfWeek.Friday && day != 0) continue; // shop closed on Fridays
                clock.Offset = date.AddHours(9) - DateTime.Now;
                if (day == 0) clock.Offset = TimeSpan.Zero;
                bool today = day == 0;
                // First morning: a 50,000 float in the drawer.
                if (first) AppHost.Accounts.RecordOther(actor, cash, MoneyTxnType.OwnerDeposit, 300000, "Starting cash for the shop");
                AppHost.Shifts.Open(actor, Math.Max(0, AppHost.Shifts.SystemCash()), null);
                bool payRent = first || date.Day == 1;
                first = false;
                try
                {
                    // Restock every week from the wholesaler.
                    if (day % 7 == 5)
                    {
                        var restock = new PurchaseRequest { SupplierId = suppliers[0], PaidAccountId = cash };
                        foreach (var p in Parts.Where(p => p.Code != "AC02" && p.Code != "BC04"))
                            restock.Lines.Add(new PurchaseLineRequest { ItemId = ids[p.Code], Qty = Math.Max(2, Math.Round(p.Opening / 2)), UnitCost = p.Cost });
                        // Pay most of the bill in cash; the rest stays on the supplier's account.
                        var bill = restock.Lines.Sum(l => l.Qty * l.UnitCost);
                        restock.PaidAmount = Math.Min(Math.Floor(bill * 0.7m / 1000) * 1000, Math.Max(0, AppHost.Shifts.SystemCash() - 20000));
                        AppHost.Purchases.CreatePurchase(actor, restock);
                    }

                    // Busy at the start of the harvest week, quieter mid-week.
                    int count = today ? 7 : 4 + rnd.Next(0, 6) + (date.DayOfWeek is DayOfWeek.Monday or DayOfWeek.Saturday ? 3 : 0);
                    for (int n = 0; n < count; n++)
                    {
                        if (!today) clock.Offset = date.AddHours(9.5 + n * (8.0 / count) + rnd.NextDouble() * 0.4) - DateTime.Now;
                        var req = new SaleRequest();
                        var lines = 1 + rnd.Next(0, 4);
                        foreach (var p in weighted.OrderBy(_ => rnd.Next()).DistinctBy(p => p.Code).Take(lines))
                        {
                            decimal qty = p.Unit is "ltr" ? new[] { 1m, 2m, 3.5m, 5m, 7.5m, 10m }[rnd.Next(6)]
                                : p.Unit is "m" or "kg" ? new[] { 0.5m, 1m, 1.5m, 2m, 3m }[rnd.Next(5)]
                                : p.Sale > 5000 ? 1 : 1 + rnd.Next(0, 4);
                            decimal disc = p.DType == DiscountType.Fixed && rnd.Next(4) == 0 ? Math.Min(p.DVal, Math.Round(p.Sale * 0.03m / 10) * 10) : 0;
                            req.Lines.Add(new SaleLineRequest { ItemId = ids[p.Code], Qty = qty, DiscountPerUnit = disc });
                        }
                        var total = req.Lines.Sum(l => (Parts.First(p => ids[p.Code] == l.ItemId).Sale - l.DiscountPerUnit) * l.Qty);
                        var roll = rnd.Next(10);
                        if (roll == 0)
                        {
                            req.CustomerId = customers[rnd.Next(customers.Count)];
                            req.Payments.Add(new PaymentRequest { AccountId = cash, Amount = Math.Floor(total / 2 / 100) * 100 });
                        }
                        else if (roll == 1) req.Payments.Add(new PaymentRequest { AccountId = bank, Amount = total, Reference = $"{rnd.Next(100000, 999999)}" });
                        else req.Payments.Add(new PaymentRequest { AccountId = cash, Amount = Math.Ceiling(total / 100) * 100 });
                        try { AppHost.Sales.CompleteSale(actor, req); sales++; }
                        catch (BusinessException ex) { skipped++; if (skipped < 5) log.Add("demo sale skipped: " + ex.Message); }
                    }

                    if (!today)
                    {
                        clock.Offset = date.AddHours(17.5) - DateTime.Now;
                        if (payRent) AppHost.Expenses.AddExpense(actor, expCats["Rent"], cash, 45000, "Shop rent");
                        if (rnd.Next(2) == 0) AppHost.Expenses.AddExpense(actor, expCats["Tea & Refreshment"], cash, 150 + rnd.Next(0, 4) * 50, "Tea for customers");
                        if (day % 7 == 3) AppHost.Expenses.AddExpense(actor, expCats["Transport"], cash, 1200 + rnd.Next(0, 5) * 100, "Loader rickshaw for parts");
                        if (day % 15 == 4) AppHost.Expenses.AddExpense(actor, expCats["Electricity"], cash, 8600, "Electricity bill");
                        if (day % 10 == 2) AppHost.Parties.ReceiveFromCustomer(actor, customers[rnd.Next(customers.Count)], cash, 5000, "Part payment");
                    }
                }
                catch (BusinessException ex)
                {
                    log.Add($"demo day {date:dd-MMM}: {ex.Message}");
                }
                finally
                {
                    if (!today && AppHost.Shifts.GetOpenShift() is { } open)
                    {
                        clock.Offset = date.AddHours(18) - DateTime.Now;
                        AppHost.Shifts.Close(actor, Math.Max(0, AppHost.Shifts.GetSummary(open.Id).ExpectedCash), null);
                    }
                }
            }
            log.Add($"demo data: {Parts.Length} items, {sales} sales, {skipped} skipped");
        }
        finally
        {
            clock.Offset = TimeSpan.Zero;
        }
    }
}
