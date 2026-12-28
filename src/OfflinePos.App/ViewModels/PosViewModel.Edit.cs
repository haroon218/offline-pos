using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.ViewModels;

/// <summary>Editing a saved invoice: it is loaded back onto the till; saving reverses the old one and posts the new one.</summary>
public sealed partial class PosViewModel
{
    private Sale? _editing;
    public string? EditingText => _editing == null ? null : Loc.T($"Editing invoice {_editing.InvoiceNo}. Press Take payment to save the change.");

    public void BeginEdit(Sale sale)
    {
        if (!ShiftOpen)
        {
            Dialogs.Warning("Open a shift before editing an invoice.");
            return;
        }
        if (HasBill)
        {
            if (_editing == null) HeldBills.Add(CurrentAsHeld()); // the bill being made is kept on hold
            ResetCart();
        }
        _editing = sale;
        ReloadItems();
        Customer = sale.CustomerId is { } cid ? AppHost.Parties.GetParty(cid) : null;
        foreach (var l in sale.Lines)
        {
            var item = _items.FirstOrDefault(i => i.Id == l.ItemId);
            if (item == null) continue;
            var line = new CartLine(item, l.Qty) { DiscountPerUnit = l.DiscountPerUnit };
            line.PropertyChanged += LineChanged;
            Lines.Add(line);
        }
        SelectedLine = Lines.LastOrDefault();
        BillDiscount = sale.BillDiscount;
        WalkInName = sale.WalkInName ?? "";
        ServiceText = sale.ServiceCharge > 0 ? sale.ServiceCharge.ToString("0.##") : "";
        ServiceNote = sale.ServiceNote ?? "";
        OnPropertyChanged(nameof(EditingText));
        Recalculate();
    }

    /// <summary>While editing, the goods on the old invoice count as in stock and keep their sold price.</summary>
    private void ApplyEdit()
    {
        if (_editing == null) return;
        foreach (var g in _editing.Lines.GroupBy(l => l.ItemId))
        {
            var item = _items.FirstOrDefault(i => i.Id == g.Key);
            if (item == null)
            {
                item = AppHost.Catalog.GetItem(g.Key);
                if (item == null) continue;
                _items.Add(item);
            }
            item.StockQty += g.Sum(l => l.Qty);
            item.SalePrice = g.First().UnitPrice;
        }
    }

    /// <summary>The customer as they will stand once the old invoice is reversed, for the credit limit.</summary>
    internal Party? CustomerForPayment()
    {
        if (_editing == null || Customer == null || _editing.CustomerId != Customer.Id) return Customer;
        var copy = AppHost.Parties.GetParty(Customer.Id)!;
        copy.Balance -= _editing.CreditAmount;
        return copy;
    }

    /// <summary>An edited invoice starts with the way it was paid, so a credit bill does not turn into cash by accident.</summary>
    internal void PrefillEditPayment(Views.PaymentWindow window)
    {
        if (_editing != null) window.Prefill(_editing);
    }

    [RelayCommand]
    private void CancelEdit()
    {
        ResetCart();
        ShowBanner("Edit cancelled. The invoice was not changed.", BannerKind.Info);
        RequestFocus();
    }

    private void EndEdit()
    {
        if (_editing == null) return;
        _editing = null;
        OnPropertyChanged(nameof(EditingText));
        ReloadItems();
    }
}
