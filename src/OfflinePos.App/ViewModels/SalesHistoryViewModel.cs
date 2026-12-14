using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.ViewModels;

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

    public ObservableCollection<Sale> Sales { get; } = new();
    public ObservableCollection<SaleReturn> Returns { get; } = new();
    public bool CanReturn => Session.Can(Permission.SaleReturn);
    public bool ShowProfit => Session.Can(Permission.ViewCostAndProfit);

    public override void OnActivated() => Load();

    partial void OnShowReturnsChanged(bool value) => Load();

    [RelayCommand]
    private void Load()
    {
        Try(() =>
        {
            Sales.Clear();
            Returns.Clear();
            foreach (var s in AppHost.Sales.Search(From, To, Search)) Sales.Add(s);
            foreach (var r in AppHost.Sales.SearchReturns(From, To)) Returns.Add(r);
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
            PrintService.PrintReceipt(full, null, copy: true);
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
