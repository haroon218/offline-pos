using Microsoft.EntityFrameworkCore;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

public sealed class UserService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public UserService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public User? Login(string username, string password)
    {
        using var db = _db.Create();
        var user = db.Users.FirstOrDefault(u => u.Username == username.Trim());
        var ok = user != null && user.IsActive && PasswordHasher.Verify(password, user.PasswordHash, user.PasswordSalt);
        Ledger.Audit(db, user?.Id, ok ? "Login" : "LoginFailed", username.Trim(), _clock.Now);
        db.SaveChanges();
        return ok ? user : null;
    }

    public List<User> GetUsers()
    {
        using var db = _db.Create();
        return db.Users.AsNoTracking().OrderBy(u => u.Username).ToList();
    }

    public User SaveUser(Actor actor, User input, string? newPassword)
    {
        actor.Demand(Permission.ManageUsers);
        var username = input.Username.Trim();
        if (username.Length < 3) throw new BusinessException("Username must be at least 3 characters.");
        if (string.IsNullOrWhiteSpace(input.FullName)) throw new BusinessException("Full name is required.");
        using var db = _db.Create();
        if (db.Users.Any(u => u.Username == username && u.Id != input.Id)) throw new BusinessException("This username is taken.");
        User user;
        if (input.Id == 0)
        {
            if (string.IsNullOrEmpty(newPassword)) throw new BusinessException("Password is required for a new user.");
            user = new User { CreatedAt = _clock.Now };
            db.Users.Add(user);
        }
        else
        {
            user = db.Users.Find(input.Id) ?? throw new BusinessException("User not found.");
            bool losesAdmin = user.Role == Role.Admin && (input.Role != Role.Admin || !input.IsActive);
            if (losesAdmin && db.Users.Count(u => u.Role == Role.Admin && u.IsActive) <= 1)
                throw new BusinessException("At least one active administrator is required.");
        }
        user.Username = username;
        user.FullName = input.FullName.Trim();
        user.Role = input.Role;
        user.IsActive = input.IsActive;
        if (!string.IsNullOrEmpty(newPassword))
        {
            ValidatePassword(newPassword);
            (user.PasswordHash, user.PasswordSalt) = PasswordHasher.Hash(newPassword);
            user.MustChangePassword = input.Id != 0 || input.MustChangePassword;
        }
        Ledger.Audit(db, actor.UserId, "UserSaved", $"{user.Username} ({user.Role})", _clock.Now);
        db.SaveChanges();
        return user;
    }

    public void ChangeOwnPassword(int userId, string currentPassword, string newPassword)
    {
        using var db = _db.Create();
        var user = db.Users.Find(userId) ?? throw new BusinessException("User not found.");
        if (!PasswordHasher.Verify(currentPassword, user.PasswordHash, user.PasswordSalt))
            throw new BusinessException("Current password is incorrect.");
        ValidatePassword(newPassword);
        if (newPassword == currentPassword) throw new BusinessException("Choose a different password.");
        (user.PasswordHash, user.PasswordSalt) = PasswordHasher.Hash(newPassword);
        user.MustChangePassword = false;
        Ledger.Audit(db, userId, "PasswordChanged", user.Username, _clock.Now);
        db.SaveChanges();
    }

    private static void ValidatePassword(string password)
    {
        if (password.Length < 4) throw new BusinessException("Password must be at least 4 characters.");
    }
}

public sealed class SettingsService
{
    private readonly Database _db;

    public SettingsService(Database db) => _db = db;

    public Dictionary<string, string> GetAll()
    {
        using var db = _db.Create();
        var dict = SettingKeys.Defaults.ToDictionary(k => k.Key, v => v.Value);
        foreach (var s in db.Settings.AsNoTracking()) dict[s.Key] = s.Value ?? "";
        return dict;
    }

    public string Get(string key)
    {
        using var db = _db.Create();
        return db.Settings.Find(key)?.Value ?? (SettingKeys.Defaults.TryGetValue(key, out var d) ? d : "");
    }

    public void Save(Actor? actor, IDictionary<string, string> values)
    {
        actor?.Demand(Permission.ManageSettings);
        using var db = _db.Create();
        foreach (var kv in values)
        {
            var s = db.Settings.Find(kv.Key);
            if (s == null) db.Settings.Add(new Setting { Key = kv.Key, Value = kv.Value });
            else s.Value = kv.Value;
        }
        db.SaveChanges();
    }
}

public sealed record IntegrityIssue(string Area, string Name, decimal Expected, decimal Found);

/// <summary>Rebuilds every cached balance from the ledgers and reports any difference.</summary>
public sealed class IntegrityService
{
    private readonly Database _db;
    private readonly IClock _clock;

    public IntegrityService(Database db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public List<IntegrityIssue> Check() => Run(fix: false, actor: null);

    public List<IntegrityIssue> Repair(Actor actor)
    {
        actor.Demand(Permission.ManageSettings);
        return Run(fix: true, actor);
    }

    private List<IntegrityIssue> Run(bool fix, Actor? actor)
    {
        var issues = new List<IntegrityIssue>();
        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();

        var moves = db.StockMovements.AsNoTracking()
            .Select(m => new { m.ItemId, m.QtyIn, m.QtyOut, m.ValueIn, m.ValueOut }).ToList()
            .GroupBy(m => m.ItemId)
            .ToDictionary(g => g.Key, g => (Qty: g.Sum(x => x.QtyIn - x.QtyOut), Value: g.Sum(x => x.ValueIn - x.ValueOut)));
        foreach (var item in db.Items)
        {
            moves.TryGetValue(item.Id, out var m);
            if (item.StockQty != m.Qty)
            {
                issues.Add(new IntegrityIssue("Stock qty", item.Name, m.Qty, item.StockQty));
                if (fix) item.StockQty = m.Qty;
            }
            if (item.StockValue != m.Value)
            {
                issues.Add(new IntegrityIssue("Stock value", item.Name, m.Value, item.StockValue));
                if (fix) item.StockValue = m.Value;
            }
            if (m.Qty < 0) issues.Add(new IntegrityIssue("Negative stock", item.Name, 0, m.Qty));
        }

        var money = db.MoneyTransactions.AsNoTracking().Select(t => new { t.AccountId, t.AmountIn, t.AmountOut }).ToList()
            .GroupBy(t => t.AccountId).ToDictionary(g => g.Key, g => g.Sum(x => x.AmountIn - x.AmountOut));
        foreach (var acc in db.Accounts)
        {
            money.TryGetValue(acc.Id, out var bal);
            if (acc.Balance != bal)
            {
                issues.Add(new IntegrityIssue("Account balance", acc.Name, bal, acc.Balance));
                if (fix) acc.Balance = bal;
            }
        }

        var partyTx = db.PartyTransactions.AsNoTracking().Select(t => new { t.PartyId, t.Debit, t.Credit }).ToList()
            .GroupBy(t => t.PartyId).ToDictionary(g => g.Key, g => (Debit: g.Sum(x => x.Debit), Credit: g.Sum(x => x.Credit)));
        foreach (var p in db.Parties)
        {
            partyTx.TryGetValue(p.Id, out var t);
            var bal = Ledger.SignedBalanceChange(p.Type, t.Debit, t.Credit);
            if (p.Balance != bal)
            {
                issues.Add(new IntegrityIssue(p.Type == PartyType.Customer ? "Customer balance" : "Supplier balance", p.Name, bal, p.Balance));
                if (fix) p.Balance = bal;
            }
        }

        // Every invoice must equal the sum of its lines and payments.
        var sales = db.Sales.AsNoTracking().Include(s => s.Lines).Include(s => s.Payments).AsSplitQuery().ToList();
        foreach (var s in sales)
        {
            var lines = s.Lines.Sum(l => l.LineTotal) + s.ServiceCharge;
            if (lines != s.Total) issues.Add(new IntegrityIssue("Invoice lines", s.InvoiceNo, s.Total, lines));
            var paid = s.Payments.Sum(p => p.Amount);
            if (paid + s.CreditAmount != s.Total) issues.Add(new IntegrityIssue("Invoice payments", s.InvoiceNo, s.Total, paid + s.CreditAmount));
        }

        if (fix && issues.Count > 0)
        {
            Ledger.Audit(db, actor!.UserId, "IntegrityRepair", $"{issues.Count} cached values rebuilt from ledgers", _clock.Now);
            db.SaveChanges();
        }
        tx.Commit();
        return issues;
    }
}

public sealed class AuditService
{
    private readonly Database _db;

    private readonly IClock _clock;

    public AuditService(Database db, IClock? clock = null)
    {
        _db = db;
        _clock = clock ?? new SystemClock();
    }

    /// <summary>Opens the cash drawer by hand (no sale). Checks the permission and records who did it and why.</summary>
    public void LogDrawerOpen(Actor actor, string? reason)
    {
        actor.Demand(Permission.OpenDrawer);
        Log(actor, CashDrawerRules.ManualOpenAction, string.IsNullOrWhiteSpace(reason) ? "No reason given" : reason.Trim());
    }

    public void Log(Actor? actor, string action, string? details)
    {
        using var db = _db.Create();
        Ledger.Audit(db, actor?.UserId, action, details, _clock.Now);
        db.SaveChanges();
    }

    public List<(AuditLog Log, string User)> Get(DateTime from, DateTime to)
    {
        using var db = _db.Create();
        var start = DateRange.From(from);
        var end = DateRange.ToExclusive(to);
        var users = db.Users.AsNoTracking().ToDictionary(u => u.Id, u => u.Username);
        return db.AuditLogs.AsNoTracking().Where(a => a.Date >= start && a.Date < end).OrderByDescending(a => a.Id).ToList()
            .Select(a => (a, a.UserId != null && users.TryGetValue(a.UserId.Value, out var n) ? n : "")).ToList();
    }
}

/// <summary>Daily automatic backups with rotation.</summary>
public sealed class BackupService
{
    private readonly Database _db;
    private readonly SettingsService _settings;
    private readonly IClock _clock;
    public const int KeepCount = 60;

    public BackupService(Database db, SettingsService settings, IClock clock)
    {
        _db = db;
        _settings = settings;
        _clock = clock;
    }

    public string DefaultFolder => Path.Combine(Path.GetDirectoryName(_db.FilePath)!, "Backups");

    public string BackupFolder
    {
        get
        {
            var f = _settings.Get(SettingKeys.BackupFolder);
            return string.IsNullOrWhiteSpace(f) ? DefaultFolder : f;
        }
    }

    /// <summary>Creates a backup in the backup folder (and the extra folder if set). Returns the main file path.</summary>
    public string BackupNow(string reason = "manual")
    {
        var name = $"pos-{_clock.Now:yyyyMMdd-HHmmss}-{reason}.db";
        var path = Path.Combine(BackupFolder, name);
        _db.BackupTo(path);
        Rotate(BackupFolder);
        var extra = _settings.Get(SettingKeys.ExtraBackupFolder);
        if (!string.IsNullOrWhiteSpace(extra))
        {
            try
            {
                if (Directory.Exists(Path.GetPathRoot(extra)))
                {
                    Directory.CreateDirectory(extra);
                    File.Copy(path, Path.Combine(extra, name), overwrite: true);
                    Rotate(extra);
                }
            }
            catch (IOException) { /* USB drive missing or full: the main backup still exists. */ }
            catch (UnauthorizedAccessException) { }
        }
        return path;
    }

    /// <summary>Makes one backup per day the first time it is called that day.</summary>
    public bool AutoBackupIfDue()
    {
        var today = _clock.Now.ToString("yyyy-MM-dd");
        if (_settings.Get(SettingKeys.LastAutoBackup) == today) return false;
        BackupNow("auto");
        _settings.Save(null, new Dictionary<string, string> { [SettingKeys.LastAutoBackup] = today });
        return true;
    }

    public List<FileInfo> ListBackups()
    {
        var dir = new DirectoryInfo(BackupFolder);
        return dir.Exists ? dir.GetFiles("pos-*.db").OrderByDescending(f => f.Name).ToList() : new List<FileInfo>();
    }

    public void Restore(Actor actor, string file)
    {
        actor.Demand(Permission.ManageSettings);
        BackupNow("before-restore");
        _db.RestoreFrom(file);
    }

    private static void Rotate(string folder)
    {
        var files = new DirectoryInfo(folder).GetFiles("pos-*.db").OrderByDescending(f => f.Name).ToList();
        foreach (var f in files.Skip(KeepCount))
        {
            try { f.Delete(); } catch (IOException) { }
        }
    }
}
