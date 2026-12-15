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
    public static FrameworkElement ReceiptPaper(Sale sale, decimal? previousBalance, bool copy)
    {
        const double mm = 96.0 / 25.4;
        var widthMm = decimal.TryParse(AppHost.Session.Setting(SettingKeys.ReceiptWidthMm), out var w) && w >= 40 ? (double)w : 80;
        var receipt = PrintService.BuildReceipt(sale, (widthMm - 8) * mm, previousBalance, copy);
        return new Border
        {
            Background = Brushes.White, Padding = new Thickness(4 * mm, 4 * mm, 4 * mm, 8 * mm), Child = receipt,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 20),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.18 }
        };
    }

    public static FrameworkElement A4Pages(Sale sale, decimal? previousBalance, bool copy)
    {
        var doc = PrintService.BuildInvoiceA4(sale, PrintService.A4, previousBalance, copy);
        var pages = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10) };
        foreach (var bmp in PrintService.RenderPages(PrintService.InvoicePaginator(doc, sale)))
            pages.Children.Add(new Border
            {
                Background = Brushes.White, Margin = new Thickness(0, 10, 0, 10),
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.18 },
                Child = new Image { Source = bmp, Width = 620, Stretch = Stretch.Uniform }
            });
        return pages;
    }

    public static Window Build(Sale sale, decimal? previousBalance, bool copy)
    {
        bool a4 = AppHost.Session.Setting(SettingKeys.InvoicePaper) == "a4";
        var win = Dialogs.NewWindow(Loc.T("Invoice") + " " + sale.InvoiceNo, 720);
        win.SizeToContent = SizeToContent.Manual;
        win.Height = 780;
        win.ResizeMode = ResizeMode.CanResize;
        win.Background = (Brush)Application.Current.FindResource("Brush.Bg");

        var root = new DockPanel();
        var top = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 12, 16, 0) };
        DockPanel.SetDock(top, Dock.Top);
        var segStyle = (Style)Application.Current.FindResource("Segment");
        var rReceipt = new RadioButton { Content = "Receipt", Style = segStyle, GroupName = "PreviewPaper", IsChecked = !a4 };
        var rA4 = new RadioButton { Content = "A4 invoice", Style = segStyle, GroupName = "PreviewPaper", IsChecked = a4 };
        top.Children.Add(new Border
        {
            Background = (Brush)Application.Current.FindResource("Brush.Surface"), CornerRadius = new CornerRadius(10), Padding = new Thickness(4),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { rReceipt, rA4 } }
        });
        root.Children.Add(top);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 10, 16, 14) };
        DockPanel.SetDock(bar, Dock.Bottom);
        var close = new Button { Content = "Close", Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        close.Click += (_, _) => win.Close();
        var print = new Button { Content = "Print", Style = (Style)Application.Current.FindResource("Btn.Primary"), IsDefault = true, MinWidth = 110 };
        print.Click += (_, _) =>
        {
            try
            {
                if (rA4.IsChecked == true) PrintService.PrintInvoiceA4(sale, previousBalance, copy);
                else PrintService.PrintReceipt(sale, previousBalance, copy);
            }
            catch (Exception ex) { Dialogs.Exception(ex); }
        };
        bar.Children.Add(close);
        bar.Children.Add(print);
        root.Children.Add(bar);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        void Fill()
        {
            try { scroll.Content = rA4.IsChecked == true ? A4Pages(sale, previousBalance, copy) : ReceiptPaper(sale, previousBalance, copy); }
            catch (Exception ex) { Ui.LogError(ex); scroll.Content = new TextBlock { Text = ex.Message, Margin = new Thickness(20) }; }
            scroll.ScrollToTop();
        }
        rReceipt.Checked += (_, _) => Fill();
        rA4.Checked += (_, _) => Fill();
        Fill();
        root.Children.Add(scroll);
        win.Content = root;
        return win;
    }

    public static void Show(Sale sale, decimal? previousBalance, bool copy)
    {
        if (Dialogs.Headless) return;
        Build(sale, previousBalance, copy).ShowDialog();
    }
}
