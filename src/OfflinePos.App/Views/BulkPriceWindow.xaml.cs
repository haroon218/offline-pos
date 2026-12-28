using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Views;

public sealed class PriceRow
{
    public required Item Item { get; init; }
    public bool NeedsCost => Item.AverageCost <= 0;
    public bool NeedsPrice => Item.SalePrice <= 0;
    public string CostText { get; set; } = "";
    public string PriceText { get; set; } = "";
    public bool Typed => (NeedsCost && CostText.Trim().Length > 0) || (NeedsPrice && PriceText.Trim().Length > 0);
}

/// <summary>Type the missing cost and sale prices of many items, then save them together.</summary>
public partial class BulkPriceWindow : Window
{
    private List<PriceRow> _rows = new();
    internal IReadOnlyList<PriceRow> Rows => _rows;
    public bool Saved { get; private set; }

    public BulkPriceWindow()
    {
        InitializeComponent();
        Load();
        Closing += (_, e) =>
        {
            Ui.CommitEdits();
            if (_rows.Any(r => r.Typed) && !Dialogs.Headless &&
                !Dialogs.Confirm("The rates you typed are not saved yet. Close anyway?", "Close", "Discard", "Keep editing"))
                e.Cancel = true;
        };
    }

    private void Load()
    {
        _rows = AppHost.Catalog.GetItemsMissingPrices().OrderBy(i => i.Name).Select(i => new PriceRow
        {
            Item = i,
            CostText = i.AverageCost > 0 ? i.AverageCost.ToString("0.####") : "",
            PriceText = i.SalePrice > 0 ? i.SalePrice.ToString("0.##") : ""
        }).ToList();
        Grid.ItemsSource = _rows;
        Filter();
        CountText.Text = Loc.T($"{_rows.Count} item(s) need a price");
    }

    private void Search_Changed(object sender, TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        var t = SearchBox.Text.Trim();
        var view = CollectionViewSource.GetDefaultView(_rows);
        view.Filter = o => t.Length == 0 || o is PriceRow r &&
            (r.Item.Name.Contains(t, StringComparison.OrdinalIgnoreCase) || r.Item.Code.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    private void Cell_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not UIElement box) return;
        e.Handled = true;
        box.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    internal void Save()
    {
        Ui.CommitEdits();
        try
        {
            var entries = new List<(int, decimal?, decimal?)>();
            var below = new List<string>();
            foreach (var r in _rows.Where(r => r.Typed))
            {
                decimal? cost = null, price = null;
                if (r.NeedsCost && r.CostText.Trim().Length > 0) cost = Ui.ParseDecimal(r.CostText, r.Item.Name);
                if (r.NeedsPrice && r.PriceText.Trim().Length > 0) price = Ui.ParseDecimal(r.PriceText, r.Item.Name);
                var c = cost ?? r.Item.AverageCost;
                var p = price ?? r.Item.SalePrice;
                if (p > 0 && c > p) below.Add($"{r.Item.Name}: {p:N2} < {c:N2}");
                entries.Add((r.Item.Id, cost, price));
            }
            if (entries.Count == 0) throw new BusinessException("Type at least one price.");
            if (below.Count > 0 && !Dialogs.Confirm("Sale price is below cost:\n" + string.Join("\n", below.Take(10)) + "\n\nSave anyway?")) return;
            var n = AppHost.Catalog.SetMissingPrices(AppHost.Session.Actor, entries);
            Saved = true;
            Load();
            Dialogs.Success($"Prices saved for {n} item(s).");
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
