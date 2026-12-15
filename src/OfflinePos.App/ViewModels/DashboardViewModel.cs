using System.Collections.ObjectModel;
using System.Windows.Media;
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

public sealed record TopItemRow(int Rank, string Item, decimal Qty, string Unit, decimal Amount, double Share)
{
    public string QtyText => ("× " + Ui.Qty(Qty) + " " + Unit).Trim();
}

public sealed partial class DashboardViewModel : ViewModelBase
{
    [ObservableProperty] private DashboardData? _data;
    [ObservableProperty] private string _greeting = "";
    [ObservableProperty] private string _dateText = "";
    [ObservableProperty] private IList<ChartPoint>? _trend;
    [ObservableProperty] private int _trendLabelEvery = 1;
    [ObservableProperty] private bool _showWeek = true;
    [ObservableProperty] private bool _showMonth;
    [ObservableProperty] private decimal _rangeSales;
    [ObservableProperty] private decimal _rangeProfit;
    [ObservableProperty] private string _rangeMargin = "";
    [ObservableProperty] private string _rangeSalesLabel = "";
    [ObservableProperty] private IList<ChartSlice>? _categories;
    [ObservableProperty] private string _donutTitle = "";
    [ObservableProperty] private string _donutValue = "";
    [ObservableProperty] private string _salesDelta = "";
    [ObservableProperty] private Brush? _deltaBackground;
    [ObservableProperty] private Brush? _deltaForeground;

    private static readonly string[] Palette = { "#F5A524", "#1D2939", "#2E90FA", "#12B76A", "#7A5AF8", "#EE46BC", "#98A2B3" };

    partial void OnShowWeekChanged(bool value) { if (value) BuildTrend(); }
    partial void OnShowMonthChanged(bool value) { if (value) BuildTrend(); }

    private void BuildTrend()
    {
        if (Data == null) return;
        var days = ShowMonth ? Data.Last30Days : Data.Last7Days;
        Trend = days.Select(d => new ChartPoint(ShowMonth ? d.Day.ToString("dd") : Loc.T(d.Day.ToString("ddd")),
            d.Day.ToString("dddd, dd MMM"), (double)d.Sales, (double)d.Profit, d.Day.Date == DateTime.Today)).ToList();
        TrendLabelEvery = ShowMonth ? 5 : 1;
        RangeSales = days.Sum(d => d.Sales);
        RangeProfit = days.Sum(d => d.Profit);
        RangeMargin = RangeSales > 0 ? $"   {RangeProfit / RangeSales * 100:0.#}%" : "";
        RangeSalesLabel = Loc.T(ShowMonth ? "SALES · LAST 30 DAYS" : "SALES · LAST 7 DAYS");
    }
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
        DateText = DateTime.Now.ToString("dddd, dd MMMM yyyy");
        Bars.Clear();
        BuildTrend();

        // Today against yesterday.
        if (d.YesterdaySales > 0)
        {
            var pct = (d.TodaySales - d.YesterdaySales) / d.YesterdaySales * 100;
            SalesDelta = (pct >= 0 ? "▲ " : "▼ ") + $"{Math.Abs(pct):0}% " + Loc.T("vs yesterday");
            DeltaBackground = ChartBrush(pct >= 0 ? "#1F3B2D" : "#3B1F1F");
            DeltaForeground = ChartBrush(pct >= 0 ? "#6CE9A6" : "#FDA29B");
        }
        else SalesDelta = "";

        // Category mix: top 5 and the rest as "Others".
        var cats = d.MonthByCategory;
        var total = cats.Sum(c => c.Sales);
        var top = cats.Take(5).ToList();
        if (cats.Count > 5) top.Add((Loc.T("Others"), cats.Skip(5).Sum(c => c.Sales)));
        Categories = top.Select((c, i) => new ChartSlice(c.Category, (double)c.Sales, ChartBrush(Palette[Math.Min(i, Palette.Length - 1)]))
        {
            Percent = total > 0 ? $"{c.Sales / total * 100:0}%" : "",
            Amount = c.Sales.ToString("N0")
        }).ToList();
        DonutTitle = Loc.T("This month");
        DonutValue = ChartTextCompact(total);

        LowStock.Clear();
        foreach (var i in d.LowStock.Take(50))
            LowStock.Add(new LowStockRow(i.Name, i.Code, i.StockQty, i.ReorderLevel, i.Unit?.Symbol ?? ""));
        TopItems.Clear();
        var best = d.TopItemsToday.Count == 0 ? 1 : d.TopItemsToday.Max(t => t.Amount);
        var rank = 0;
        foreach (var t in d.TopItemsToday)
            TopItems.Add(new TopItemRow(++rank, t.Item, t.Qty, "", t.Amount, best <= 0 ? 0 : (double)(t.Amount / best)));
    }

    private static Brush ChartBrush(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    private static string ChartTextCompact(decimal v) =>
        v >= 1_000_000 ? $"{v / 1_000_000:0.##}M" : v >= 10_000 ? $"{v / 1_000:0.#}k" : v.ToString("N0");

    [RelayCommand] private void OpenPos() => MainViewModel.Instance?.Navigate("pos");
    [RelayCommand] private void OpenShift() => MainViewModel.Instance?.Navigate("shift");
    [RelayCommand] private void OpenLowStock() => MainViewModel.Instance?.Navigate("items");
    [RelayCommand] private void OpenCustomers() => MainViewModel.Instance?.Navigate("customers");
    [RelayCommand] private void Refresh() => OnActivated();
    [RelayCommand] private void Go(string key) => MainViewModel.Instance?.Navigate(key);
}
