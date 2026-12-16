using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Services;

namespace OfflinePos.App.ViewModels;

public sealed record AdjustmentRow(StockAdjustment A, string Reason);

public sealed partial class StockAdjustmentsViewModel : ViewModelBase
{
    [ObservableProperty] private DateTime _from = DateTime.Today.AddDays(-30);
    [ObservableProperty] private DateTime _to = DateTime.Today;
    [ObservableProperty] private decimal _totalLoss;
    [ObservableProperty] private decimal _totalGain;
    [ObservableProperty] private decimal _totalOpening;

    public ObservableCollection<AdjustmentRow> Rows { get; } = new();
    public bool ShowCost => Session.Can(Permission.ViewCostAndProfit);

    public override void OnActivated() => Load();

    [RelayCommand]
    private void Load() => Try(() =>
    {
        Rows.Clear();
        foreach (var a in AppHost.Catalog.GetAdjustments(From, To)) Rows.Add(new AdjustmentRow(a, ReportService.ReasonName(a.Reason)));
        var counted = Rows.Where(r => ReportService.CountsInProfit(r.A.Reason)).ToList();
        TotalLoss = -counted.Where(r => r.A.ValueChange < 0).Sum(r => r.A.ValueChange);
        TotalGain = counted.Where(r => r.A.ValueChange > 0).Sum(r => r.A.ValueChange);
        TotalOpening = Rows.Where(r => !ReportService.CountsInProfit(r.A.Reason)).Sum(r => r.A.ValueChange);
    });

    [RelayCommand]
    private void ChangeReason(AdjustmentRow? row)
    {
        if (row == null) return;
        var reasons = Enum.GetValues<AdjustmentReason>()
            .Where(r => r != row.A.Reason && CatalogService.ReasonFits(r, row.A.QtyChange))
            .OrderBy(r => r == AdjustmentReason.OpeningStock ? 0 : 1).ToList();
        var choice = Dialogs.Choose("Change reason",
            $"{row.A.AdjustmentNo} · {row.A.ItemName} · {row.A.QtyChange:+0.###;-0.###}\n" +
            $"Current reason: {row.Reason}. The stock does not change; only how it counts in Profit & Loss.",
            "Cancel", reasons.Select(ReportService.ReasonName).ToArray());
        if (choice == null) return;
        Try(() =>
        {
            AppHost.Catalog.ChangeAdjustmentReason(Session.Actor, row.A.Id, reasons[choice.Value]);
            Load();
        });
    }

    [RelayCommand]
    private void New()
    {
        if (Dialogs.ShowDialog(new StockAdjustmentWindow()) == true) Load();
    }
}
