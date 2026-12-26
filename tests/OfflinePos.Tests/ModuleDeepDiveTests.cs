using Microsoft.Data.Sqlite;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;
using Xunit;

namespace OfflinePos.Tests;

/// <summary>Module by module: every rule a cashier or owner can run into, and that nothing is half-saved when a rule stops them.</summary>
public class ModuleDeepDiveTests
{
    private static BusinessException Fails(Action a) => Assert.Throws<BusinessException>(a);

    // ------------------------------------------------------------------ Catalog
    [Fact]
    public void Catalog_validates_every_field_and_saves_nothing_on_error()
    {
        using var s = new TestShop();
        ItemInput Input(Action<ItemInput> change)
        {
            var i = new ItemInput { Code = "X1", Name = "Thing", CategoryId = s.CategoryId, UnitId = s.PcsUnit, SalePrice = 100, CostPrice = 60 };
            change(i);
            return i;
        }
        Assert.Contains("code", Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => i.Code = " "))).Message);
        Assert.Contains("name", Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => i.Name = ""))).Message);
        Assert.Contains("Sale price", Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => i.SalePrice = -1))).Message);
        Assert.Contains("Cost", Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => i.CostPrice = -1))).Message);
        Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => { i.MaxDiscountType = DiscountType.Percent; i.MaxDiscountValue = 101; })));
        Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => { i.MaxDiscountType = DiscountType.Fixed; i.MaxDiscountValue = 150; })));
        Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => i.OpeningQty = -2)));
        Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => i.OpeningQty = 1.5m))); // pcs are whole
        Fails(() => s.Catalog.SaveItem(s.Admin, Input(i => i.CategoryId = 9999)));
        Fails(() => s.Catalog.SaveItem(s.Cashier, Input(_ => { })));
        Assert.Empty(s.Catalog.GetItems(includeInactive: true));
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Scan_finds_by_code_or_barcode_and_generated_barcodes_are_valid_and_unique()
    {
        using var s = new TestShop();
        var codes = new HashSet<string>();
        for (int i = 0; i < 25; i++)
        {
            var bc = s.Catalog.GenerateBarcode();
            Assert.Equal(13, bc.Length);
            Assert.Equal(bc[12] - '0', CatalogService.Ean13CheckDigit(bc[..12]));
            Assert.True(codes.Add(bc));
            s.NewItem("Item " + i, 100, 1, 50, barcode: bc);
        }
        var first = s.Catalog.GetItems().OrderBy(i => i.Id).First();
        Assert.Equal(first.Id, s.Catalog.FindByScan(first.Barcode!)!.Id);
        Assert.Equal(first.Id, s.Catalog.FindByScan(first.Code)!.Id);
        Assert.Equal(first.Id, s.Catalog.FindByScan("  " + first.Code + " ")?.Id);
        Assert.Null(s.Catalog.FindByScan("nothing-like-this"));
        Assert.DoesNotContain(s.Catalog.GetItems(), i => i.Code == s.Catalog.SuggestCode());
    }

    [Fact]
    public void Inactive_items_cannot_be_sold_but_keep_their_history()
    {
        using var s = new TestShop();
        var item = s.NewItem("Old model filter", 500, 5, 300);
        s.HandShiftTo(s.Admin);
        s.CashSale(s.Admin, (item.Id, 1));
        var input = new ItemInput
        {
            Id = item.Id, Code = item.Code, Name = item.Name, CategoryId = item.CategoryId, UnitId = item.UnitId,
            SalePrice = item.SalePrice, CostPrice = 300, IsActive = false
        };
        s.Catalog.SaveItem(s.Admin, input);
        Assert.Contains("inactive", Fails(() => s.CashSale(s.Admin, (item.Id, 1))).Message);
        Assert.DoesNotContain(s.Catalog.GetItems(), i => i.Id == item.Id);
        Assert.Contains(s.Catalog.GetItems(includeInactive: true), i => i.Id == item.Id);
        Assert.Equal(4m, s.Item(item.Id).StockQty);
        Assert.Single(s.Sales.SearchByItem(item.Id));
    }

    [Fact]
    public void Categories_must_have_unique_names()
    {
        using var s = new TestShop();
        s.Catalog.SaveCategory(s.Admin, new Category { Name = "Filters" });
        Fails(() => s.Catalog.SaveCategory(s.Admin, new Category { Name = "Filters" }));
        Fails(() => s.Catalog.SaveCategory(s.Admin, new Category { Name = "  " }));
        Fails(() => s.Catalog.SaveCategory(s.Cashier, new Category { Name = "Belts" }));
    }

    // ------------------------------------------------------------------ Sales
    [Fact]
    public void Sale_rules_block_bad_bills_and_leave_stock_and_cash_untouched()
    {
        using var s = new TestShop();
        var item = s.NewItem("Bearing", 650, 10, 480);
        var cashBefore = s.Balance(s.CashId);
        SaleRequest Bill(Action<SaleRequest> change)
        {
            var r = new SaleRequest { Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 2 } }, Payments = { new PaymentRequest { AccountId = s.CashId, Amount = 1300 } } };
            change(r);
            return r;
        }
        Assert.Contains("empty", Fails(() => s.Sales.CompleteSale(s.Cashier, Bill(r => r.Lines.Clear()))).Message);
        Assert.Contains("short", Fails(() => s.Sales.CompleteSale(s.Cashier, Bill(r => r.Payments[0].Amount = 1000))).Message);
        Fails(() => s.Sales.CompleteSale(s.Cashier, Bill(r => r.Payments[0].Amount = -5)));
        Assert.Contains("Card", Fails(() => s.Sales.CompleteSale(s.Cashier, Bill(r => r.Payments[0] = new PaymentRequest { AccountId = s.BankId, Amount = 2000 }))).Message);
        Fails(() => s.Sales.CompleteSale(s.Cashier, Bill(r => r.Lines[0].Qty = 11)));
        Fails(() => s.Sales.CompleteSale(s.Cashier, Bill(r => r.Lines[0].Qty = 0.5m)));
        Fails(() => s.Sales.CompleteSale(s.Cashier, Bill(r => r.Lines[0].DiscountPerUnit = 10))); // no discount allowed
        Fails(() => s.Sales.CompleteSale(s.Cashier, Bill(r => r.CustomerId = 9999)));

        Assert.Equal(10m, s.Item(item.Id).StockQty);
        Assert.Equal(cashBefore, s.Balance(s.CashId));
        Assert.Empty(s.Sales.Search(DateTime.MinValue, DateTime.MaxValue, null));

        var ok = s.Sales.CompleteSale(s.Cashier, Bill(r => r.Payments[0].Amount = 1500)).Sale;
        Assert.Equal(200m, ok.Change);
        Assert.Equal(cashBefore + 1300, s.Balance(s.CashId));
    }

    [Fact]
    public void Invoice_numbers_are_sequential_and_unique()
    {
        using var s = new TestShop();
        var item = s.NewItem("Bolt", 20, 100, 10);
        var numbers = Enumerable.Range(0, 12).Select(_ => s.CashSale(s.Cashier, (item.Id, 1)).Sale.InvoiceNo).ToList();
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
        Assert.Equal(numbers.OrderBy(n => n, StringComparer.Ordinal), numbers);
        foreach (var n in numbers) Assert.NotNull(s.Sales.FindByInvoiceNo(n));
    }

    [Fact]
    public void Returns_cannot_exceed_what_was_sold_even_across_several_returns()
    {
        using var s = new TestShop();
        var item = s.NewItem("Fan belt", 1250, 10, 950);
        var sale = s.CashSale(s.Cashier, (item.Id, 3)).Sale;
        var lineId = s.Sales.GetSale(sale.Id)!.Lines.Single().Id;
        SaleReturnRequest Ret(decimal q) => new() { SaleId = sale.Id, RefundAccountId = s.CashId, Lines = { new SaleReturnLineRequest { SaleLineId = lineId, ItemId = item.Id, Qty = q } } };

        Fails(() => s.Sales.ReturnSale(s.Admin, Ret(4)));
        s.Sales.ReturnSale(s.Admin, Ret(2));
        Fails(() => s.Sales.ReturnSale(s.Admin, Ret(2)));
        s.Sales.ReturnSale(s.Admin, Ret(1));
        Fails(() => s.Sales.ReturnSale(s.Admin, Ret(1)));
        Fails(() => s.Sales.ReturnSale(s.Admin, Ret(0)));

        Assert.Equal(10m, s.Item(item.Id).StockQty);
        var after = s.Sales.GetSale(sale.Id)!;
        Assert.Equal(after.Total, after.ReturnedAmount);
        Assert.Empty(s.Integrity.Check());
    }

    // ------------------------------------------------------------------ Purchases
    [Fact]
    public void Purchase_discount_and_freight_are_spread_into_item_cost()
    {
        using var s = new TestShop();
        var a = s.NewItem("Clutch plate", 7200);
        var b = s.NewItem("Pressure plate", 12500);
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Wholesaler" });
        // 10 × 5,000 + 4 × 10,000 = 90,000; discount 9,000 and freight 4,500 → net 85,500 (×0.95 of goods)
        var p = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = supplier.Id, Discount = 9000, OtherCharges = 4500, PaidAccountId = s.CashId, PaidAmount = 0,
            Lines = { new PurchaseLineRequest { ItemId = a.Id, Qty = 10, UnitCost = 5000 }, new PurchaseLineRequest { ItemId = b.Id, Qty = 4, UnitCost = 10000 } }
        });
        Assert.Equal(85500m, p.Total);
        Assert.Equal(85500m, s.Item(a.Id).StockValue + s.Item(b.Id).StockValue);
        Assert.Equal(4750m, s.Item(a.Id).StockValue / 10);
        Assert.Equal(85500m, s.Parties.GetParty(supplier.Id)!.Balance);
        Assert.Empty(s.Integrity.Check());
    }

    [Fact]
    public void Purchase_return_limited_to_what_was_bought_and_still_in_stock()
    {
        using var s = new TestShop();
        var item = s.NewItem("Oil seal kit", 1500);
        var supplier = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Seals House" });
        var p = s.Purchases.CreatePurchase(s.Admin, new PurchaseRequest
        {
            SupplierId = supplier.Id, PaidAccountId = s.CashId, PaidAmount = 0, Lines = { new PurchaseLineRequest { ItemId = item.Id, Qty = 5, UnitCost = 1150 } }
        });
        var lineId = s.Purchases.GetPurchase(p.Id)!.Lines.Single().Id;
        s.CashSale(s.Cashier, (item.Id, 4));
        PurchaseReturnRequest Ret(decimal q) => new() { PurchaseId = p.Id, Lines = { new PurchaseReturnLineRequest { PurchaseLineId = lineId, ItemId = item.Id, Qty = q, UnitPrice = 1150 } } };
        Fails(() => s.Purchases.ReturnPurchase(s.Admin, Ret(6)));   // more than bought
        Fails(() => s.Purchases.ReturnPurchase(s.Admin, Ret(2)));   // only 1 left in the shop
        s.Purchases.ReturnPurchase(s.Admin, Ret(1));
        Assert.Equal(0m, s.Item(item.Id).StockQty);
        Assert.Equal(4600m, s.Parties.GetParty(supplier.Id)!.Balance);
        Assert.Empty(s.Integrity.Check());
    }

    // ------------------------------------------------------------------ Parties
    [Fact]
    public void Customer_and_supplier_balances_follow_every_payment_and_advance()
    {
        using var s = new TestShop();
        var item = s.NewItem("Starter", 28000, 2, 24000);
        var cust = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Malik Workshop", CreditLimit = 100000 }, 10000);
        var sup = s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Supplier, Name = "Ravi Electric" }, 25000);
        Assert.Equal(10000m, cust.Balance);
        Assert.Equal(25000m, sup.Balance);

        s.Sales.CompleteSale(s.Cashier, new SaleRequest
        {
            CustomerId = cust.Id, Lines = { new SaleLineRequest { ItemId = item.Id, Qty = 1 } }, Payments = { new PaymentRequest { AccountId = s.CashId, Amount = 8000 } }
        });
        Assert.Equal(30000m, s.Parties.GetParty(cust.Id)!.Balance);
        s.Parties.ReceiveFromCustomer(s.Cashier, cust.Id, s.CashId, 35000, "cleared plus advance");
        Assert.Equal(-5000m, s.Parties.GetParty(cust.Id)!.Balance); // advance

        s.Parties.PaySupplier(s.Admin, sup.Id, s.CashId, 10000, null);
        Assert.Equal(15000m, s.Parties.GetParty(sup.Id)!.Balance);
        Fails(() => s.Parties.ReceiveFromCustomer(s.Cashier, cust.Id, s.CashId, 0, null));
        Fails(() => s.Parties.PaySupplier(s.Cashier, sup.Id, s.CashId, 100, null));
        Fails(() => s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "" }));
        Fails(() => s.Parties.SaveParty(s.Admin, new Party { Type = PartyType.Customer, Name = "Neg", CreditLimit = -1 }));
        Assert.Equal(8000m + 35000m - 10000m, s.Balance(s.CashId));
        Assert.Empty(s.Integrity.Check());
    }

    // ------------------------------------------------------------------ Accounts & expenses
    [Fact]
    public void Transfers_check_balance_and_expenses_check_amount_and_permission()
    {
        using var s = new TestShop();
        var item = s.NewItem("Gear oil", 1000, 50, 800);
        s.CashSale(s.Cashier, (item.Id, 10));
        Assert.Equal(10000m, s.Balance(s.CashId));
        Fails(() => s.Accounts.Transfer(s.Admin, s.CashId, s.BankId, 10001, null));
        Fails(() => s.Accounts.Transfer(s.Admin, s.CashId, s.CashId, 10, null));
        Fails(() => s.Accounts.Transfer(s.Admin, s.CashId, s.BankId, 0, null));
        Fails(() => s.Accounts.Transfer(s.Cashier, s.CashId, s.BankId, 100, null));
        s.Accounts.Transfer(s.Admin, s.CashId, s.BankId, 6000, "to bank");
        Assert.Equal(4000m, s.Balance(s.CashId));
        Assert.Equal(6000m, s.Balance(s.BankId));

        var cat = s.Expenses.GetCategories().First();
        Fails(() => s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, 0, null));
        Fails(() => s.Expenses.AddExpense(s.Admin, cat.Id, s.CashId, -50, null));
        Fails(() => s.Expenses.AddExpense(s.Admin, 9999, s.CashId, 50, null));
        s.Expenses.AddExpense(s.Admin, cat.Id, s.BankId, 1500, "electricity");
        Assert.Equal(4500m, s.Balance(s.BankId));
        Assert.Single(s.Expenses.GetExpenses(DateTime.Today.AddYears(-5), DateTime.Today.AddYears(5)));
        Assert.Empty(s.Integrity.Check());
    }

    // ------------------------------------------------------------------ Shifts
    [Fact]
    public void Shift_rules_double_open_close_without_open_and_excess()
    {
        using var s = new TestShop(openShift: false);
        Fails(() => s.Shifts.Close(s.Cashier, 0, null));
        s.Shifts.Open(s.Cashier, 0, null);
        Fails(() => s.Shifts.Open(s.Admin, 0, null));
        Fails(() => s.Shifts.Open(s.Cashier, -1, null));
        var item = s.NewItem("Bulb", 350, 20, 240);
        s.CashSale(s.Cashier, (item.Id, 4));
        var sum = s.Shifts.GetSummary(s.Shifts.GetOpenShift()!.Id);
        Assert.Equal(1400m, sum.ExpectedCash);
        Assert.Equal(1400m, sum.CashSales);
        Assert.Equal(1, sum.InvoiceCount);
        s.Shifts.Close(s.Cashier, 1500, "found 100 extra");   // excess 100
        Assert.Null(s.Shifts.GetOpenShift());
        Assert.Equal(1500m, s.Balance(s.CashId));
        Fails(() => s.CashSale(s.Cashier, (item.Id, 1)));      // no shift, no sale
        Assert.Empty(s.Integrity.Check());
    }

    // ------------------------------------------------------------------ Users & permissions
    [Fact]
    public void Cashier_is_limited_and_disabled_users_cannot_sign_in()
    {
        using var s = new TestShop();
        Assert.False(s.Cashier.Can(Permission.ViewCostAndProfit));
        Assert.False(s.Cashier.Can(Permission.ManageItems));
        Assert.False(s.Cashier.Can(Permission.OverrideDiscount));
        Assert.True(s.Cashier.Can(Permission.Pos));
        Fails(() => s.Users.SaveUser(s.Cashier, new User { Username = "x", FullName = "X", Role = Role.Admin, IsActive = true }, "1234"));

        Assert.Null(s.Users.Login("cashier", "wrong"));
        Assert.NotNull(s.Users.Login("cashier", "1234"));
        Assert.NotNull(s.Users.Login(" cashier ", "1234"));
        var user = s.Users.GetUsers().Single(u => u.Username == "cashier");
        user.IsActive = false;
        s.Users.SaveUser(s.Admin, user, null);
        Assert.Null(s.Users.Login("cashier", "1234"));
        Fails(() => s.Users.SaveUser(s.Admin, new User { Username = "admin", FullName = "Second admin", Role = Role.Admin, IsActive = true }, "1234"));
    }

    // ------------------------------------------------------------------ Settings & data safety
    [Fact]
    public void Old_placeholder_shop_name_is_replaced_but_a_real_name_is_kept()
    {
        using var s = new TestShop();
        s.Settings.Save(s.Admin, new Dictionary<string, string> { [SettingKeys.ShopName] = "Jutt Workshop" });
        s.Db.Initialize(s.Clock);
        Assert.Equal("CH Aslam Autos", s.Settings.Get(SettingKeys.ShopName));

        s.Settings.Save(s.Admin, new Dictionary<string, string> { [SettingKeys.ShopName] = "My Own Shop", [SettingKeys.ShopPhone] = "0300-1234567" });
        s.Db.Initialize(s.Clock);
        Assert.Equal("My Own Shop", s.Settings.Get(SettingKeys.ShopName));
        Assert.Equal("0300-1234567", s.Settings.Get(SettingKeys.ShopPhone));
        Assert.Equal("barcode", s.Settings.Get(SettingKeys.ReceiptCode));
        Assert.Equal("receipt", s.Settings.Get(SettingKeys.InvoicePaper));
    }

    [Fact]
    public void Integrity_check_catches_figures_changed_outside_the_program()
    {
        using var s = new TestShop();
        var item = s.NewItem("Liner", 4800, 6, 3900);
        s.CashSale(s.Cashier, (item.Id, 1));
        Assert.Empty(s.Integrity.Check());
        using (var con = new SqliteConnection($"Data Source={s.Db.FilePath}"))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = $"UPDATE Items SET StockQty = 50 WHERE Id = {item.Id}; UPDATE Accounts SET Balance = Balance + 999 WHERE Id = {s.CashId};";
            cmd.ExecuteNonQuery();
        }
        var issues = s.Integrity.Check();
        Assert.True(issues.Count >= 2, string.Join("\n", issues));
        s.Integrity.Repair(s.Admin);
        Assert.Empty(s.Integrity.Check());
        Assert.Equal(5m, s.Item(item.Id).StockQty);
        Assert.Equal(4800m, s.Balance(s.CashId));
    }
}
