using System.Windows;
using System.Windows.Controls;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.Views;

public partial class StockAdjustmentWindow : Window
{
    private Item? _item;
    private static readonly AdjustmentReason[] RemoveReasons = { AdjustmentReason.Damaged, AdjustmentReason.Lost, AdjustmentReason.Expired, AdjustmentReason.InternalUse, AdjustmentReason.Other };
    private static readonly AdjustmentReason[] AddReasons = { AdjustmentReason.Found, AdjustmentReason.Other };
    private static readonly AdjustmentReason[] CountReasons = { AdjustmentReason.CountCorrection };
    private bool _trading = true;

    public StockAdjustmentWindow(Item? item = null)
    {
        InitializeComponent();
        if (item != null) SetItem(AppHost.Catalog.GetItem(item.Id));
        FillReasons();
        Loaded += (_, _) => { if (_item == null) Choose_Click(this, new RoutedEventArgs()); else QtyBox.Focus(); };
    }

    private void SetItem(Item? item)
    {
        _item = item;
        if (item == null) return;
        ItemText.Text = $"{item.Name} ({item.Code})";
        StockInfo.Text = $"Current stock: {Ui.Qty(item.StockQty)} {item.Unit?.Symbol}" +
                         (AppHost.Session.Can(Permission.ViewCostAndProfit) ? $"  ·  average cost {item.AverageCost:N2}" : "");
        CostBox.Text = item.AverageCost.ToString("0.####");
        _trading = AppHost.Catalog.HasTrading(item.Id);
        UpdateHint();
        Update();
    }

    private void FillReasons()
    {
        if (ReasonBox == null) return;
        AdjustmentReason[] reasons = ModeCount.IsChecked == true ? CountReasons
            : ModeAdd.IsChecked == true ? AddReasons : RemoveReasons;
        ReasonBox.ItemsSource = reasons.Select(r => new KeyValuePair<AdjustmentReason, string>(r, ReportService.ReasonName(r))).ToList();
        ReasonBox.DisplayMemberPath = "Value";
        ReasonBox.SelectedIndex = 0;
        UpdateHint();
    }

    private AdjustmentReason? SelectedReason =>
        ReasonBox?.SelectedItem is KeyValuePair<AdjustmentReason, string> kv ? kv.Key : null;

    private void UpdateHint()
    {
        if (ReasonHint == null || CostPanel == null) return;
        var r = SelectedReason;
        var correction = r is AdjustmentReason.Found or AdjustmentReason.CountCorrection or AdjustmentReason.Other;
        var opening = _item != null && !_trading && correction;
        ReasonHint.Text = opening
            ? "This item has no purchases or sales yet, so this quantity is recorded as its opening stock at the cost below. It adds to the stock value and is not counted as profit or loss."
            : ModeRemove.IsChecked == true
                ? "Removed stock is valued at average cost and counted as a loss in Profit & Loss."
                : "Added stock is counted as a gain in Profit & Loss. New goods from a supplier must be entered in Purchases.";
        ReasonHintBox.Background = (System.Windows.Media.Brush)FindResource(opening ? "Brush.InfoSoft" : "Brush.WarningSoft");
        var adds = ModeAdd.IsChecked == true || (ModeCount.IsChecked == true && (Change() ?? 0) > 0);
        CostPanel.Visibility = adds && AppHost.Session.Can(Permission.ViewCostAndProfit) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        var w = new ItemPickerWindow();
        if (Dialogs.ShowDialog(w) == true && w.Selected != null) SetItem(AppHost.Catalog.GetItem(w.Selected.Id));
        QtyBox.Focus();
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (QtyLabel == null) return;
        QtyLabel.Text = ModeCount.IsChecked == true ? "COUNTED QUANTITY ON SHELF" : ModeAdd.IsChecked == true ? "QUANTITY TO ADD" : "QUANTITY TO REMOVE";
        FillReasons();
        Update();
    }

    private void Reason_Changed(object sender, SelectionChangedEventArgs e) => UpdateHint();
    private void Qty_Changed(object sender, TextChangedEventArgs e) => Update();

    private decimal? Change()
    {
        if (_item == null || !Ui.TryParseDecimal(QtyBox.Text, out var q) || string.IsNullOrWhiteSpace(QtyBox.Text)) return null;
        if (ModeCount.IsChecked == true) return q - _item.StockQty;
        return ModeAdd.IsChecked == true ? q : -q;
    }

    private void Update()
    {
        if (ResultText == null || _item == null) return;
        var c = Change();
        ResultText.Text = c == null ? "" : $"Change {(c >= 0 ? "+" : "")}{Ui.Qty(c.Value)}  →  new stock {Ui.Qty(_item.StockQty + c.Value)} {_item.Unit?.Symbol}";
        ResultText.Foreground = (System.Windows.Media.Brush)FindResource(c < 0 ? "Brush.Danger" : "Brush.Success");
        UpdateHint();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_item == null) throw new BusinessException("Choose an item.");
            var c = Change() ?? throw new BusinessException("Enter a valid quantity.");
            if (c == 0) throw new BusinessException("The counted quantity equals the current stock. Nothing to adjust.");
            var reason = SelectedReason ?? throw new BusinessException("Choose a reason.");
            decimal? cost = null;
            if (CostPanel.Visibility == Visibility.Visible)
            {
                if (!Ui.TryParseDecimal(CostBox.Text, out var unitCost) || unitCost < 0) throw new BusinessException("Enter a valid cost per unit.");
                cost = unitCost;
            }
            var adj = AppHost.Catalog.AdjustStock(AppHost.Session.Actor, _item.Id, c, reason, NotesBox.Text, cost);
            Dialogs.Success($"{adj.AdjustmentNo} saved. {_item.Name}: {(c > 0 ? "+" : "")}{Ui.Qty(c)}" +
                            (AppHost.Session.Can(Permission.ViewCostAndProfit) ? $" (value {adj.ValueChange:N2})" : ""));
            DialogResult = true;
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
