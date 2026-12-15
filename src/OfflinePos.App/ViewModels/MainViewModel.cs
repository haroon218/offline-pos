using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;

namespace OfflinePos.App.ViewModels;

public sealed partial class NavItem : ObservableObject
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Glyph { get; init; }
    public required Func<ViewModelBase> Factory { get; init; }
    public string? Group { get; init; }
    public ViewModelBase? Instance { get; set; }
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private int _badge;
}

public sealed partial class MainViewModel : ViewModelBase
{
    public static MainViewModel? Instance { get; private set; }

    public ObservableCollection<NavItem> Items { get; } = new();
    [ObservableProperty] private ViewModelBase? _current;
    [ObservableProperty] private NavItem? _selected;
    [ObservableProperty] private string _clock = "";
    [ObservableProperty] private string _shiftText = "";
    [ObservableProperty] private bool _shiftOpen;

    public Session S => Session;
    public string UserName => Session.User?.FullName ?? "";
    public string UserRole => Session.User?.Role.ToString() ?? "";
    public string Initials => string.Concat((Session.User?.FullName ?? "?").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));

    private readonly DispatcherTimer _timer;

    public MainViewModel()
    {
        Instance = this;
        void Add(string key, string title, string glyph, Permission p, Func<ViewModelBase> f, string? group = null)
        {
            if (Session.Can(p)) Items.Add(new NavItem { Key = key, Title = title, Glyph = glyph, Factory = f, Group = group });
        }
        Add("dashboard", "Dashboard", "", Permission.Pos, () => new DashboardViewModel());
        Add("pos", "Point of Sale", "", Permission.Pos, () => new PosViewModel());
        Add("sales", "Sales & Returns", "", Permission.ViewSales, () => new SalesHistoryViewModel());
        Add("items", "Items & Stock", "", Permission.ManageItems, () => new ItemsViewModel());
        Add("purchases", "Purchases", "", Permission.ManagePurchases, () => new PurchasesViewModel());
        Add("adjust", "Stock Adjustments", "", Permission.AdjustStock, () => new StockAdjustmentsViewModel());
        Add("customers", "Customers", "", Permission.Pos, () => new PartiesViewModel(Core.Domain.PartyType.Customer));
        Add("suppliers", "Suppliers", "", Permission.ManageParties, () => new PartiesViewModel(Core.Domain.PartyType.Supplier));
        Add("expenses", "Expenses", "", Permission.ManageExpenses, () => new ExpensesViewModel());
        Add("accounts", "Cash & Bank", "", Permission.ManageAccounts, () => new AccountsViewModel());
        Add("shift", "Shift / Day Close", "", Permission.Pos, () => new ShiftViewModel());
        Add("reports", "Reports", "", Permission.ViewReports, () => new ReportsViewModel());
        Add("users", "Users", "", Permission.ManageUsers, () => new UsersViewModel());
        Add("settings", "Settings", "", Permission.ManageSettings, () => new SettingsViewModel());

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
        Session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(Session.OpenShift) or nameof(Session.User)) UpdateShift(); };
        UpdateShift();
        Navigate(Session.Can(Permission.ViewReports) ? "dashboard" : "pos");
    }

    private void Tick() => Clock = DateTime.Now.ToString("ddd, dd MMM  ·  hh:mm tt");

    private void UpdateShift()
    {
        var s = Session.OpenShift;
        ShiftOpen = Session.IsMyShift;
        ShiftText = s == null ? Loc.T("No shift open")
            : Session.IsMyShift ? Loc.T($"Your shift since {s.OpenedAt:hh:mm tt}")
            : Loc.T($"Shift of {Session.OtherShiftOwner} is open");
    }

    partial void OnSelectedChanged(NavItem? oldValue, NavItem? newValue)
    {
        if (oldValue != null) oldValue.IsSelected = false;
        if (newValue == null) return;
        newValue.IsSelected = true;
        try
        {
            newValue.Instance ??= newValue.Factory();
            Current = newValue.Instance;
            newValue.Instance.OnActivated();
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }

    public void Navigate(string key)
    {
        var item = Items.FirstOrDefault(i => i.Key == key);
        if (item == null) return;
        if (Selected == item) item.Instance?.OnActivated();
        else Selected = item;
    }

    [RelayCommand]
    private void Go(NavItem item) => Selected = item;

    [RelayCommand]
    private void SignOut()
    {
        if (Items.FirstOrDefault(i => i.Key == "pos")?.Instance is PosViewModel pos && pos.HasItems &&
            !Dialogs.Confirm("There are items in the current bill. Sign out anyway? The bill will be lost.")) return;
        _timer.Stop();
        ((App)Application.Current).SignOut();
    }

    [RelayCommand]
    private void ChangePassword()
    {
        var w = new ChangePasswordWindow(Session.User!.Id);
        if (Dialogs.ShowDialog(w) == true) Dialogs.Success("Your password has been changed.");
    }

    public void StopTimer() => _timer.Stop();
}
