using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.Core.Data;

/// <summary>Owns the SQLite file. Creates short-lived contexts for each unit of work.</summary>
public sealed class Database
{
    /// <summary>
    /// Password of the first "admin" user of a new shop. It is not shown anywhere in the program;
    /// at the first sign-in the owner is asked to choose their own.
    /// </summary>
    public const string DefaultAdminPassword = "Asdzxc@123";

    public string FilePath { get; }
    public string ConnectionString { get; }
    private readonly DbContextOptions<PosDbContext> _options;

    public Database(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            ForeignKeys = true,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 30
        }.ToString();
        _options = new DbContextOptionsBuilder<PosDbContext>()
            .UseSqlite(ConnectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.TrackAll)
            .Options;
    }

    public PosDbContext Create() => new(_options);

    /// <summary>Applies migrations, switches on WAL and seeds the defaults on a new database.</summary>
    public void Initialize(IClock clock)
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var db = Create();
        db.Database.Migrate();
        db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        Seed(db, clock);
        FixFirstCashCount(db);
        ClassifyOpeningStockAdjustments(db, clock);
    }

    /// <summary>
    /// Stock added or corrected for an item before its first purchase or sale is the item's opening balance
    /// (valued at cost, not income). Older versions counted such adjustments as a gain or loss; they are
    /// classified as opening stock here. Damage, loss, expiry and internal use stay as losses.
    /// </summary>
    private static void ClassifyOpeningStockAdjustments(PosDbContext db, IClock clock)
    {
        var candidates = db.StockAdjustments
            .Where(a => a.Reason == AdjustmentReason.Found || a.Reason == AdjustmentReason.CountCorrection || a.Reason == AdjustmentReason.Other)
            .ToList();
        if (candidates.Count == 0) return;
        foreach (var adj in candidates)
        {
            var mv = db.StockMovements.FirstOrDefault(m => m.RefId == adj.Id && m.RefNo == adj.AdjustmentNo &&
                (m.Type == StockMovementType.AdjustmentIn || m.Type == StockMovementType.AdjustmentOut));
            if (mv == null || CatalogService.HasTrading(db, adj.ItemId, mv.Id)) continue;
            adj.Reason = AdjustmentReason.OpeningStock;
            mv.Type = StockMovementType.Opening;
            Ledger.Audit(db, adj.UserId, "OpeningStock", $"{adj.AdjustmentNo} {adj.ItemName}: entered before the item's first purchase or sale, classified as opening stock", clock.Now);
        }
        db.SaveChanges();
    }

    /// <summary>
    /// Older versions recorded the very first count of the drawer as "cash excess", which showed as profit.
    /// That first count is the money the shop started with, so it is turned into the cash opening balance.
    /// </summary>
    private static void FixFirstCashCount(PosDbContext db)
    {
        var cash = db.Accounts.FirstOrDefault(a => a.IsSystem);
        if (cash == null) return;
        var first = db.MoneyTransactions.Where(t => t.AccountId == cash.Id).OrderBy(t => t.Id).FirstOrDefault();
        if (first is not { Type: MoneyTxnType.CashShortExcess, RefNo: "SHIFT-OPEN", AmountOut: 0 } || first.AmountIn <= 0) return;
        first.Type = MoneyTxnType.OpeningBalance;
        first.Description = "Opening cash in drawer";
        db.SaveChanges();
    }

    private static void Seed(PosDbContext db, IClock clock)
    {
        var now = clock.Now;
        if (!db.Units.Any())
        {
            db.Units.AddRange(
                new Unit { Name = "Piece", Symbol = "pcs" },
                new Unit { Name = "Kilogram", Symbol = "kg", AllowDecimal = true },
                new Unit { Name = "Gram", Symbol = "g", AllowDecimal = true },
                new Unit { Name = "Litre", Symbol = "ltr", AllowDecimal = true },
                new Unit { Name = "Meter", Symbol = "m", AllowDecimal = true },
                new Unit { Name = "Box", Symbol = "box" },
                new Unit { Name = "Dozen", Symbol = "dz" },
                new Unit { Name = "Pack", Symbol = "pack" },
                new Unit { Name = "Set", Symbol = "set" },
                new Unit { Name = "Pair", Symbol = "pair" });
        }
        if (!db.Categories.Any())
            db.Categories.Add(new Category { Name = "General" });
        if (!db.Accounts.Any())
        {
            db.Accounts.Add(new PaymentAccount { Name = "Cash", Type = AccountType.Cash, IsSystem = true });
            db.Accounts.Add(new PaymentAccount { Name = "Bank / Card", Type = AccountType.Bank });
        }
        if (!db.ExpenseCategories.Any())
        {
            foreach (var n in new[] { "Rent", "Electricity", "Salaries", "Tea & Refreshment", "Transport",
                                      "Maintenance", "Stationery", "Miscellaneous" })
                db.ExpenseCategories.Add(new ExpenseCategory { Name = n });
        }
        if (!db.Users.Any())
        {
            var (hash, salt) = PasswordHasher.Hash(DefaultAdminPassword);
            db.Users.Add(new User
            {
                Username = "admin", FullName = "Administrator", Role = Role.Admin,
                PasswordHash = hash, PasswordSalt = salt, MustChangePassword = true, CreatedAt = now
            });
        }
        if (!db.Settings.Any())
        {
            foreach (var kv in SettingKeys.Defaults)
                db.Settings.Add(new Setting { Key = kv.Key, Value = kv.Value });
        }
        // Earlier test builds shipped with a placeholder shop name and footer; replace them if never changed.
        foreach (var (key, old) in new[] { (SettingKeys.ShopName, "Jutt Workshop"), (SettingKeys.ReceiptFooter, "Thank you for your business! Keep this receipt for returns.") })
        {
            var st = db.Settings.FirstOrDefault(x => x.Key == key);
            if (st != null && st.Value == old) st.Value = SettingKeys.Defaults[key];
        }
        db.SaveChanges();
    }

    /// <summary>Copies the live database to <paramref name="destinationFile"/> using SQLite's online backup.</summary>
    public void BackupTo(string destinationFile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationFile))!);
        if (File.Exists(destinationFile)) File.Delete(destinationFile);
        using var source = new SqliteConnection(ConnectionString);
        using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destinationFile, Pooling = false }.ToString());
        source.Open();
        dest.Open();
        source.BackupDatabase(dest);
        dest.Close();
        SqliteConnection.ClearPool(dest);
    }

    /// <summary>Replaces the live database with a backup file. The caller must restart the application.</summary>
    public void RestoreFrom(string backupFile)
    {
        if (!File.Exists(backupFile)) throw new BusinessException("Backup file not found.");
        // Validate it is a POS database before touching the live file.
        using (var test = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        {
            test.Open();
            using var cmd = test.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('Items','Sales','StockMovements')";
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 3) throw new BusinessException("The selected file is not a valid POS backup.");
        }
        SqliteConnection.ClearAllPools();
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = FilePath, Pooling = false }.ToString());
        source.Open();
        dest.Open();
        source.BackupDatabase(dest);
        SqliteConnection.ClearAllPools();
    }
}

public static class PasswordHasher
{
    private const int Iterations = 100_000;

    public static (string Hash, string Salt) Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    public static bool Verify(string password, string hash, string salt)
    {
        try
        {
            var computed = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), Iterations, HashAlgorithmName.SHA256, 32);
            return CryptographicOperations.FixedTimeEquals(computed, Convert.FromBase64String(hash));
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

public static class SettingKeys
{
    public const string ShopName = "ShopName";
    public const string ShopAddress = "ShopAddress";
    public const string ShopPhone = "ShopPhone";
    public const string ReceiptFooter = "ReceiptFooter";
    public const string CurrencySymbol = "CurrencySymbol";
    public const string ReceiptPrinter = "ReceiptPrinter";
    public const string ReceiptWidthMm = "ReceiptWidthMm";
    public const string AutoPrintReceipt = "AutoPrintReceipt";
    public const string LabelPrinter = "LabelPrinter";
    public const string LabelWidthMm = "LabelWidthMm";
    public const string LabelHeightMm = "LabelHeightMm";
    public const string BackupFolder = "BackupFolder";
    public const string ExtraBackupFolder = "ExtraBackupFolder";
    public const string LastAutoBackup = "LastAutoBackup";
    public const string RequireShiftForSales = "RequireShiftForSales";
    /// <summary>"builtin" (tractor mark), "custom" (logo.png in the data folder) or "none".</summary>
    public const string ShopLogo = "ShopLogo";
    public const string ShopTagline = "ShopTagline";
    /// <summary>"en" or "ur".</summary>
    public const string Language = "Language";
    /// <summary>Code printed at the end of the receipt so it can be scanned for returns: "barcode", "qr", "both" or "none".</summary>
    public const string ReceiptCode = "ReceiptCode";
    /// <summary>What a sale prints: "receipt" (thermal roll) or "a4" (full-page invoice).</summary>
    public const string InvoicePaper = "InvoicePaper";
    /// <summary>Optional tax registration (NTN / STRN) shown on invoices.</summary>
    public const string ShopTaxNo = "ShopTaxNo";
    /// <summary>"off" or "on": open the cash drawer (connected to the receipt printer) for cash in/out.</summary>
    public const string CashDrawer = "CashDrawer";
    /// <summary>"on" = send the paper-cut command to the receipt printer after each slip.</summary>
    public const string ReceiptCut = "ReceiptCut";
    /// <summary>Printer for A4 invoices, slips and reports ("" = Windows default printer).</summary>
    public const string A4Printer = "A4Printer";
    /// <summary>"true": every Print button shows the printer choice first (with the right printer selected). "false": print straight away.</summary>
    public const string AskPrinter = "AskPrinter";
    /// <summary>Screen size of the app: "auto" fits the screen; "80" … "125" is a fixed zoom in percent.</summary>
    public const string UiZoom = "UiZoom";

    public static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        [ShopName] = "CH Aslam Autos",
        [ShopTagline] = "Tractor & Auto Parts",
        [ShopLogo] = "builtin",
        [Language] = "en",
        [ShopAddress] = "",
        [ShopPhone] = "",
        [ReceiptFooter] = "Thank you for your business!",
        [ReceiptCode] = "barcode",
        [InvoicePaper] = "receipt",
        [ShopTaxNo] = "",
        [CashDrawer] = "off",
        [ReceiptCut] = "on",
        [A4Printer] = "",
        [AskPrinter] = "true",
        [UiZoom] = "auto",
        [CurrencySymbol] = "Rs",
        [ReceiptPrinter] = "",
        [ReceiptWidthMm] = "80",
        [AutoPrintReceipt] = "true",
        [LabelPrinter] = "",
        [LabelWidthMm] = "38",
        [LabelHeightMm] = "25",
        [BackupFolder] = "",
        [ExtraBackupFolder] = "",
        [LastAutoBackup] = "",
        [RequireShiftForSales] = "true",
    };
}
