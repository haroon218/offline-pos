using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Views;

/// <summary>Shows a sale invoice on screen exactly as it will print.</summary>
public static class ReceiptPreviewWindow
{
    public static Window Build(Sale sale, decimal? previousBalance, bool copy) => DocumentPreview.Build(new SaleDoc(sale, previousBalance, copy));

    public static void Show(Sale sale, decimal? previousBalance, bool copy) => DocumentPreview.Show(new SaleDoc(sale, previousBalance, copy));
}

/// <summary>
/// Preview of any printable document (invoice, payment receipt, return slip, purchase, report) with a
/// Receipt / A4 switch, Print and Save PDF.
/// </summary>
public static class DocumentPreview
{
    private const double Mm = 96.0 / 25.4;

    public static FrameworkElement ThermalPaper(PrintDoc doc)
    {
        var (paperMm, printableMm) = PrintService.ThermalPaper();
        var side = (paperMm - printableMm) / 2 * Mm;
        return new Border
        {
            Background = Brushes.White, Padding = new Thickness(side, 4 * Mm, side, 8 * Mm), Child = doc.Thermal(printableMm * Mm),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 20),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.18 }
        };
    }

    public static FrameworkElement A4Pages(PrintDoc doc)
    {
        var size = doc.Landscape ? new Size(PrintService.A4.Height, PrintService.A4.Width) : PrintService.A4;
        var pages = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 10) };
        foreach (var bmp in PrintService.RenderPages(doc.A4(size)))
            pages.Children.Add(new Border
            {
                Background = Brushes.White, Margin = new Thickness(0, 10, 0, 10),
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.18 },
                Child = new Image { Source = bmp, Width = doc.Landscape ? 880 : 620, Stretch = Stretch.Uniform }
            });
        return pages;
    }

    public static Window Build(PrintDoc doc)
    {
        var win = Dialogs.NewWindow(doc.Name, doc.Landscape ? 980 : 720);
        win.SizeToContent = SizeToContent.Manual;
        win.Height = 780;
        win.ResizeMode = ResizeMode.CanResize;
        win.Background = (Brush)Application.Current.FindResource("Brush.Bg");

        var root = new DockPanel();
        var segStyle = (Style)Application.Current.FindResource("Segment");
        var group = "Paper" + Guid.NewGuid().ToString("N");
        var rReceipt = new RadioButton { Content = Loc.T("Receipt (thermal)"), Style = segStyle, GroupName = group, IsChecked = doc.HasThermal && !doc.PreferA4 };
        var rA4 = new RadioButton { Content = Loc.T("A4"), Style = segStyle, GroupName = group, IsChecked = !doc.HasThermal || doc.PreferA4 };
        if (doc.HasThermal && doc.HasA4)
        {
            var top = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16, 12, 16, 0) };
            DockPanel.SetDock(top, Dock.Top);
            top.Children.Add(new Border
            {
                Background = (Brush)Application.Current.FindResource("Brush.Surface"), CornerRadius = new CornerRadius(10), Padding = new Thickness(4),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { rReceipt, rA4 } }
            });
            root.Children.Add(top);
        }
        bool A4() => rA4.IsChecked == true || !doc.HasThermal;

        var bar = new DockPanel { Margin = new Thickness(16, 10, 16, 14), LastChildFill = false };
        DockPanel.SetDock(bar, Dock.Bottom);
        Button B(string text, string icon, string style)
        {
            var b = new Button { Style = (Style)Application.Current.FindResource(style), MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
            b.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = icon, Style = (Style)Application.Current.FindResource("Text.Icon"), FontSize = 13 },
                    new TextBlock { Text = text, Margin = new Thickness(8, 0, 0, 0) }
                }
            };
            return b;
        }
        var close = new Button { Content = "Close", Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        close.Click += (_, _) => win.Close();
        var pdf = B("Save PDF", "", "Btn");
        pdf.Click += (_, _) => { try { PrintService.SavePdfAs(doc, A4()); } catch (Exception ex) { Dialogs.Exception(ex); } };
        var print = B("Print", "", "Btn.Primary");
        print.IsDefault = true;
        print.Margin = new Thickness(0);
        print.Click += (_, _) => { try { PrintService.Print(doc, A4()); } catch (Exception ex) { Dialogs.Exception(ex); } };
        DockPanel.SetDock(close, Dock.Left);
        bar.Children.Add(close);
        DockPanel.SetDock(print, Dock.Right);
        DockPanel.SetDock(pdf, Dock.Right);
        bar.Children.Add(print);
        bar.Children.Add(pdf);
        root.Children.Add(bar);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        void Fill()
        {
            try { scroll.Content = A4() ? A4Pages(doc) : ThermalPaper(doc); }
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

    public static void Show(PrintDoc doc)
    {
        if (Dialogs.Headless) return;
        Build(doc).ShowDialog();
    }

    public static void Show(SlipModel m) => Show(new SlipDoc(m));
}
