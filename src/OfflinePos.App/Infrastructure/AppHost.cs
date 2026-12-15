using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Infrastructure;

/// <summary>The computer's clock. The self-test moves it back to create a month of demo history.</summary>
public sealed class AppClock : IClock
{
    public TimeSpan Offset { get; set; }
    public DateTime Now => DateTime.Now + Offset;
}

/// <summary>Application-wide services. Created once at startup.</summary>
public static class AppHost
{
    public static string DataFolder { get; private set; } = "";
    public static Database Db { get; private set; } = null!;
    public static AppClock Clock { get; } = new();
    public static CatalogService Catalog { get; private set; } = null!;
    public static SalesService Sales { get; private set; } = null!;
    public static PurchaseService Purchases { get; private set; } = null!;
    public static PartyService Parties { get; private set; } = null!;
    public static AccountService Accounts { get; private set; } = null!;
    public static ExpenseService Expenses { get; private set; } = null!;
    public static ShiftService Shifts { get; private set; } = null!;
    public static UserService Users { get; private set; } = null!;
    public static SettingsService Settings { get; private set; } = null!;
    public static IntegrityService Integrity { get; private set; } = null!;
    public static ReportService Reports { get; private set; } = null!;
    public static BackupService Backup { get; private set; } = null!;
    public static AuditService Audit { get; private set; } = null!;
    public static ImportService Import { get; private set; } = null!;
    public static DocumentService Documents { get; private set; } = null!;
    public static Session Session { get; } = new();

    public static void Initialize(string? dataFolder = null)
    {
        DataFolder = dataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfflinePOS");
        Directory.CreateDirectory(DataFolder);
        Db = new Database(Path.Combine(DataFolder, "pos.db"));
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
        Audit = new AuditService(Db, Clock);
        Import = new ImportService(Db, Catalog, Parties);
        Documents = new DocumentService(Db);
        Session.RefreshSettings();
    }
}

/// <summary>The signed-in user, cached settings and the current shift.</summary>
public sealed partial class Session : ObservableObject
{
    [ObservableProperty] private User? _user;
    [ObservableProperty] private Shift? _openShift;
    [ObservableProperty] private string _shopName = "";
    [ObservableProperty] private string _currency = "Rs";
    [ObservableProperty] private string _tagline = "";
    /// <summary>Colour logo for screens (null when the shop chose no logo).</summary>
    [ObservableProperty] private System.Windows.Media.ImageSource? _logo;

    public Dictionary<string, string> Settings { get; private set; } = new();

    public Actor Actor => User == null
        ? throw new BusinessException("Not signed in.")
        : new Actor(User.Id, User.Role, User.FullName);

    public bool Can(Permission p) => User != null && Permissions.Allows(User.Role, p);

    public string Setting(string key) => Settings.TryGetValue(key, out var v) ? v : "";

    public bool SettingBool(string key) => string.Equals(Setting(key), "true", StringComparison.OrdinalIgnoreCase);

    public void RefreshSettings()
    {
        Settings = AppHost.Settings.GetAll();
        ShopName = Setting(SettingKeys.ShopName);
        Currency = Setting(SettingKeys.CurrencySymbol);
        Tagline = Setting(SettingKeys.ShopTagline);
        Logo = Branding.ScreenLogo();
    }

    public void RefreshShift()
    {
        OpenShift = AppHost.Shifts.GetOpenShift();
        OnPropertyChanged(nameof(IsMyShift));
    }

    /// <summary>True when the open shift belongs to the signed-in user (only they can sell on it).</summary>
    public bool IsMyShift => OpenShift != null && User != null && OpenShift.UserId == User.Id;

    /// <summary>The name of the user whose shift is open, when it is somebody else's.</summary>
    public string? OtherShiftOwner => OpenShift != null && !IsMyShift ? OpenShift.User?.FullName ?? "" : null;

    partial void OnUserChanged(User? value) => OnPropertyChanged(nameof(IsMyShift));
}
