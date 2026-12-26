using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.ViewModels;

/// <summary>Customers or suppliers: balances, payments and statements.</summary>
public sealed partial class PartiesViewModel : ViewModelBase
{
    public PartyType Type { get; }
    public bool IsCustomer => Type == PartyType.Customer;
    public string Title => IsCustomer ? "Customers" : "Suppliers";
    public string Subtitle => IsCustomer
        ? "Credit customers, what they owe you, and payments received."
        : "Suppliers, what you owe them, and payments made.";
    public string NewText => IsCustomer ? "New customer" : "New supplier";
    public string BalanceHeader => IsCustomer ? "RECEIVABLE" : "PAYABLE";
    public string SettleText => IsCustomer ? "Receive payment" : "Pay supplier";
    public bool CanGiveCash => IsCustomer && Session.Can(Permission.ManageParties);
    public bool CanSettle => IsCustomer ? Session.Can(Permission.ReceiveCustomerPayment) : Session.Can(Permission.ManageParties);
    public bool CanEdit => Session.Can(Permission.ManageParties);
    public bool CanStatement => Session.Can(Permission.ViewReports);

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _showInactive;
    [ObservableProperty] private bool _onlyWithBalance;
    [ObservableProperty] private Party? _selected;
    [ObservableProperty] private decimal _totalBalance;

    public ObservableCollection<Party> Parties { get; } = new();
    private List<Party> _all = new();

    public PartiesViewModel(PartyType type) => Type = type;

    public override void OnActivated() => Load();
    partial void OnSearchChanged(string value) => Apply();
    partial void OnShowInactiveChanged(bool value) => Load();
    partial void OnOnlyWithBalanceChanged(bool value) => Apply();

    [RelayCommand]
    private void Load() => Try(() =>
    {
        _all = AppHost.Parties.GetParties(Type, null, ShowInactive);
        Apply();
    });

    private void Apply()
    {
        var t = Search.Trim();
        Parties.Clear();
        foreach (var p in _all.Where(p => (t.Length == 0 || p.Name.Contains(t, StringComparison.OrdinalIgnoreCase) || (p.Phone?.Contains(t) ?? false))
                                          && (!OnlyWithBalance || p.Balance != 0)))
            Parties.Add(p);
        TotalBalance = _all.Sum(p => p.Balance);
    }

    public bool CanImport => Session.Can(Permission.ManageItems) && Session.Can(Permission.ManageParties);

    [RelayCommand]
    private void Import()
    {
        Dialogs.ShowDialog(new ImportWindow());
        Load();
    }

    [RelayCommand]
    private void New()
    {
        var w = new PartyEditorWindow(Type, null);
        if (Dialogs.ShowDialog(w) == true) Load();
    }

    [RelayCommand]
    private void Edit(Party? p)
    {
        p ??= Selected;
        if (p == null || !CanEdit) return;
        var w = new PartyEditorWindow(Type, p.Id);
        if (Dialogs.ShowDialog(w) == true) Load();
    }

    [RelayCommand]
    private void Settle(Party? p)
    {
        p ??= Selected;
        if (p == null) return;
        var accounts = AppHost.Accounts.GetAccounts();
        var f = new FormWindow(IsCustomer ? $"Receive from {p.Name}" : $"Pay {p.Name}",
            IsCustomer ? $"Current balance owed by customer: {Ui.Money(p.Balance)}" : $"Current balance owed to supplier: {Ui.Money(p.Balance)}",
            saveText: IsCustomer ? "Receive" : "Pay");
        var amount = f.Number("Amount", p.Balance > 0 ? p.Balance : null, big: true);
        var account = f.Combo(IsCustomer ? "Received into" : "Paid from", accounts, a => $"{a.Name}  ({a.Balance:N2})", accounts.FirstOrDefault(a => a.IsSystem));
        var note = f.Text("Slip / ref no. or note");
        f.Note(IsCustomer ? "An amount larger than the balance is kept as an advance." : "An amount larger than the balance is recorded as an advance to the supplier.");
        string? slipNo = null;
        if (f.Show(() =>
            {
                var amt = Ui.ParseDecimal(amount.Text, "Amount");
                var acc = FormWindow.Selected<PaymentAccount>(account) ?? throw new BusinessException("Choose an account.");
                var t = IsCustomer
                    ? AppHost.Parties.ReceiveFromCustomer(Session.Actor, p.Id, acc.Id, amt, note.Text)
                    : AppHost.Parties.PaySupplier(Session.Actor, p.Id, acc.Id, amt, note.Text);
                CashDrawer.ForCash(acc.Id, amt);
                slipNo = t.RefNo;
            }))
        {
            Load();
            // The payment slip: print it for the customer, or save as PDF and send it.
            if (slipNo != null) DocumentOpener.ShowVoucher(slipNo);
        }
    }

    [RelayCommand]
    private void GiveCash(Party? p)
    {
        p ??= Selected;
        if (p == null) { Dialogs.Info("Select a customer first."); return; }
        var accounts = AppHost.Accounts.GetAccounts();
        var f = new FormWindow($"Give cash to {p.Name}", $"Current balance owed by customer: {Ui.Money(p.Balance)}", saveText: "Give cash");
        var amount = f.Number("Amount", null, big: true);
        var account = f.Combo("Paid from", accounts, a => $"{a.Name}  ({a.Balance:N2})", accounts.FirstOrDefault(a => a.IsSystem));
        var note = f.Text("Reason or note");
        f.Note("The amount is added to what the customer owes. Use Receive payment when they pay it back.");
        string? slipNo = null;
        if (f.Show(() =>
            {
                var amt = Ui.ParseDecimal(amount.Text, "Amount");
                var acc = FormWindow.Selected<PaymentAccount>(account) ?? throw new BusinessException("Choose an account.");
                var t = AppHost.Parties.GiveCashToCustomer(Session.Actor, p.Id, acc.Id, amt, note.Text);
                CashDrawer.ForCash(acc.Id, amt);
                slipNo = t.RefNo;
            }))
        {
            Load();
            if (slipNo != null) DocumentOpener.ShowVoucher(slipNo);
        }
    }

    [RelayCommand]
    private void Statement(Party? p)
    {
        p ??= Selected;
        if (p == null) return;
        ReportWindow.Show(new ReportParameters
        {
            Kind = ReportKind.PartyLedger, PartyId = p.Id, From = DateTime.Today.AddMonths(-3), To = DateTime.Today
        });
    }
}
