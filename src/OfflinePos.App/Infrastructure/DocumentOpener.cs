using OfflinePos.App.Printing;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Infrastructure;

/// <summary>Opens any document from its number: invoices, returns, purchases and money slips.</summary>
public static class DocumentOpener
{
    public static bool CanOpen(string? number) => DocumentService.IsOpenable(number);

    /// <summary>For document-number links in lists: CommandParameter is the number.</summary>
    public static System.Windows.Input.ICommand OpenCommand { get; } =
        new CommunityToolkit.Mvvm.Input.RelayCommand<object?>(p => Open(p as string), p => CanOpen(p as string));

    public static void Open(string? number)
    {
        if (string.IsNullOrWhiteSpace(number)) return;
        try
        {
            var target = AppHost.Documents.Find(number) ?? throw new BusinessException($"{number} {Loc.T("was not found.")}");
            switch (target.Kind)
            {
                case DocKind.Sale:
                    Dialogs.ShowDialog(new SaleDetailWindow(target.Id));
                    break;
                case DocKind.Purchase:
                    Dialogs.ShowDialog(new PurchaseDetailWindow(target.Id));
                    break;
                case DocKind.SaleReturn:
                    var sr = AppHost.Sales.GetReturn(target.Id) ?? throw new BusinessException("Return not found.");
                    DocumentPreview.Show(SlipModels.FromSaleReturn(sr));
                    break;
                case DocKind.PurchaseReturn:
                    var pr = AppHost.Purchases.GetPurchaseReturn(target.Id) ?? throw new BusinessException("Return not found.");
                    DocumentPreview.Show(SlipModels.FromPurchaseReturn(pr));
                    break;
                case DocKind.Voucher:
                    DocumentPreview.Show(SlipModels.FromVoucher(AppHost.Documents.GetVoucher(target.Number)));
                    break;
            }
        }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }

    /// <summary>Shows the payment slip right after money is received or paid, ready to print or save as PDF.</summary>
    public static void ShowVoucher(string number)
    {
        try { DocumentPreview.Show(SlipModels.FromVoucher(AppHost.Documents.GetVoucher(number))); }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }
}
