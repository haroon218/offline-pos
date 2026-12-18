using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Views;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.ViewModels;

public sealed partial class AccountsViewModel : ViewModelBase
{
    [ObservableProperty] private PaymentAccount? _selected;
    [ObservableProperty] private decimal _total;
    [ObservableProperty] private bool _showInactive;

    public ObservableCollection<PaymentAccount> Accounts { get; } = new();

    public override void OnActivated() => Load();
    partial void OnShowInactiveChanged(bool value) => Load();

    [RelayCommand]
    private void Load() => Try(() =>
    {
        Accounts.Clear();
        foreach (var a in AppHost.Accounts.GetAccounts(ShowInactive)) Accounts.Add(a);
        Total = Accounts.Where(a => a.IsActive).Sum(a => a.Balance);
    });

    private static string TypeName(AccountType t) => t switch { AccountType.Cash => "Cash", AccountType.Bank => "Bank / Card", _ => "Mobile wallet" };

    [RelayCommand]
    private void New() => Edit(null, isNew: true);

    [RelayCommand]
    private void EditAccount(PaymentAccount? a)
    {
        a ??= Selected;
        if (a != null) Edit(a, isNew: false);
    }

    private void Edit(PaymentAccount? a, bool isNew)
    {
        var f = new FormWindow(isNew ? "New account" : $"Edit {a!.Name}",
            isNew ? "A bank account, card machine or mobile wallet that receives or pays money." : null);
        var name = f.Text("Name", a?.Name ?? "", 60);
        var types = a?.IsSystem == true ? new[] { AccountType.Cash } : new[] { AccountType.Bank, AccountType.Wallet };
        var type = f.Combo("Type", types, TypeName, a?.Type ?? AccountType.Bank);
        var opening = isNew ? f.Number("Opening balance", 0) : null;
        var active = isNew ? null : f.Check("Active", a!.IsActive);
        if (f.Show(() =>
            {
                var input = new PaymentAccount
                {
                    Id = a?.Id ?? 0, Name = name.Text, Type = FormWindow.Selected<AccountType>(type),
                    IsActive = active?.IsChecked ?? true
                };
                AppHost.Accounts.SaveAccount(Session.Actor, input, opening == null ? 0 : Ui.ParseDecimal(opening.Text, "Opening balance"));
            }))
            Load();
    }

    [RelayCommand]
    // Transfer, owner deposit and owner withdrawal: their buttons are commented out in AccountsView.xaml for now
    // (only "Other income" is offered). The commands stay so the buttons can simply be uncommented.
    private void Transfer()
    {
        var accounts = AppHost.Accounts.GetAccounts();
        if (accounts.Count < 2)
        {
            Dialogs.Info("Add a second account first (for example a bank account).");
            return;
        }
        var f = new FormWindow("Transfer money", "For example: cash deposited into the bank, or cash withdrawn from the bank.", saveText: "Transfer");
        var from = f.Combo("From", accounts, a => $"{a.Name}  ({a.Balance:N2})", Selected != null ? accounts.FirstOrDefault(x => x.Id == Selected.Id) : accounts[0]);
        var to = f.Combo("To", accounts, a => $"{a.Name}  ({a.Balance:N2})", accounts.FirstOrDefault(x => x.Id != (FormWindow.Selected<PaymentAccount>(from)?.Id ?? 0)));
        var amount = f.Number("Amount", null, big: true);
        var note = f.Text("Note");
        if (f.Show(() =>
            {
                var a = FormWindow.Selected<PaymentAccount>(from) ?? throw new BusinessException("Choose the source account.");
                var b = FormWindow.Selected<PaymentAccount>(to) ?? throw new BusinessException("Choose the destination account.");
                AppHost.Accounts.Transfer(Session.Actor, a.Id, b.Id, Ui.ParseDecimal(amount.Text, "Amount"), note.Text);
            }))
            Load();
    }

    [RelayCommand] private void Deposit() => Other(MoneyTxnType.OwnerDeposit, "Owner deposit", "Money the owner puts into the business (capital). Not counted as profit.");
    [RelayCommand] private void Withdraw() => Other(MoneyTxnType.OwnerWithdrawal, "Owner withdrawal", "Money the owner takes out for personal use (drawings). Not an expense.");
    [RelayCommand] private void OtherIncome() => Other(MoneyTxnType.OtherIncome, "Other income", "Income that is not from selling items, for example a repair charge or commission. Counted in profit.");

    private void Other(MoneyTxnType type, string title, string subtitle)
    {
        var accounts = AppHost.Accounts.GetAccounts();
        var f = new FormWindow(title, subtitle);
        var acc = f.Combo("Account", accounts, a => $"{a.Name}  ({a.Balance:N2})", Selected != null ? accounts.FirstOrDefault(x => x.Id == Selected.Id) : accounts.FirstOrDefault(a => a.IsSystem));
        var amount = f.Number("Amount", null, big: true);
        var note = f.Text("Note");
        if (f.Show(() =>
            {
                var a = FormWindow.Selected<PaymentAccount>(acc) ?? throw new BusinessException("Choose an account.");
                AppHost.Accounts.RecordOther(Session.Actor, a.Id, type, Ui.ParseDecimal(amount.Text, "Amount"), note.Text);
            }))
            Load();
    }

    [RelayCommand]
    private void Book(PaymentAccount? a)
    {
        a ??= Selected;
        if (a == null) return;
        ReportWindow.Show(new ReportParameters { Kind = ReportKind.AccountBook, AccountId = a.Id, From = DateTime.Today.AddDays(-30), To = DateTime.Today });
    }
}
