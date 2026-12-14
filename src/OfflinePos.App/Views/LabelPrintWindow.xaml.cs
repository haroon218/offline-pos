using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Views;

public sealed partial class LabelRow : ObservableObject
{
    public required Item Item { get; init; }
    [ObservableProperty] private string _copiesText = "1";
    public int Copies => int.TryParse(CopiesText, out var c) && c > 0 ? Math.Min(c, 1000) : 0;
}

public partial class LabelPrintWindow : Window
{
    private readonly List<LabelRow> _rows;
    private readonly double _w, _h;

    public LabelPrintWindow(IEnumerable<Item> items)
    {
        InitializeComponent();
        _rows = items.Select(i => new LabelRow { Item = i }).ToList();
        Grid.ItemsSource = _rows;
        var s = AppHost.Session;
        _w = double.TryParse(s.Setting(SettingKeys.LabelWidthMm), out var w) && w > 10 ? w : 38;
        _h = double.TryParse(s.Setting(SettingKeys.LabelHeightMm), out var h) && h > 10 ? h : 25;
        var printer = s.Setting(SettingKeys.LabelPrinter);
        SizeText.Text = $"Label {_w:0.#} × {_h:0.#} mm · " + (string.IsNullOrWhiteSpace(printer) ? "A4 sheet (choose printer when printing)" : printer);
        if (_rows.Count > 0) Grid.SelectedIndex = 0;
        UpdateTotal();
    }

    private void UpdatePreview()
    {
        if (PreviewHost == null) return;
        var item = (Grid.SelectedItem as LabelRow)?.Item ?? _rows.FirstOrDefault()?.Item;
        if (item == null) return;
        try
        {
            PreviewHost.Child = PrintService.BuildLabel(item, _w, _h, PriceCheck.IsChecked == true, ShopCheck.IsChecked == true);
        }
        catch (Exception ex)
        {
            PreviewHost.Child = new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap, Width = 150 };
        }
    }

    private void UpdateTotal()
    {
        if (TotalText != null) TotalText.Text = $"{_rows.Sum(r => r.Copies)} label(s)";
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();
    private void Options_Changed(object sender, RoutedEventArgs e) => UpdatePreview();
    private void Copies_Changed(object sender, TextChangedEventArgs e) => UpdateTotal();

    private void CopiesFromStock_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.CopiesText = ((int)Math.Max(0, Math.Ceiling(r.Item.StockQty))).ToString();
        UpdateTotal();
    }

    private void CopiesOne_Click(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.CopiesText = "1";
        UpdateTotal();
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        Ui.CommitEdits();
        try
        {
            PrintService.PrintLabels(_rows.Select(r => (r.Item, r.Copies)).ToList(), PriceCheck.IsChecked == true, ShopCheck.IsChecked == true);
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
