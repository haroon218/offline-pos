using Microsoft.Data.Sqlite;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.Tests;

public sealed class FakeClock : IClock
{
    public DateTime Now { get; set; } = new(2026, 3, 10, 9, 0, 0);
    public void Advance(TimeSpan t) => Now = Now.Add(t);
}

/// <summary>A fresh shop on a real SQLite file for each test.</summary>
public sealed class TestShop : IDisposable
{
    public string Folder { get; }
    public FakeClock Clock { get; } = new();
    public Database Db { get; }
    public CatalogService Catalog { get; }
    public SalesService Sales { get; }
    public PurchaseService Purchases { get; }
    public PartyService Parties { get; }
    public AccountService Accounts { get; }
    public ExpenseService Expenses { get; }
    public ShiftService Shifts { get; }
    public UserService Users { get; }
    public SettingsService Settings { get; }
    public IntegrityService Integrity { get; }
    public ReportService Reports { get; }
    public BackupService Backup { get; }
    public ImportService Import { get; }

    public Actor Admin { get; }
    public Actor Cashier { get; }
    public int CashId { get; }
    public int BankId { get; }
    public int CategoryId { get; }
    public int PcsUnit { get; }
    public int KgUnit { get; }

    public TestShop(bool openShift = true)
    {
        Folder = Path.Combine(Path.GetTempPath(), "offlinepos-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        Db = new Database(Path.Combine(Folder, "pos.db"));
        Db.Initialize(Clock);
        Catalog = new CatalogService(Db, Clock);
        Sales = new SalesService(Db, Clock);
        Purchases = new PurchaseService(Db, Clock);
        Parties = new PartyService(Db, Clock);
        Accounts = new AccountService(Db, Clock);
        Expenses = new ExpenseService(Db, Clock);
        Shifts = new ShiftService(Db, Clock);
        Users = new UserService(Db, Clock);
        Settings = new SettingsService(Db);
        Integrity = new IntegrityService(Db, Clock);
        Reports = new ReportService(Db, Clock);
        Backup = new BackupService(Db, Settings, Clock);
        Import = new ImportService(Db, Catalog, Parties);

        var admin = Users.Login("admin", Database.DefaultAdminPassword)!;
        Admin = new Actor(admin.Id, Role.Admin, "admin");
        var cashierUser = Users.SaveUser(Admin, new User { Username = "cashier", FullName = "Cashier One", Role = Role.Cashier, IsActive = true }, "1234");
        Cashier = new Actor(cashierUser.Id, Role.Cashier, "cashier");

        var accounts = Accounts.GetAccounts();
        CashId = accounts.Single(a => a.IsSystem).Id;
        BankId = accounts.Single(a => !a.IsSystem).Id;
        CategoryId = Catalog.GetCategories().First().Id;
        var units = Catalog.GetUnits();
        PcsUnit = units.Single(u => u.Symbol == "pcs").Id;
        KgUnit = units.Single(u => u.Symbol == "kg").Id;

        if (openShift) Shifts.Open(Cashier, 0, null);
    }

    public Item NewItem(string name, decimal salePrice, decimal openingQty = 0, decimal cost = 0,
        DiscountType discType = DiscountType.None, decimal discValue = 0, decimal reorder = 0, bool kg = false, string? barcode = null)
    {
        return Catalog.SaveItem(Admin, new ItemInput
        {
            Code = Catalog.SuggestCode(), Barcode = barcode, Name = name, CategoryId = CategoryId, UnitId = kg ? KgUnit : PcsUnit,
            SalePrice = salePrice, CostPrice = cost, MaxDiscountType = discType, MaxDiscountValue = discValue,
            ReorderLevel = reorder, OpeningQty = openingQty
        });
    }

    /// <summary>The next user takes over the drawer (counting exactly what is expected), like at a real hand-over.</summary>
    public void HandShiftTo(Actor actor)
    {
        var open = Shifts.GetOpenShift();
        if (open == null) Shifts.Open(actor, Shifts.SystemCash(), null);
        else if (open.UserId != actor.UserId) Shifts.TakeOver(actor, Shifts.GetSummary(open.Id).ExpectedCash, null);
    }

    public Item Item(int id) => Catalog.GetItem(id)!;

    public decimal Balance(int accountId) => Accounts.GetAccounts(true).Single(a => a.Id == accountId).Balance;

    public SaleResult CashSale(Actor actor, params (int ItemId, decimal Qty)[] lines) =>
        Sales.CompleteSale(actor, new SaleRequest
        {
            Lines = lines.Select(l => new SaleLineRequest { ItemId = l.ItemId, Qty = l.Qty }).ToList(),
            Payments = { new PaymentRequest { AccountId = CashId, Amount = 1_000_000 } }
        });

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Folder, true); } catch (IOException) { }
    }
}
