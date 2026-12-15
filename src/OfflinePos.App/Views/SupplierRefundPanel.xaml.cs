using System.Windows;
using System.Windows.Controls;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Views;

/// <summary>Reason, note and settlement (deduct from balance or money back) for goods returned to a supplier.</summary>
public partial class SupplierRefundPanel : UserControl
{
    private decimal _total;
    private bool _hasSupplier = true;

    public SupplierRefundPanel()
    {
        InitializeComponent();
        ReasonBox.ItemsSource = PurchaseReturnReasons.All.Select(Loc.T).ToList();
        var accounts = AppHost.Accounts.GetAccounts();
        AccountBox.ItemsSource = accounts;
        AccountBox.SelectedItem = accounts.FirstOrDefault(a => a.IsSystem);
        Update();
    }

    /// <summary>The account the goods were paid from, chosen by default when money comes back.</summary>
    public void PreferAccount(int? accountId)
    {
        if (accountId == null) return;
        var acc = AccountBox.Items.OfType<PaymentAccount>().FirstOrDefault(a => a.Id == accountId);
        if (acc != null) AccountBox.SelectedItem = acc;
    }

    /// <summary>Call whenever the return value or the supplier changes.</summary>
    public void SetTotal(decimal total, bool hasSupplier)
    {
        var wasFull = !Ui.TryParseDecimal(RefundBox.Text, out var old) || old == _total || string.IsNullOrWhiteSpace(RefundBox.Text);
        _total = total;
        _hasSupplier = hasSupplier;
        ModeBalance.IsEnabled = hasSupplier;
        BalanceHint.Text = hasSupplier ? Loc.T("We owe the supplier less") : Loc.T("Choose a supplier first");
        if (!hasSupplier) ModeMoney.IsChecked = true;
        if (wasFull) RefundBox.Text = total.ToString("0.##");
        Update();
    }

    public void SetEnabled(bool enabled) => IsEnabled = enabled;

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || RefundBox == null) return;
        if (ModeMoney.IsChecked == true && (string.IsNullOrWhiteSpace(RefundBox.Text) || RefundBox.Text == "0")) RefundBox.Text = _total.ToString("0.##");
        Update();
    }

    private void Refund_Changed(object sender, TextChangedEventArgs e) => Update();

    private void Update()
    {
        if (!IsInitialized || MoneyRow == null) return;
        var money = ModeMoney.IsChecked == true;
        MoneyRow.Visibility = money ? Visibility.Visible : Visibility.Collapsed;
        if (!money) { SplitText.Text = _total > 0 ? $"{Ui.Money(_total)} {Loc.T("comes off the supplier's balance.")}" : ""; return; }
        if (!Ui.TryParseDecimal(RefundBox.Text, out var r) || r < 0) { SplitText.Text = Loc.T("Enter a valid amount."); return; }
        var rest = _total - r;
        SplitText.Text = rest > 0
            ? (_hasSupplier ? $"{Ui.Money(rest)} {Loc.T("more comes off the supplier's balance.")}" : $"{Ui.Money(rest)} {Loc.T("still to receive — without a supplier the full amount must come back.")}")
            : rest < 0 ? Loc.T("More than the return value.") : Loc.T("Full amount received back.");
    }

    public string? Reason => ReasonBox.Text?.Trim();
    public string? Note => NoteBox.Text?.Trim();

    /// <summary>Checks the choices and returns the amount received now and the account it went into.</summary>
    public (decimal Refund, int? AccountId) Read()
    {
        if (string.IsNullOrWhiteSpace(Reason)) throw new BusinessException("Choose the reason for the return.");
        if (ModeMoney.IsChecked != true) return (0, null);
        var refund = Ui.ParseDecimal(RefundBox.Text, "Amount received");
        if (refund < 0 || refund > _total) throw new BusinessException($"Amount received must be between 0 and {_total:N2}.");
        if (refund > 0 && AccountBox.SelectedItem is not PaymentAccount) throw new BusinessException("Choose the account the money went into.");
        return (refund, (AccountBox.SelectedItem as PaymentAccount)?.Id);
    }

    /// <summary>English reason for storage (the list is shown translated).</summary>
    public string? ReasonForStorage()
    {
        var r = Reason;
        if (string.IsNullOrEmpty(r)) return null;
        return PurchaseReturnReasons.All.FirstOrDefault(x => Loc.T(x) == r) ?? r;
    }
}
