using System.Windows;
using System.Windows.Controls;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

public partial class PaymentWindow : Window
{
    private readonly decimal _due;
    private readonly Party? _customer;
    private readonly PaymentAccount _cash;

    public List<PaymentRequest> Payments { get; } = new();
    public bool PrintReceipt => PrintCheck.IsChecked == true;

    public PaymentWindow(decimal due, Party? customer)
    {
        InitializeComponent();
        _due = due;
        _customer = customer;
        var accounts = AppHost.Accounts.GetAccounts();
        _cash = accounts.First(a => a.IsSystem);
        var others = accounts.Where(a => !a.IsSystem).ToList();
        OtherAccount.ItemsSource = others;
        OtherAccount.SelectedIndex = others.Count > 0 ? 0 : -1;
        if (others.Count == 0)
        {
            OtherAccount.IsEnabled = OtherBox.IsEnabled = false;
            AllOtherButton.Visibility = Visibility.Collapsed;
        }

        DueText.Text = Ui.Money(due);
        CustomerText.Text = customer == null ? "Walk-in customer — full payment required"
            : $"{customer.Name} · balance {customer.Balance:N2}" + (customer.CreditLimit > 0 ? $" · limit {customer.CreditLimit:N2}" : "");
        CashBox.Text = customer == null ? due.ToString("0.##") : "";
        PrintCheck.IsChecked = AppHost.Session.SettingBool(SettingKeys.AutoPrintReceipt);

        foreach (var amount in QuickAmounts(due))
        {
            var b = new Button { Content = amount.ToString("N0"), Style = (Style)FindResource("Btn"), Margin = new Thickness(0, 0, 6, 6), MinWidth = 70, Height = 32, MinHeight = 32 };
            b.Click += (_, _) => { CashBox.Text = amount.ToString("0.##"); CashBox.Focus(); };
            QuickCash.Children.Add(b);
        }
        Loaded += (_, _) => { CashBox.Focus(); CashBox.SelectAll(); };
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

    private void Amounts_Changed(object sender, TextChangedEventArgs e) => Update();
    private void OtherAccount_SelectionChanged(object sender, SelectionChangedEventArgs e) => Update();

    private void AllOther_Click(object sender, RoutedEventArgs e)
    {
        CashBox.Text = "0";
        OtherBox.Text = _due.ToString("0.##");
        Update();
    }

    private bool Read(out decimal cash, out decimal other)
    {
        other = 0;
        bool ok = Ui.TryParseDecimal(CashBox.Text, out cash) & Ui.TryParseDecimal(OtherBox.Text, out other);
        return ok && cash >= 0 && other >= 0;
    }

    private string? Update()
    {
        if (!IsInitialized || ChangeText == null) return null;
        string? error = null;
        if (!Read(out var cash, out var other))
        {
            error = "Enter valid amounts.";
            cash = other = 0;
        }
        var paid = cash + other;
        var change = Math.Max(0, paid - _due);
        var credit = Math.Max(0, _due - paid);
        RefBox.IsEnabled = other > 0;
        PaidText.Text = Ui.Money(paid);
        ChangeText.Text = Ui.Money(change);
        CreditText.Text = Ui.Money(credit);
        CreditRow.Visibility = credit > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (error == null)
        {
            if (other > _due) error = "Card / bank amount cannot be more than the bill. Change is only given in cash.";
            else if (change > cash) error = "Change can only be given from cash.";
            else if (credit > 0 && _customer == null) error = $"Short by {Ui.Money(credit)}. Choose a customer to sell on credit.";
            else if (credit > 0 && _customer!.CreditLimit > 0 && _customer.Balance + credit > _customer.CreditLimit)
                error = $"This exceeds {_customer.Name}'s credit limit of {_customer.CreditLimit:N2}.";
            else if (other > 0 && OtherAccount.SelectedItem == null) error = "Choose the card / bank account.";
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
        if (other > 0 && OtherAccount.SelectedItem is PaymentAccount acc) Payments.Add(new PaymentRequest { AccountId = acc.Id, Amount = other, Reference = RefBox.Text });
        DialogResult = true;
    }
}
