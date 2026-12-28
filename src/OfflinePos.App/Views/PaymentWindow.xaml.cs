using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

/// <summary>How the customer pays: the tile chosen at the top of the payment window.</summary>
public enum PayMode { Cash, Online, Split, Credit }

public sealed partial class AccountChoice : ObservableObject
{
    public required PaymentAccount Account { get; init; }
    public string Name => Account.Name;
    [ObservableProperty] private bool _isChecked;
}

public partial class PaymentWindow : Window
{
    private static int? _lastAccountId;

    private readonly decimal _due;
    private readonly Party? _customer;
    private readonly PaymentAccount _cash;
    private readonly List<AccountChoice> _accounts;
    private PayMode _mode;
    private bool _setting;
    private bool _otherTyped;

    public List<PaymentRequest> Payments { get; } = new();
    public bool PrintReceipt => PrintCheck.IsChecked == true;

    public PaymentWindow(decimal due, Party? customer, PayMode mode = PayMode.Cash)
    {
        InitializeComponent();
        _due = due;
        _customer = customer;
        var accounts = AppHost.Accounts.GetAccounts();
        _cash = accounts.First(a => a.IsSystem);
        _accounts = accounts.Where(a => !a.IsSystem).Select(a => new AccountChoice { Account = a }).ToList();
        var first = _accounts.FirstOrDefault(a => a.Account.Id == _lastAccountId) ?? _accounts.FirstOrDefault();
        if (first != null) first.IsChecked = true;
        foreach (var a in _accounts) a.PropertyChanged += (_, _) => Update();
        AccountList.ItemsSource = _accounts;
        NoAccountsNote.Visibility = _accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        DueText.Text = Ui.Money(due);
        CustomerText.Text = customer == null ? "Walk-in customer — full payment required"
            : $"{customer.Name} · balance {customer.Balance:N2}" + (customer.CreditLimit > 0 ? $" · limit {customer.CreditLimit:N2}" : "");
        ModeCredit.IsEnabled = customer != null;
        if (customer == null) ModeCredit.ToolTip = "Choose a customer on the bill to sell on credit.";
        PrintCheck.IsChecked = AppHost.Session.SettingBool(SettingKeys.AutoPrintReceipt);

        foreach (var amount in QuickAmounts(due))
        {
            var b = new Button { Content = amount.ToString("N0"), Style = (Style)FindResource("Btn"), Margin = new Thickness(0, 0, 6, 6), MinWidth = 70, Height = 32, MinHeight = 32 };
            b.Click += (_, _) => { CashBox.Text = amount.ToString("0.##"); CashBox.Focus(); };
            QuickCash.Children.Add(b);
        }

        if (mode == PayMode.Credit && customer == null) mode = PayMode.Cash;
        Tile(mode).IsChecked = true;
        SetMode(mode);
        Loaded += (_, _) => FocusFirst();
    }

    /// <summary>Shows how an invoice being edited was paid.</summary>
    internal void Prefill(Sale sale)
    {
        var other = sale.Payments.FirstOrDefault(p => p.AccountId != _cash.Id);
        var online = sale.Payments.Where(p => p.AccountId != _cash.Id).Sum(p => p.Amount);
        var cash = sale.Payments.Where(p => p.AccountId == _cash.Id).Sum(p => p.Amount);
        var credit = _customer == null ? 0 : sale.CreditAmount;
        var mode = online > 0 ? (cash > 0 || credit > 0 ? PayMode.Split : PayMode.Online)
                 : credit > 0 ? PayMode.Credit : PayMode.Cash;
        Tile(mode).IsChecked = true;
        SetMode(mode);
        if (other != null)
        {
            var choice = _accounts.FirstOrDefault(a => a.Account.Id == other.AccountId);
            if (choice != null) choice.IsChecked = true;
            RefBox.Text = other.Reference ?? "";
        }
        if (mode == PayMode.Credit) CashBox.Text = Math.Min(cash, _due).ToString("0.##");
        else if (mode == PayMode.Split)
        {
            _otherTyped = true;
            var o = Math.Min(online, _due);
            CashBox.Text = Math.Min(cash, _due - o).ToString("0.##");
            OtherBox.Text = o.ToString("0.##");
        }
        Update();
    }

    private RadioButton Tile(PayMode m) => m switch
    {
        PayMode.Online => ModeOnline,
        PayMode.Split => ModeSplit,
        PayMode.Credit => ModeCredit,
        _ => ModeCash,
    };

    private void FocusFirst()
    {
        var box = _mode == PayMode.Online ? (_accounts.Count > 0 ? RefBox : OtherBox) : CashBox;
        box.Focus();
        box.SelectAll();
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || CashBox == null) return;
        var m = sender == ModeOnline ? PayMode.Online : sender == ModeSplit ? PayMode.Split : sender == ModeCredit ? PayMode.Credit : PayMode.Cash;
        if (m == _mode && IsLoaded) return;
        SetMode(m);
        if (IsLoaded) FocusFirst();
    }

    private void SetMode(PayMode m)
    {
        _mode = m;
        _setting = true;
        _otherTyped = false;
        var due = _due.ToString("0.##");
        switch (m)
        {
            case PayMode.Cash:
                CashLabel.Text = "CASH RECEIVED";
                CashBox.Text = due; OtherBox.Text = "0";
                ModeHint.Text = "Type the cash the customer hands over; the change is shown below.";
                break;
            case PayMode.Online:
                CashBox.Text = "0"; OtherBox.Text = due;
                ModeHint.Text = "Choose the bank, card machine or wallet the money went into.";
                break;
            case PayMode.Split:
                CashLabel.Text = "CASH PART";
                CashBox.Text = ""; OtherBox.Text = due;
                ModeHint.Text = "Type the cash part; the rest is taken online.";
                break;
            case PayMode.Credit:
                CashLabel.Text = "PAID NOW IN CASH (OPTIONAL)";
                CashBox.Text = "0"; OtherBox.Text = "0";
                ModeHint.Text = $"The unpaid amount goes on {_customer?.Name}'s account and shows in their ledger.";
                break;
        }
        CashPanel.Visibility = m == PayMode.Online ? Visibility.Collapsed : Visibility.Visible;
        QuickCash.Visibility = m == PayMode.Cash ? Visibility.Visible : Visibility.Collapsed;
        OnlinePanel.Visibility = m is PayMode.Online or PayMode.Split ? Visibility.Visible : Visibility.Collapsed;
        CompleteButton.Content = m == PayMode.Credit ? "Complete on credit" : "Complete sale";
        _setting = false;
        Update();
    }

    private static IEnumerable<decimal> QuickAmounts(decimal due)
    {
        var list = new SortedSet<decimal> { due };
        foreach (var step in new[] { 10m, 50m, 100m, 500m, 1000m, 5000m })
        {
            var up = Math.Ceiling(due / step) * step;
            if (up >= due && up <= due * 3 + 5000) list.Add(up);
        }
        return list.Take(6);
    }

    private void Cash_Changed(object sender, TextChangedEventArgs e)
    {
        // In "Cash + Online" the online part follows the cash part until the cashier types it.
        if (!_setting && _mode == PayMode.Split && !_otherTyped && OtherBox != null)
        {
            _setting = true;
            OtherBox.Text = Ui.TryParseDecimal(CashBox.Text, out var c) && c >= 0 ? Math.Max(0, _due - c).ToString("0.##") : _due.ToString("0.##");
            _setting = false;
        }
        Update();
    }

    private void Other_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_setting && OtherBox.IsKeyboardFocused) _otherTyped = true;
        Update();
    }

    private void Amounts_Changed(object sender, TextChangedEventArgs e) => Update();

    private PaymentAccount? SelectedAccount => _accounts.FirstOrDefault(a => a.IsChecked)?.Account;

    private bool Read(out decimal cash, out decimal other)
    {
        cash = other = 0;
        bool ok = true;
        if (_mode != PayMode.Online) ok &= Ui.TryParseDecimal(CashBox.Text, out cash);
        if (_mode is PayMode.Online or PayMode.Split) ok &= Ui.TryParseDecimal(OtherBox.Text, out other);
        return ok && cash >= 0 && other >= 0;
    }

    private string? Update()
    {
        if (!IsInitialized || ChangeText == null || _setting) return null;
        string? error = null;
        if (!Read(out var cash, out var other))
        {
            error = "Enter valid amounts.";
            cash = other = 0;
        }
        var paid = cash + other;
        var change = Math.Max(0, paid - _due);
        var credit = Math.Max(0, _due - paid);
        PaidText.Text = Ui.Money(paid);
        ChangeText.Text = Ui.Money(change);
        CreditText.Text = Ui.Money(credit);
        CreditRow.Visibility = credit > 0 ? Visibility.Visible : Visibility.Collapsed;
        CreditLabel.Text = _customer == null ? "Still to pay" : "On customer's account (credit)";

        if (error == null)
        {
            if (other > 0 && _accounts.Count == 0) error = "There is no bank or wallet account yet. Use Cash, or ask an admin to add one in Cash & Bank.";
            else if (other > 0 && SelectedAccount == null) error = "Choose the bank, card machine or wallet.";
            else if (other > _due) error = "The online amount cannot be more than the bill. Change is only given in cash.";
            else if (change > cash) error = "Change can only be given from cash.";
            else if (credit > 0 && _customer == null) error = $"Short by {Ui.Money(credit)}. Choose a customer to sell on credit.";
            else if (credit > 0 && _customer!.CreditLimit > 0 && _customer.Balance + credit > _customer.CreditLimit)
                error = $"This exceeds {_customer.Name}'s credit limit of {_customer.CreditLimit:N2}.";
            else if (other > 0)
            {
                try { SalesService.CleanReference(RefBox.Text); }
                catch (BusinessException ex) { error = ex.Message; }
            }
        }
        ErrorText.Text = error ?? "";
        ErrorText.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        CompleteButton.IsEnabled = error == null;
        return error;
    }

    private void Complete_Click(object sender, RoutedEventArgs e)
    {
        if (Update() != null || !Read(out var cash, out var other)) return;
        Payments.Clear();
        if (cash > 0) Payments.Add(new PaymentRequest { AccountId = _cash.Id, Amount = cash });
        if (other > 0 && SelectedAccount is { } acc)
        {
            Payments.Add(new PaymentRequest { AccountId = acc.Id, Amount = other, Reference = RefBox.Text });
            _lastAccountId = acc.Id;
        }
        DialogResult = true;
    }
}
