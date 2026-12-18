using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Data;

public class PosDbContext : DbContext
{
    public PosDbContext(DbContextOptions<PosDbContext> options) : base(options) { }

    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<ShopShelf> ShopShelves => Set<ShopShelf>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<PaymentAccount> Accounts => Set<PaymentAccount>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleLine> SaleLines => Set<SaleLine>();
    public DbSet<SalePayment> SalePayments => Set<SalePayment>();
    public DbSet<SaleReturn> SaleReturns => Set<SaleReturn>();
    public DbSet<SaleReturnLine> SaleReturnLines => Set<SaleReturnLine>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<PurchaseLine> PurchaseLines => Set<PurchaseLine>();
    public DbSet<PurchaseReturn> PurchaseReturns => Set<PurchaseReturn>();
    public DbSet<PurchaseReturnLine> PurchaseReturnLines => Set<PurchaseReturnLine>();
    public DbSet<StockAdjustment> StockAdjustments => Set<StockAdjustment>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<MoneyTransaction> MoneyTransactions => Set<MoneyTransaction>();
    public DbSet<PartyTransaction> PartyTransactions => Set<PartyTransaction>();
    public DbSet<ExpenseCategory> ExpenseCategories => Set<ExpenseCategory>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<ItemUnitChange> ItemUnitChanges => Set<ItemUnitChange>();
    public DbSet<DocumentSequence> DocumentSequences => Set<DocumentSequence>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Every decimal is stored as exact TEXT by the SQLite provider. All arithmetic is done in C#.
        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(50).UseCollation("NOCASE");
            e.Property(x => x.FullName).HasMaxLength(100);
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).UseCollation("NOCASE");
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<ShopShelf>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(20).UseCollation("NOCASE");
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Notes).HasMaxLength(200);
        });

        b.Entity<Unit>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(50).UseCollation("NOCASE");
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Symbol).HasMaxLength(10);
        });

        b.Entity<Item>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(50).UseCollation("NOCASE");
            e.Property(x => x.Shelf).HasMaxLength(20).UseCollation("NOCASE");
            e.Property(x => x.Row).HasMaxLength(20).UseCollation("NOCASE");
            e.Property(x => x.Cabin).HasMaxLength(20).UseCollation("NOCASE");
            e.Ignore(x => x.LocationText);
            e.Ignore(x => x.HasLocation);
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Barcode).HasMaxLength(64);
            e.HasIndex(x => x.Barcode).IsUnique().HasFilter("Barcode IS NOT NULL");
            e.Property(x => x.Name).HasMaxLength(200).UseCollation("NOCASE");
            e.HasIndex(x => x.Name);
            e.HasIndex(x => x.CategoryId);
            e.Ignore(x => x.AverageCost);
            e.Ignore(x => x.MaxDiscountPerUnit);
            e.Ignore(x => x.MinimumSalePrice);
            e.Ignore(x => x.IsLowStock);
        });

        b.Entity<Party>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150).UseCollation("NOCASE");
            e.HasIndex(x => new { x.Type, x.Name });
            e.HasIndex(x => x.Phone);
        });

        b.Entity<PaymentAccount>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).UseCollation("NOCASE");
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Sale>(e =>
        {
            e.HasIndex(x => x.InvoiceNo).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.CustomerId);
            e.HasIndex(x => x.ShiftId);
            e.HasMany(x => x.Lines).WithOne(x => x.Sale).HasForeignKey(x => x.SaleId);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.SaleId);
            e.Ignore(x => x.TotalDiscount);
            e.Ignore(x => x.Profit);
        });
        b.Entity<SalePayment>(e => e.Property(x => x.Reference).HasMaxLength(40));
        b.Entity<SaleLine>(e =>
        {
            e.HasIndex(x => x.ItemId);
            e.Ignore(x => x.GrossAmount);
            e.Ignore(x => x.TotalDiscount);
        });

        b.Entity<SaleReturn>(e =>
        {
            e.HasIndex(x => x.ReturnNo).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.SaleId);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SaleReturnId);
        });
        b.Entity<SaleReturnLine>(e => e.HasIndex(x => x.ItemId));

        b.Entity<Purchase>(e =>
        {
            e.HasIndex(x => x.PurchaseNo).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.SupplierId);
            e.HasMany(x => x.Lines).WithOne(x => x.Purchase).HasForeignKey(x => x.PurchaseId);
        });
        b.Entity<PurchaseLine>(e =>
        {
            e.HasIndex(x => x.ItemId);
            e.Ignore(x => x.LandedUnitCost);
        });

        b.Entity<PurchaseReturn>(e =>
        {
            e.HasIndex(x => x.ReturnNo).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.PurchaseReturnId);
            e.Property(x => x.Reason).HasMaxLength(60);
            e.Ignore(x => x.Difference);
        });

        b.Entity<StockAdjustment>(e =>
        {
            e.HasIndex(x => x.AdjustmentNo).IsUnique();
            e.HasIndex(x => x.Date);
        });

        b.Entity<StockMovement>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.Date });
            e.HasIndex(x => x.Date);
        });

        b.Entity<MoneyTransaction>(e =>
        {
            e.HasIndex(x => new { x.AccountId, x.Date });
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.ShiftId);
        });

        b.Entity<PartyTransaction>(e =>
        {
            e.HasIndex(x => new { x.PartyId, x.Date });
            e.HasIndex(x => x.Date);
        });

        b.Entity<ExpenseCategory>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).UseCollation("NOCASE");
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Expense>(e =>
        {
            e.HasIndex(x => x.ExpenseNo).IsUnique();
            e.HasIndex(x => x.Date);
        });

        b.Entity<Shift>(e =>
        {
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.OpenedAt);
        });

        b.Entity<AuditLog>(e => e.HasIndex(x => x.Date));
        b.Entity<Setting>(e => e.HasKey(x => x.Key));
        b.Entity<ItemUnitChange>(e =>
        {
            e.HasIndex(x => new { x.ItemId, x.Date });
            e.Property(x => x.FromUnit).HasMaxLength(10);
            e.Property(x => x.ToUnit).HasMaxLength(10);
        });
        b.Entity<DocumentSequence>(e => e.HasKey(x => x.Prefix));

        // History is never deleted through cascades.
        foreach (var entity in b.Model.GetEntityTypes())
        {
            foreach (var fk in entity.GetForeignKeys())
                fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }
}

/// <summary>Used by the EF Core tools to create migrations.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<PosDbContext>
{
    public PosDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PosDbContext>().UseSqlite("Data Source=design.db").Options;
        return new PosDbContext(options);
    }
}
