using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Views;

/// <summary>Shows a receipt on screen exactly as it will print, with a Print button.</summary>
public static class ReceiptPreviewWindow
{
    public static Window Build(Sale sale, decimal? previousBalance, bool copy)
    {
        const double mm = 96.0 / 25.4;
        var widthMm = decimal.TryParse(AppHost.Session.Setting(SettingKeys.ReceiptWidthMm), out var w) && w >= 40 ? (double)w : 80;
        var receipt = PrintService.BuildReceipt(sale, (widthMm - 8) * mm, previousBalance, copy);
        var paper = new Border
        {
            Background = Brushes.White, Padding = new Thickness(4 * mm, 4 * mm, 4 * mm, 8 * mm), Child = receipt,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 20),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.18 }
        };
        var win = Dialogs.NewWindow(Loc.T("Receipt") + " " + sale.InvoiceNo, widthMm * mm + 120);
        win.SizeToContent = SizeToContent.Manual;
        win.Height = 760;
        win.ResizeMode = ResizeMode.CanResize;
        win.Background = (Brush)Application.Current.FindResource("Brush.Bg");

        var root = new DockPanel();
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 10, 16, 14) };
        DockPanel.SetDock(bar, Dock.Bottom);
        var close = new Button { Content = "Close", Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        close.Click += (_, _) => win.Close();
        var print = new Button { Content = "Print", Style = (Style)Application.Current.FindResource("Btn.Primary"), IsDefault = true, MinWidth = 110 };
        print.Click += (_, _) =>
        {
            try { PrintService.PrintReceipt(sale, previousBalance, copy); }
            catch (Exception ex) { Dialogs.Exception(ex); }
        };
        bar.Children.Add(close);
        bar.Children.Add(print);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = paper, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        win.Content = root;
        return win;
    }

    public static void Show(Sale sale, decimal? previousBalance, bool copy)
    {
        if (Dialogs.Headless) return;
        Build(sale, previousBalance, copy).ShowDialog();
    }
}
