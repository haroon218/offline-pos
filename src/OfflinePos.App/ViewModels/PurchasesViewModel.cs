using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;
using OfflinePos.Core.Reports;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.ViewModels;

public sealed partial class PurchasesViewModel : ViewModelBase
{
    [ObservableProperty] private DateTime _from = DateTime.Today.AddDays(-30);
    [ObservableProperty] private DateTime _to = DateTime.Today;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Purchase? _selected;
    [ObservableProperty] private bool _showReturns;
    [ObservableProperty] private decimal _total;
    [ObservableProperty] private decimal _totalCredit;
    [ObservableProperty] private decimal _totalReturns;

    public ObservableCollection<Purchase> Purchases { get; } = new();
    public ObservableCollection<PurchaseReturn> Returns { get; } = new();

    public override void OnActivated() => Load();
    partial void OnShowReturnsChanged(bool value) => Load();

    [RelayCommand]
    private void Load() => Try(() =>
    {
        Purchases.Clear();
        Returns.Clear();
        foreach (var p in AppHost.Purchases.Search(From, To, Search)) Purchases.Add(p);
        foreach (var r in AppHost.Purchases.SearchReturns(From, To)) Returns.Add(r);
        Total = Purchases.Sum(p => p.Total);
        TotalCredit = Purchases.Sum(p => p.CreditAmount);
        TotalReturns = Returns.Sum(r => r.Total);
    });

    [RelayCommand]
    private void New()
    {
        var w = new PurchaseEntryWindow();
        if (Dialogs.ShowDialog(w) != true) return;
        Load();
        if (w.WantsPutAwayList && w.SavedPurchaseId is { } id)
            ReportWindow.Show(new ReportParameters { Kind = ReportKind.PutAwayList, PurchaseId = id });
    }

    /// <summary>Goods going back to a supplier, with or without the purchase bill.</summary>
    [RelayCommand]
    private void ReturnToSupplier()
    {
        Dialogs.ShowDialog(new SupplierReturnWindow());
        Load();
    }

    [RelayCommand]
    private void Open(Purchase? p)
    {
        p ??= Selected;
        if (p == null) return;
        var w = new PurchaseDetailWindow(p.Id);
        if (Dialogs.ShowDialog(w) == true) Load();
    }
}
