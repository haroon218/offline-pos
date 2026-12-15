using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.ViewModels;

/// <summary>An entry of a "which user" filter; Id null = all users.</summary>
public sealed record UserChoice(int? Id, string Name)
{
    public override string ToString() => Name;

    public static List<UserChoice> Build()
    {
        var list = new List<UserChoice> { new(null, Loc.T("All users")) };
        list.AddRange(AppHost.Users.GetUsers().OrderBy(u => u.FullName).Select(u => new UserChoice(u.Id, u.FullName)));
        return list;
    }
}

public sealed partial class SalesHistoryViewModel : ViewModelBase
{
    [ObservableProperty] private DateTime _from = DateTime.Today;
    [ObservableProperty] private DateTime _to = DateTime.Today;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Sale? _selected;
    [ObservableProperty] private bool _showReturns;
    [ObservableProperty] private decimal _totalSales;
    [ObservableProperty] private decimal _totalReturns;
    [ObservableProperty] private int _count;
    /// <summary>Shown when the list is filtered by a scanned item.</summary>
    [ObservableProperty] private string? _itemFilterText;

    public ObservableCollection<Sale> Sales { get; } = new();
    public ObservableCollection<SaleReturn> Returns { get; } = new();
    public bool CanReturn => Session.Can(Permission.SaleReturn);
    public bool ShowProfit => Session.Can(Permission.ViewCostAndProfit);
    /// <summary>Managers can look at every user's sales; a cashier only sees their own.</summary>
    public bool CanSeeAllUsers => Session.Can(Permission.ViewReports);
    public List<UserChoice> UserChoices { get; } = new();
    [ObservableProperty] private UserChoice? _userFilter;
    public string ScopeText => CanSeeAllUsers ? "" : Loc.T("Showing only your own sales and returns.");

    public SalesHistoryViewModel()
    {
        if (CanSeeAllUsers)
        {
            Try(() => UserChoices.AddRange(UserChoice.Build()));
            _userFilter = UserChoices.FirstOrDefault();
        }
    }

    private int? UserScope => CanSeeAllUsers ? UserFilter?.Id : Session.User?.Id;

    partial void OnUserFilterChanged(UserChoice? value) => Load();

    public override void OnActivated() => Load();

    partial void OnShowReturnsChanged(bool value) => Load();

    [RelayCommand]
    private void Load()
    {
        Try(() =>
        {
            Sales.Clear();
            Returns.Clear();
            ItemFilterText = null;
            var text = Search.Trim();
            // Scanned receipt → open the invoice straight away.
            if (text.Length > 0 && (text.StartsWith("INV-", StringComparison.OrdinalIgnoreCase) || text.All(char.IsDigit) && text.Length <= 7))
            {
                var hit = AppHost.Sales.FindByInvoiceNo(text);
                if (hit != null)
                {
                    Search = "";
                    if (!Dialogs.Headless && Dialogs.ShowDialog(new SaleDetailWindow(hit.Id)) == true) { }
                    text = "";
                }
            }
            // Scanned item → every invoice that contains it (all dates), to find the customer's order.
            var item = text.Length > 0 ? AppHost.Catalog.FindByScan(text) : null;
            var scope = UserScope;
            var list = item != null
                ? AppHost.Sales.SearchByItem(item.Id).Where(s => scope == null || s.UserId == scope).ToList()
                : AppHost.Sales.Search(From, To, text, userId: scope);
            if (item != null) ItemFilterText = Loc.T($"Invoices that contain {item.Name} ({item.Code}) — all dates");
            foreach (var s in list) Sales.Add(s);
            foreach (var r in AppHost.Sales.SearchReturns(From, To, scope)) Returns.Add(r);
            TotalSales = Sales.Sum(s => s.Total);
            TotalReturns = Returns.Sum(r => r.Total);
            Count = Sales.Count;
        });
    }

    [RelayCommand]
    private void Today()
    {
        From = To = DateTime.Today;
        Load();
    }

    [RelayCommand]
    private void Open(Sale? sale)
    {
        sale ??= Selected;
        if (sale == null) return;
        var w = new SaleDetailWindow(sale.Id);
        if (Dialogs.ShowDialog(w) == true) Load();
    }

    [RelayCommand]
    private void FindInvoice()
    {
        var no = Dialogs.PromptText("Find invoice", "Scan the receipt barcode or type the invoice number");
        if (string.IsNullOrWhiteSpace(no)) return;
        var sale = AppHost.Sales.FindByInvoiceNo(no);
        if (sale == null)
        {
            Dialogs.Error($"Invoice \"{no}\" was not found.");
            return;
        }
        var w = new SaleDetailWindow(sale.Id);
        if (Dialogs.ShowDialog(w) == true) Load();
    }

    [RelayCommand]
    private void Reprint(Sale? sale)
    {
        sale ??= Selected;
        if (sale == null) return;
        Try(() =>
        {
            var full = AppHost.Sales.GetSale(sale.Id)!;
            PrintService.PrintInvoice(full, null, copy: true);
        });
    }

    [RelayCommand]
    private void ReturnWithoutInvoice()
    {
        if (!CanReturn) return;
        var w = new ReturnWithoutInvoiceWindow();
        if (Dialogs.ShowDialog(w) == true) Load();
    }
}
