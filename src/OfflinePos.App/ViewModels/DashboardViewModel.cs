using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.ViewModels;

public sealed record DayBar(string Label, string Day, decimal Sales, decimal Profit, double SalesHeight, double ProfitHeight, bool IsToday)
{
    public string Tip => $"{Day}\nSales: {Ui.Money(Sales)}\nProfit: {Ui.Money(Profit)}";
}

public sealed record LowStockRow(string Name, string Code, decimal Stock, decimal Reorder, string Unit)
{
    public bool IsOut => Stock <= 0;
    public double Fill => Reorder <= 0 ? 0 : Math.Clamp((double)(Stock / Reorder), 0, 1) * 80;
}

public sealed record TopItemRow(string Item, decimal Qty, decimal Amount);

public sealed partial class DashboardViewModel : ViewModelBase
{
    [ObservableProperty] private DashboardData? _data;
    [ObservableProperty] private string _greeting = "";
    public ObservableCollection<DayBar> Bars { get; } = new();
    public ObservableCollection<LowStockRow> LowStock { get; } = new();
    public ObservableCollection<TopItemRow> TopItems { get; } = new();
    public bool ShowProfit => Session.Can(Permission.ViewCostAndProfit);
    public bool CanSeeAccounts => Session.Can(Permission.ManageAccounts);
    public bool CanManageItems => Session.Can(Permission.ManageItems);

    public override async void OnActivated()
    {
        var h = DateTime.Now.Hour;
        Greeting = $"{(h < 12 ? "Good morning" : h < 17 ? "Good afternoon" : "Good evening")}, {Session.User?.FullName.Split(' ')[0]}";
        var d = await RunBusyAsync(() => AppHost.Reports.Dashboard());
        if (d == null) return;
        Data = d;
        Bars.Clear();
        var max = Math.Max(1m, d.Last7Days.Max(x => Math.Max(x.Sales, 0)));
        foreach (var (day, sales, profit) in d.Last7Days)
            Bars.Add(new DayBar(day.ToString("ddd"), day.ToString("dddd, dd MMM"), sales, profit,
                (double)(Math.Max(sales, 0) / max) * 150, (double)(Math.Max(profit, 0) / max) * 150, day.Date == DateTime.Today));
        LowStock.Clear();
        foreach (var i in d.LowStock.Take(50))
            LowStock.Add(new LowStockRow(i.Name, i.Code, i.StockQty, i.ReorderLevel, i.Unit?.Symbol ?? ""));
        TopItems.Clear();
        foreach (var t in d.TopItemsToday) TopItems.Add(new TopItemRow(t.Item, t.Qty, t.Amount));
    }

    [RelayCommand] private void OpenPos() => MainViewModel.Instance?.Navigate("pos");
    [RelayCommand] private void OpenShift() => MainViewModel.Instance?.Navigate("shift");
    [RelayCommand] private void OpenLowStock() => MainViewModel.Instance?.Navigate("items");
    [RelayCommand] private void OpenCustomers() => MainViewModel.Instance?.Navigate("customers");
    [RelayCommand] private void Refresh() => OnActivated();
}
