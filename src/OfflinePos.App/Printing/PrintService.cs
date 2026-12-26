using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.Printing;

/// <summary>Receipts, barcode labels and A4 reports. Works with any installed Windows printer.</summary>
public static partial class PrintService
{
    private const double MmToDip = 96.0 / 25.4;

    public static List<string> InstalledPrinters()
    {
        try
        {
            using var server = new LocalPrintServer();
            return server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
                .Select(q => q.FullName).OrderBy(n => n).ToList();
        }
        catch (Exception ex)
        {
            Ui.LogError(ex);
            return new List<string>();
        }
    }

    private static PrintDialog CreateDialog(string? printerName)
    {
        var dlg = new PrintDialog();
        if (!string.IsNullOrWhiteSpace(printerName))
        {
            try
            {
                using var server = new LocalPrintServer();
                var queue = server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections })
                    .FirstOrDefault(q => q.FullName == printerName);
                if (queue != null) dlg.PrintQueue = queue;
            }
            catch (Exception ex)
            {
                Ui.LogError(ex);
            }
        }
        return dlg;
    }

    /// <summary>Prints a single visual as one page exactly as tall as the content (for roll paper).</summary>
    private static void PrintVisualPage(FrameworkElement content, double widthDip, string? printer, string jobName) =>
        PrintVisualPage(content, widthDip, CreateDialog(printer), jobName);

    private static void PrintVisualPage(FrameworkElement content, double widthDip, PrintDialog dlg, string jobName, bool rollPaper = false)
    {
        content.Width = widthDip;
        content.Measure(new Size(widthDip, double.PositiveInfinity));
        content.Arrange(new Rect(content.DesiredSize));
        content.UpdateLayout();
        var height = Math.Max(content.ActualHeight, 50);

        var page = new FixedPage { Width = widthDip, Height = height, Background = Brushes.White };
        page.Children.Add(content);
        var pc = new PageContent();
        ((System.Windows.Markup.IAddChild)pc).AddChild(page);
        var doc = new FixedDocument();
        doc.DocumentPaginator.PageSize = new Size(widthDip, height);
        doc.Pages.Add(pc);
        if (rollPaper)
        {
            // Tell the driver the slip is exactly this long; otherwise it uses its default page
            // length and feeds blank paper above and below the receipt.
            try
            {
                dlg.PrintTicket.PageMediaSize = new PageMediaSize(widthDip, height);
                dlg.PrintTicket.PageOrientation = PageOrientation.Portrait;
                var merged = dlg.PrintQueue.MergeAndValidatePrintTicket(dlg.PrintQueue.UserPrintTicket, dlg.PrintTicket);
                dlg.PrintTicket = merged.ValidatedPrintTicket;
            }
            catch (Exception ex) { Ui.LogError(ex); }
        }
        dlg.PrintDocument(doc.DocumentPaginator, jobName);
    }

    // =====================================================================
    // Receipt
    // =====================================================================
    public static void PrintReceipt(Sale sale, decimal? previousBalance = null, bool copy = false, bool? ask = null) =>
        PrintThermal(new SaleDoc(sale, previousBalance, copy), ask);

    public static FrameworkElement BuildReceipt(Sale sale, double width, decimal? previousBalance, bool copy)
    {
        var s = AppHost.Session;
        var font = new FontFamily("Segoe UI");
        bool rtl = Loc.IsRtl;
        var panel = new StackPanel { Width = width, FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        double small = width < 200 ? 9 : 10;   // 58 mm paper gets slightly smaller text
        TextBlock T(string text, double size, FontWeight? weight = null, TextAlignment align = TextAlignment.Left, Brush? fg = null) =>
            new() { Text = text, FontSize = size, FontFamily = font, FontWeight = weight ?? FontWeights.Normal, TextAlignment = align, TextWrapping = TextWrapping.Wrap, Foreground = fg ?? Brushes.Black };
        string L(string en) => Loc.T(en);
        Grid Row(string left, string right, bool bold = false, double? size = null)
        {
            var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var w = bold ? FontWeights.Bold : FontWeights.Normal;
            g.Children.Add(T(left, size ?? small + 1, w));
            var r = T(right, size ?? small + 1, w, TextAlignment.Right);
            Grid.SetColumn(r, 1);
            g.Children.Add(r);
            return g;
        }
        UIElement Line(bool dashed = true, double thick = 1) => new Rectangle
        {
            Height = thick, Margin = new Thickness(0, 5, 0, 5), SnapsToDevicePixels = true,
            Stroke = Brushes.Black, StrokeThickness = thick, StrokeDashArray = dashed ? new DoubleCollection { 3, 2 } : null
        };
        // ---------- Header: logo, shop, contact ----------
        var logo = Branding.ReceiptLogo();
        if (logo != null)
            panel.Children.Add(new Image { Source = logo, Width = Math.Min(70, width * 0.3), Height = Math.Min(70, width * 0.3), Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(T(s.ShopName.ToUpperInvariant(), width < 200 ? 15 : 18, FontWeights.Black, TextAlignment.Center));
        if (!string.IsNullOrWhiteSpace(s.Tagline)) panel.Children.Add(T(s.Tagline, small + 0.5, FontWeights.SemiBold, TextAlignment.Center));
        var addr = s.Setting(SettingKeys.ShopAddress);
        if (!string.IsNullOrWhiteSpace(addr)) panel.Children.Add(T(addr, small, null, TextAlignment.Center));
        var phone = s.Setting(SettingKeys.ShopPhone);
        if (!string.IsNullOrWhiteSpace(phone)) panel.Children.Add(T(L("Phone") + ": " + phone, small + 1, FontWeights.SemiBold, TextAlignment.Center));
        var ntn = s.Setting(SettingKeys.ShopTaxNo);
        if (!string.IsNullOrWhiteSpace(ntn)) panel.Children.Add(T(L("NTN") + ": " + ntn, small, null, TextAlignment.Center));

        // Title band
        var title = copy ? L("DUPLICATE COPY") : (sale.CreditAmount > 0 ? L("CREDIT INVOICE") : L("SALE RECEIPT"));
        panel.Children.Add(new Border
        {
            Background = Brushes.Black, Margin = new Thickness(0, 8, 0, 6), Padding = new Thickness(0, 3, 0, 3),
            Child = T(title, small + 1, FontWeights.Bold, TextAlignment.Center, Brushes.White)
        });
        panel.Children.Add(Row(L("Invoice") + ": " + sale.InvoiceNo, sale.Date.ToString("dd-MMM-yyyy"), true, small + 0.5));
        panel.Children.Add(Row(L("Cashier") + ": " + (sale.User?.FullName ?? ""), sale.Date.ToString("hh:mm tt"), false, small));
        if (sale.Customer != null)
        {
            panel.Children.Add(Row(L("Customer") + ": " + sale.Customer.Name, "", true, small));
            if (!string.IsNullOrWhiteSpace(sale.Customer.Phone)) panel.Children.Add(Row(L("Phone") + ": " + sale.Customer.Phone, "", false, small));
            if (sale.WalkInName != null) panel.Children.Add(Row(L("Taken by") + ": " + sale.WalkInName, "", true, small));
        }
        else if (sale.WalkInName != null) panel.Children.Add(Row(L("Customer") + ": " + sale.WalkInName, "", true, small));
        panel.Children.Add(Line(false));

        // ---------- Items ----------
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
        void H(string text, int col, TextAlignment a) { var t = T(text, small - 0.5, FontWeights.Bold, a); Grid.SetColumn(t, col); head.Children.Add(t); }
        H(L("Qty"), 0, TextAlignment.Left); H(L("Rate"), 1, TextAlignment.Right); H(L("Amount"), 2, TextAlignment.Right);
        panel.Children.Add(T(L("Item"), small - 0.5, FontWeights.Bold));
        panel.Children.Add(head);
        panel.Children.Add(Line(true));
        int n = 0;
        foreach (var l in sale.Lines)
        {
            n++;
            panel.Children.Add(T($"{n}. {l.ItemName}", small + 1, FontWeights.SemiBold));
            var g = new Grid { Margin = new Thickness(0, 0, 0, 1) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) });
            var q = T($"{Ui.Qty(l.Qty)} {l.UnitSymbol}", small + 0.5);
            var r = T(l.UnitPrice.ToString("N2"), small + 0.5, null, TextAlignment.Right); Grid.SetColumn(r, 1);
            var a = T(l.GrossAmount.ToString("N2"), small + 0.5, FontWeights.SemiBold, TextAlignment.Right); Grid.SetColumn(a, 2);
            g.Children.Add(q); g.Children.Add(r); g.Children.Add(a);
            panel.Children.Add(g);
            var lineDisc = l.GrossAmount - l.LineTotal;
            if (lineDisc > 0)
                panel.Children.Add(Row("   " + L("Discount") + (l.DiscountPerUnit > 0 ? $" ({l.DiscountPerUnit:N2} × {Ui.Qty(l.Qty)})" : ""), "−" + lineDisc.ToString("N2"), false, small));
            if (l.ReturnedQty > 0)
                panel.Children.Add(Row("   " + L("Returned") + $": {Ui.Qty(l.ReturnedQty)} {l.UnitSymbol}", "−" + l.ReturnedAmount.ToString("N2"), false, small));
        }
        panel.Children.Add(Line(true));

        // ---------- Totals ----------
        panel.Children.Add(Row($"{L("Items")}: {sale.Lines.Count}    {L("Qty")}: {Ui.Qty(sale.Lines.Sum(l => l.Qty))}", "", false, small));
        panel.Children.Add(Row(L("Sub-total"), sale.GrossAmount.ToString("N2")));
        if (sale.LineDiscount > 0) panel.Children.Add(Row(L("Item discounts"), "−" + sale.LineDiscount.ToString("N2")));
        if (sale.BillDiscount > 0) panel.Children.Add(Row(L("Bill discount"), "−" + sale.BillDiscount.ToString("N2")));
        if (sale.ServiceCharge > 0)
        {
            panel.Children.Add(Row(L("Service charges"), sale.ServiceCharge.ToString("N2"), true));
            if (sale.ServiceNote != null) panel.Children.Add(T("   " + sale.ServiceNote, small));
        }
        var totalRow = Row(L("TOTAL"), $"{s.Currency} {sale.Total:N2}", true, width < 200 ? 14 : 16);
        foreach (var tb in totalRow.Children.OfType<TextBlock>()) tb.Foreground = Brushes.White;
        panel.Children.Add(new Border { Background = Brushes.Black, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 5, 0, 5), Child = totalRow });

        foreach (var p in sale.Payments)
        {
            panel.Children.Add(Row($"{L("Paid")} ({p.Account?.Name})", p.Amount.ToString("N2")));
            if (p.Reference != null) panel.Children.Add(Row($"  {L("Ref")}: {p.Reference}", ""));
        }
        if (sale.Change > 0)
        {
            panel.Children.Add(Row(L("Cash received"), (sale.Payments.Where(p => p.Account?.IsSystem == true).Sum(p => p.Amount) + sale.Change).ToString("N2")));
            panel.Children.Add(Row(L("Change returned"), sale.Change.ToString("N2"), true));
        }
        if (sale.CreditAmount > 0) panel.Children.Add(Row(L("On account (credit)"), sale.CreditAmount.ToString("N2"), true));
        if (sale.Customer != null && previousBalance != null)
        {
            panel.Children.Add(Line(true));
            panel.Children.Add(Row(L("Previous balance"), previousBalance.Value.ToString("N2")));
            panel.Children.Add(Row(L("This invoice (credit)"), sale.CreditAmount.ToString("N2")));
            panel.Children.Add(Row(L("Balance now"), (previousBalance.Value + sale.CreditAmount).ToString("N2"), true));
        }
        if (sale.ReturnedAmount > 0)
        {
            panel.Children.Add(Row(L("Returned"), "−" + sale.ReturnedAmount.ToString("N2"), true));
            panel.Children.Add(Row(L("Net after returns"), (sale.Total - sale.ReturnedAmount).ToString("N2"), true));
        }
        if (sale.TotalDiscount > 0)
            panel.Children.Add(T($"{L("You saved")} {s.Currency} {sale.TotalDiscount:N2}", small + 0.5, FontWeights.SemiBold, TextAlignment.Center));
        panel.Children.Add(Line(false));

        // ---------- Invoice code (setting: barcode / qr / both / none) ----------
        var mode = (s.Setting(SettingKeys.ReceiptCode) ?? "barcode").Trim().ToLowerInvariant();
        bool wantQr = mode is "qr" or "both", wantBar = mode is "barcode" or "both" or "";
        if (wantQr)
            panel.Children.Add(new Border { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Child = QrVisual(sale.InvoiceNo, Math.Min(86, width * 0.34)) });
        if (wantBar)
            panel.Children.Add(new Border { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Child = BarcodeVisual(sale.InvoiceNo, Math.Min(width * 0.9, 240), 34) });
        if (wantQr || wantBar)
            panel.Children.Add(T(sale.InvoiceNo, small, FontWeights.SemiBold, TextAlignment.Center));
        panel.Children.Add(new Rectangle { Height = 6 });

        var footer = s.Setting(SettingKeys.ReceiptFooter);
        if (!string.IsNullOrWhiteSpace(footer)) panel.Children.Add(T(footer, small, FontWeights.SemiBold, TextAlignment.Center));
        panel.Children.Add(T($"{L("Printed")} {DateTime.Now:dd-MMM-yyyy hh:mm tt}", small - 1.5, null, TextAlignment.Center));
        return panel;
    }

    /// <summary>QR code drawn as vector squares (prints sharp on any printer).</summary>
    public static FrameworkElement QrVisual(string text, double size)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var m = data.ModuleMatrix;
        int count = m.Count;
        double cell = size / count;
        var geo = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (int y = 0; y < count; y++)
            for (int x = 0; x < count; x++)
                if (m[y][x]) geo.Children.Add(new RectangleGeometry(new Rect(x * cell, y * cell, cell + 0.02, cell + 0.02)));
        geo.Freeze();
        return new Canvas { Width = size, Height = size, Background = Brushes.White, FlowDirection = FlowDirection.LeftToRight, Children = { new Path { Data = geo, Fill = Brushes.Black } } };
    }

    // =====================================================================
    // Barcodes
    // =====================================================================
    /// <summary>Draws a Code 128 barcode scaled to the given width.</summary>
    public static FrameworkElement BarcodeVisual(string text, double width, double height)
    {
        var widths = Code128.EncodeWidths(text);
        int modules = widths.Sum() + 20; // 10-module quiet zone each side
        double m = width / modules;
        var geo = new GeometryGroup { FillRule = FillRule.Nonzero };
        double x = 10 * m;
        for (int i = 0; i < widths.Count; i++)
        {
            double w = widths[i] * m;
            if (i % 2 == 0) geo.Children.Add(new RectangleGeometry(new Rect(x, 0, w, height)));
            x += w;
        }
        geo.Freeze();
        var path = new Path { Data = geo, Fill = Brushes.Black, SnapsToDevicePixels = false };
        return new Canvas { Width = width, Height = height, Children = { path }, Background = Brushes.White };
    }

    public static FrameworkElement BuildLabel(Item item, double widthMm, double heightMm, bool showPrice, bool showShop)
    {
        double w = widthMm * MmToDip, h = heightMm * MmToDip;
        var code = string.IsNullOrWhiteSpace(item.Barcode) ? item.Code : item.Barcode!;
        var font = new FontFamily("Segoe UI");
        var g = new Grid { Width = w, Height = h, Background = Brushes.White, ClipToBounds = true };
        var sp = new StackPanel { Margin = new Thickness(1.5 * MmToDip, 1 * MmToDip, 1.5 * MmToDip, 0.5 * MmToDip) };
        double inner = w - 3 * MmToDip;
        double fs = Math.Max(6, Math.Min(10, h / 11));
        if (showShop) sp.Children.Add(new TextBlock { Text = AppHost.Session.ShopName, FontSize = fs * 0.8, FontFamily = font, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.Black });
        sp.Children.Add(new TextBlock { Text = item.Name, FontSize = fs, FontWeight = FontWeights.SemiBold, FontFamily = font, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.Black });
        double barH = h * (showPrice ? 0.42 : 0.52) - (showShop ? fs : 0);
        sp.Children.Add(new Border { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0), Child = BarcodeVisual(code, inner, Math.Max(barH, 12)) });
        sp.Children.Add(new TextBlock { Text = code, FontSize = fs * 0.85, FontFamily = new FontFamily("Consolas"), TextAlignment = TextAlignment.Center, Foreground = Brushes.Black });
        if (showPrice && item.SalePrice > 0)
            sp.Children.Add(new TextBlock { Text = $"{AppHost.Session.Currency} {item.SalePrice:N2}", FontSize = fs * 1.2, FontWeight = FontWeights.Bold, FontFamily = font, TextAlignment = TextAlignment.Center, Foreground = Brushes.Black });
        g.Children.Add(sp);
        return g;
    }

    /// <summary>
    /// Prints labels. With a label printer each label is one page of the label size.
    /// With a normal printer labels are laid out on A4 sheets.
    /// </summary>
    public static void PrintLabels(IReadOnlyList<(Item Item, int Copies)> jobs, bool showPrice, bool showShop)
    {
        var s = AppHost.Session;
        double wMm = double.TryParse(s.Setting(SettingKeys.LabelWidthMm), out var lw) && lw > 10 ? lw : 38;
        double hMm = double.TryParse(s.Setting(SettingKeys.LabelHeightMm), out var lh) && lh > 10 ? lh : 25;
        var labelPrinter = s.Setting(SettingKeys.LabelPrinter);
        var labels = jobs.SelectMany(j => Enumerable.Repeat(j.Item, Math.Max(0, j.Copies))).ToList();
        if (labels.Count == 0) throw new BusinessException("Nothing to print.");

        var doc = new FixedDocument();
        double w = wMm * MmToDip, h = hMm * MmToDip;
        if (!string.IsNullOrWhiteSpace(labelPrinter))
        {
            // Never fall back to the Windows default printer (often the receipt printer) without saying so.
            if (!InstalledPrinters().Contains(labelPrinter))
                throw new BusinessException($"The label printer \"{labelPrinter}\" is not installed on this computer. Choose the barcode printer again in Settings → Printers.");
            if (labelPrinter == s.Setting(SettingKeys.ReceiptPrinter))
                throw new BusinessException("The label printer is set to the receipt printer. Choose the barcode (label) printer in Settings → Printers.");
            doc.DocumentPaginator.PageSize = new Size(w, h);
            foreach (var item in labels)
            {
                var page = new FixedPage { Width = w, Height = h, Background = Brushes.White };
                page.Children.Add(BuildLabel(item, wMm, hMm, showPrice, showShop));
                AddPage(doc, page);
            }
            var ldlg = ChoosePrinter(labelPrinter, null);
            if (ldlg == null) return;
            UseLabelSize(ldlg, w, h);
            ldlg.PrintDocument(doc.DocumentPaginator, "Barcode labels");
            return;
        }

        // A4 sheet: 210 × 297 mm with 8 mm margins.
        double pw = 210 * MmToDip, ph = 297 * MmToDip, margin = 8 * MmToDip, gap = 2 * MmToDip;
        int cols = Math.Max(1, (int)((pw - 2 * margin + gap) / (w + gap)));
        int rows = Math.Max(1, (int)((ph - 2 * margin + gap) / (h + gap)));
        doc.DocumentPaginator.PageSize = new Size(pw, ph);
        for (int start = 0; start < labels.Count; start += cols * rows)
        {
            var page = new FixedPage { Width = pw, Height = ph, Background = Brushes.White };
            for (int i = 0; i < cols * rows && start + i < labels.Count; i++)
            {
                var el = BuildLabel(labels[start + i], wMm, hMm, showPrice, showShop);
                var border = new Border { Child = el, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0.5) };
                FixedPage.SetLeft(border, margin + (i % cols) * (w + gap));
                FixedPage.SetTop(border, margin + (i / cols) * (h + gap));
                page.Children.Add(border);
            }
            AddPage(doc, page);
        }
        // Sticker sheets always go through the printer choice: they are printed on whichever printer has the sheets loaded.
        var dlg = ChoosePrinter(AppHost.Session.Setting(SettingKeys.A4Printer), true);
        dlg?.PrintDocument(doc.DocumentPaginator, "Barcode labels");
    }

    /// <summary>
    /// Tells the label printer the page is exactly one sticker. Without this the driver uses its own default
    /// page (often 4 × 6 inch) and one barcode runs over two or more stickers.
    /// </summary>
    private static void UseLabelSize(PrintDialog dlg, double w, double h)
    {
        try
        {
            dlg.PrintTicket.PageMediaSize = new PageMediaSize(w, h);
            dlg.PrintTicket.PageOrientation = PageOrientation.Portrait;
            dlg.PrintTicket.PageBorderless = PageBorderless.Borderless;
            var merged = dlg.PrintQueue.MergeAndValidatePrintTicket(dlg.PrintQueue.UserPrintTicket, dlg.PrintTicket);
            dlg.PrintTicket = merged.ValidatedPrintTicket;
            var got = dlg.PrintTicket.PageMediaSize;
            if (got?.Width is double gw && got.Height is double gh && (Math.Abs(gw - w) > 4 || Math.Abs(gh - h) > 4))
                Ui.LogError(new InvalidOperationException(
                    $"Label printer kept its page size {gw / MmToDip:0} × {gh / MmToDip:0} mm instead of {w / MmToDip:0} × {h / MmToDip:0} mm. Add this sticker size in the printer's Printing preferences."));
        }
        catch (Exception ex) { Ui.LogError(ex); }
    }

    private static void AddPage(FixedDocument doc, FixedPage page)
    {
        var pc = new PageContent();
        ((System.Windows.Markup.IAddChild)pc).AddChild(page);
        doc.Pages.Add(pc);
    }

    // =====================================================================
    // Reports (A4 via FlowDocument)
    // =====================================================================
    public static void PrintReport(ReportResult report) => PrintA4(new ReportDoc(report));

    /// <summary>Pages of a report with the shop name and title at the top and "Page x of y" at the bottom.</summary>
    public static DocumentPaginator ReportPaginator(FlowDocument doc, ReportResult report) =>
        new BrandedPaginator(((IDocumentPaginatorSource)doc).DocumentPaginator, AppHost.Session.ShopName, Loc.T(report.Title),
            $"{Loc.T("Printed")} {report.GeneratedAt:dd MMM yyyy, hh:mm tt}" + (AppHost.Session.User != null ? $"  ·  {AppHost.Session.User.FullName}" : ""));

    private static readonly SolidColorBrush Ink = Frozen(0x10, 0x18, 0x28);
    private static readonly SolidColorBrush Muted = Frozen(0x66, 0x70, 0x85);
    private static readonly SolidColorBrush Line = Frozen(0xE4, 0xE7, 0xEC);
    private static readonly SolidColorBrush HeadBg = Frozen(0x1D, 0x29, 0x39);
    private static readonly SolidColorBrush Zebra = Frozen(0xF9, 0xFA, 0xFB);
    private static readonly SolidColorBrush Soft = Frozen(0xF2, 0xF4, 0xF7);
    private static readonly SolidColorBrush AccentBrush = Frozen(0xF5, 0xA5, 0x24);
    private static readonly SolidColorBrush AccentSoftBrush = Frozen(0xFF, 0xF3, 0xDC);
    private static readonly SolidColorBrush Good = Frozen(0x07, 0x94, 0x55);
    private static readonly SolidColorBrush Bad = Frozen(0xD9, 0x2D, 0x20);

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static double PrintTextWidth(string text, double size, FontWeight weight) =>
        new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.Black, 1.0).WidthIncludingTrailingWhitespace;

    /// <summary>
    /// Column widths for a printed table, from what is in it: amounts, quantities and dates get exactly
    /// the room they need (they never break onto two lines); text columns share the rest by their content
    /// and may wrap between words. When even that does not fit, the table's font is made smaller.
    /// </summary>
    internal static (double[] Widths, double FontScale) PrintColumnWidths(ReportSection sec, double total)
    {
        const double pad = 12 + 1;      // cell padding left + right, plus rounding room
        const double body = 9.5;
        int n = sec.Columns.Count;
        var natural = new double[n];    // widest value on one line (or the heading)
        var minimum = new double[n];    // the narrowest a column may get
        var rigid = new bool[n];
        var totalsRow = sec.HasTotals ? sec.TotalsRow() : null;
        for (int c = 0; c < n; c++)
        {
            var col = sec.Columns[c];
            rigid[c] = IsNumeric(col.Kind) || col.Kind is ColKind.Date or ColKind.DateTime;
            var header = Loc.T(col.Header).ToUpperInvariant();
            // A heading may wrap between words, never inside one.
            double headWord = header.Split(' ', '/').Where(x => x.Length > 0).Select(x => PrintTextWidth(x, 8, FontWeights.Bold)).DefaultIfEmpty(0).Max();
            double headLine = PrintTextWidth(header, 8, FontWeights.Bold);
            var values = sec.Rows.Select(r => r[c]).Append(totalsRow?[c])
                .Select(v => v is string str ? Loc.T(str) : FormatValue(v, col.Kind))
                .Where(t => !string.IsNullOrEmpty(t)).OrderByDescending(t => t.Length).Distinct().Take(5).ToList();
            double valueLine = values.Select(t => PrintTextWidth(t, body, FontWeights.Bold)).DefaultIfEmpty(0).Max();
            double valueWord = values.SelectMany(t => t.Split(' ')).Where(x => x.Length > 0).OrderByDescending(x => x.Length).Take(5)
                .Select(x => PrintTextWidth(x, body, FontWeights.Bold)).DefaultIfEmpty(0).Max();
            natural[c] = (rigid[c] ? Math.Max(valueLine, headLine) : Math.Max(valueLine, Math.Min(headLine, Math.Max(valueLine, headWord) * 1.6))) + pad;
            natural[c] = Math.Max(natural[c], headWord + pad);
            minimum[c] = rigid[c] ? Math.Max(valueLine, headWord) + pad : Math.Max(Math.Min(valueWord, 110), headWord) + pad;
            if (rigid[c]) natural[c] = Math.Max(natural[c], minimum[c]);
        }
        double scale = 1;
        double minSum = minimum.Sum();
        if (minSum > total)
        {
            scale = Math.Max(0.7, total / minSum);
            for (int c = 0; c < n; c++) { natural[c] *= scale; minimum[c] *= scale; }
        }
        var w = new double[n];
        double fixedSum = 0, flexNatural = 0, flexMin = 0;
        for (int c = 0; c < n; c++)
            if (!rigid[c]) { flexNatural += natural[c]; flexMin += minimum[c]; }
        // Number columns get their heading on one line when the page has room for it, else just their values.
        double rigidNatural = Enumerable.Range(0, n).Where(c => rigid[c]).Sum(c => Math.Max(natural[c], minimum[c]));
        bool roomy = rigidNatural + flexNatural <= total;
        for (int c = 0; c < n; c++)
            if (rigid[c]) { w[c] = roomy ? Math.Max(natural[c], minimum[c]) : minimum[c]; fixedSum += w[c]; }
        double room = Math.Max(0, total - fixedSum);
        if (flexNatural <= room)
        {
            // Everything fits on one line: text columns get their full width and the spare room, by their weight.
            double spare = room - flexNatural;
            double weights = Enumerable.Range(0, n).Where(c => !rigid[c]).Sum(c => Math.Max(sec.Columns[c].Width, 1));
            for (int c = 0; c < n; c++)
                if (!rigid[c]) w[c] = natural[c] + (weights > 0 ? spare * Math.Max(sec.Columns[c].Width, 1) / weights : 0);
            if (weights == 0 && n > 0)
            {
                // Only number columns: spread the spare room over all of them.
                double extra = (total - w.Sum()) / n;
                for (int c = 0; c < n; c++) w[c] += extra;
            }
        }
        else
        {
            // Text columns wrap: each gets at least its longest word, the rest by how much text it has.
            double over = Math.Max(0, room - flexMin);
            double want = Math.Max(1, flexNatural - flexMin);
            for (int c = 0; c < n; c++)
                if (!rigid[c]) w[c] = minimum[c] + over * (natural[c] - minimum[c]) / want;
        }
        for (int c = 0; c < n; c++) w[c] = Math.Floor(w[c]);
        return (w, scale);
    }

    /// <summary>
    /// Sets exact column widths. Positive values are shares of what is left, negative values are fixed widths.
    /// (Star widths in printed tables can collapse, so every column gets a real width.)
    /// </summary>
    private static void Cols(Table t, double total, params double[] spec)
    {
        double fixedSum = spec.Where(v => v < 0).Sum(v => -v);
        double shares = spec.Where(v => v > 0).Sum();
        double rest = Math.Max(0, total - fixedSum - t.CellSpacing * (spec.Length + 1));
        foreach (var v in spec)
            t.Columns.Add(new TableColumn { Width = new GridLength(v < 0 ? -v : shares > 0 ? Math.Floor(rest * v / shares) : 0) });
    }

    public static FlowDocument BuildReportDocument(ReportResult report, Size pageSize)
    {
        var s = AppHost.Session;
        const double margin = 40;
        double W = pageSize.Width - 2 * margin;
        var doc = new FlowDocument
        {
            PageWidth = pageSize.Width, PageHeight = pageSize.Height, ColumnWidth = pageSize.Width,
            // Room at the top and bottom for the running header and the page footer.
            PagePadding = new Thickness(margin, margin + 18, margin, margin + 16),
            FontFamily = new FontFamily("Segoe UI"), FontSize = 9.5, Foreground = Ink,
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };

        // ---- Letterhead ----
        var head = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 14) };
        Cols(head, W, -58, 1, 1);
        var hg = new TableRowGroup();
        var hr = new TableRow();
        var logo = Branding.ScreenLogo();
        hr.Cells.Add(new TableCell(logo != null
            ? new BlockUIContainer(new Image { Source = logo, Width = 48, Height = 48, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left })
            : new Paragraph()));
        var shop = new Paragraph { Margin = new Thickness(0), LineHeight = 14 };
        shop.Inlines.Add(new Run(s.ShopName.ToUpperInvariant()) { FontSize = 15, FontWeight = FontWeights.Black });
        var contact = string.Join("   ·   ", new[] { s.Setting(SettingKeys.ShopAddress), s.Setting(SettingKeys.ShopPhone) }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (!string.IsNullOrWhiteSpace(s.Tagline)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(new Run(s.Tagline) { Foreground = Muted, FontSize = 9.5 }); }
        if (contact.Length > 0) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(new Run(contact) { Foreground = Muted, FontSize = 9 }); }
        hr.Cells.Add(new TableCell(shop) { Padding = new Thickness(6, 2, 0, 0) });
        var title = new Paragraph { TextAlignment = TextAlignment.Right, Margin = new Thickness(0), LineHeight = 15 };
        title.Inlines.Add(new Run(Loc.T(report.Title)) { FontSize = 16, FontWeight = FontWeights.Bold });
        title.Inlines.Add(new LineBreak());
        title.Inlines.Add(new Run(report.Period) { Foreground = Muted, FontSize = 9.5 });
        hr.Cells.Add(new TableCell(title));
        hg.Rows.Add(hr);
        head.RowGroups.Add(hg);
        doc.Blocks.Add(head);
        doc.Blocks.Add(new BlockUIContainer(new Border { Height = 3, Background = AccentBrush, CornerRadius = new CornerRadius(1.5) }) { Margin = new Thickness(0, 0, 0, 14) });

        // ---- KPI tiles ----
        if (report.Kpis.Count > 0)
        {
            var t = new Table { CellSpacing = 6, Margin = new Thickness(0, 0, 0, 8) };
            var perRow = Math.Min(report.Kpis.Count, 4);
            Cols(t, W, Enumerable.Repeat(1.0, perRow).ToArray());
            var g = new TableRowGroup();
            for (int i = 0; i < report.Kpis.Count; i += perRow)
            {
                var row = new TableRow();
                foreach (var k in report.Kpis.Skip(i).Take(perRow))
                {
                    var fg = k.Tone switch { Tone.Positive => Good, Tone.Negative => Bad, _ => Ink };
                    if (k.Kind == ColKind.Money && k.Value is decimal kv && kv < 0) fg = Bad;
                    var p = new Paragraph { Margin = new Thickness(0), LineHeight = 16 };
                    p.Inlines.Add(new Run(Loc.T(k.Label).ToUpperInvariant()) { FontSize = 7.5, FontWeight = FontWeights.SemiBold, Foreground = Muted });
                    p.Inlines.Add(new LineBreak());
                    p.Inlines.Add(new Run(FormatValue(k.Value, k.Kind)) { FontSize = 14, FontWeight = FontWeights.Bold, Foreground = fg });
                    row.Cells.Add(new TableCell(p)
                    {
                        Padding = new Thickness(10, 7, 10, 7), Background = k.Tone == Tone.Accent ? AccentSoftBrush : Soft,
                        BorderBrush = k.Tone == Tone.Accent ? AccentBrush : Line, BorderThickness = new Thickness(Loc.IsRtl ? 0 : 3, 0, Loc.IsRtl ? 3 : 0, 0)
                    });
                }
                g.Rows.Add(row);
            }
            t.RowGroups.Add(g);
            doc.Blocks.Add(t);
        }

        // ---- Sections ----
        foreach (var sec in report.Sections)
        {
            if (!string.IsNullOrWhiteSpace(sec.Title))
            {
                var st = new Paragraph { Margin = new Thickness(0, 12, 0, 6), KeepWithNext = true };
                st.Inlines.Add(new Run(Loc.T(sec.Title)) { FontSize = 11.5, FontWeight = FontWeights.Bold });
                if (sec.Rows.Count > 0) st.Inlines.Add(new Run($"   {sec.Rows.Count} {Loc.T("rows")}") { FontSize = 8.5, Foreground = Muted });
                doc.Blocks.Add(st);
            }
            if (sec.Rows.Count == 0)
            {
                doc.Blocks.Add(new Paragraph(new Run(Loc.T("No records for this period."))) { Foreground = Muted, Margin = new Thickness(0, 0, 0, 6) });
                continue;
            }
            var table = new Table { CellSpacing = 0 };
            var (widths, fontScale) = PrintColumnWidths(sec, W);
            foreach (var cw in widths) table.Columns.Add(new TableColumn { Width = new GridLength(cw) });
            if (fontScale < 1) table.FontSize = 9.5 * fontScale;
            var header = new TableRowGroup();
            var hrow = new TableRow { Background = HeadBg };
            foreach (var c in sec.Columns)
            {
                var cell = Cell(Loc.T(c.Header).ToUpperInvariant(), IsNumeric(c.Kind), true);
                cell.Foreground = Brushes.White;
                cell.FontSize = 8 * Math.Min(1, fontScale);
                cell.Padding = new Thickness(6, 5, 6, 5);
                cell.BorderThickness = new Thickness(0);
                hrow.Cells.Add(cell);
            }
            header.Rows.Add(hrow);
            table.RowGroups.Add(header);
            var group = new TableRowGroup();
            for (int r = 0; r < sec.Rows.Count; r++)
            {
                var style = sec.Styles[r];
                var row = new TableRow();
                row.Background = style switch
                {
                    RowStyle.Heading => AccentSoftBrush,
                    RowStyle.Warning => Frozen(0xFF, 0xF4, 0xD6),
                    RowStyle.Bold => Soft,
                    _ => r % 2 == 1 ? Zebra : null
                };
                bool bold = style is RowStyle.Bold or RowStyle.Heading or RowStyle.Positive or RowStyle.Negative;
                for (int c = 0; c < sec.Columns.Count; c++)
                {
                    var v = sec.Rows[r][c];
                    var cell = Cell(v is string cs ? Loc.T(cs) : FormatValue(v, sec.Columns[c].Kind), IsNumeric(sec.Columns[c].Kind), bold);
                    if (style == RowStyle.Negative || (v is decimal dv && dv < 0 && sec.Columns[c].Kind == ColKind.Money)) cell.Foreground = Bad;
                    if (style == RowStyle.Positive) cell.Foreground = Good;
                    row.Cells.Add(cell);
                }
                group.Rows.Add(row);
            }
            if (sec.HasTotals)
            {
                var t = sec.TotalsRow();
                var row = new TableRow { Background = Soft };
                for (int c = 0; c < sec.Columns.Count; c++)
                {
                    var cell = Cell(FormatValue(t[c], sec.Columns[c].Kind), IsNumeric(sec.Columns[c].Kind), true);
                    cell.BorderBrush = Ink;
                    cell.BorderThickness = new Thickness(0, 1, 0, 1);
                    row.Cells.Add(cell);
                }
                group.Rows.Add(row);
            }
            table.RowGroups.Add(group);
            doc.Blocks.Add(table);
        }
        foreach (var n in report.Notes)
            doc.Blocks.Add(new Paragraph(new Run("•  " + Loc.T(n))) { Foreground = Muted, FontSize = 8.5, Margin = new Thickness(0, 6, 0, 0) });
        return doc;
    }

    // =====================================================================
    // A4 invoice
    // =====================================================================
    /// <summary>Prints the receipt or the A4 invoice, as chosen in Settings (Invoice paper).</summary>
    /// <summary>Prints the sale on the paper chosen in Settings. ask: null = the Settings choice, false = straight to the printer (after a sale).</summary>
    public static void PrintInvoice(Sale sale, decimal? previousBalance = null, bool copy = false, bool? ask = null) =>
        Print(new SaleDoc(sale, previousBalance, copy), AppHost.Session.Setting(SettingKeys.InvoicePaper) == "a4", ask);

    public static void PrintInvoiceA4(Sale sale, decimal? previousBalance = null, bool copy = false, bool? ask = null) =>
        PrintA4(new SaleDoc(sale, previousBalance, copy), ask);

    public static DocumentPaginator InvoicePaginator(FlowDocument doc, Sale sale) =>
        new BrandedPaginator(((IDocumentPaginatorSource)doc).DocumentPaginator, AppHost.Session.ShopName, Loc.T("Invoice") + " " + sale.InvoiceNo,
            $"{Loc.T("Printed")} {DateTime.Now:dd MMM yyyy, hh:mm tt}");

    /// <summary>Renders pages to images (for on-screen previews and screenshots).</summary>
    public static List<System.Windows.Media.Imaging.BitmapSource> RenderPages(DocumentPaginator paginator, double scale = 1.5, int maxPages = 20)
    {
        var list = new List<System.Windows.Media.Imaging.BitmapSource>();
        paginator.ComputePageCount();
        for (int i = 0; i < Math.Min(paginator.PageCount, maxPages); i++) list.Add(RenderPage(paginator, i, scale));
        return list;
    }

    /// <summary>One page as a picture.</summary>
    public static System.Windows.Media.Imaging.BitmapSource RenderPage(DocumentPaginator paginator, int i, double scale)
    {
        {
            var page = paginator.GetPage(i);
            var size = page.Size;
            var host = new DrawingVisual();
            using (var dc = host.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(size));
                dc.PushTransform(new ScaleTransform(1, 1));
                dc.DrawRectangle(new VisualBrush(page.Visual) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) }, null, new Rect(size));
                dc.Pop();
            }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(size.Width * scale), (int)(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(host);
            bmp.Freeze();
            return bmp;
        }
    }

    public static readonly Size A4 = new(793.7, 1122.5);

    public static FlowDocument BuildInvoiceA4(Sale sale, Size pageSize, decimal? previousBalance, bool copy)
    {
        var s = AppHost.Session;
        string L(string en) => Loc.T(en);
        bool rtl = Loc.IsRtl;
        const double margin = 44;
        double W = pageSize.Width - 2 * margin;
        var doc = new FlowDocument
        {
            PageWidth = pageSize.Width, PageHeight = pageSize.Height, ColumnWidth = pageSize.Width,
            PagePadding = new Thickness(margin, margin, margin, margin + 16),
            FontFamily = new FontFamily("Segoe UI"), FontSize = 10, Foreground = Ink,
            FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        Run R(string text, double size, FontWeight? w = null, Brush? fg = null) => new(text) { FontSize = size, FontWeight = w ?? FontWeights.Normal, Foreground = fg ?? Ink };
        Paragraph P(TextAlignment a = TextAlignment.Left, double lh = 15) => new() { Margin = new Thickness(0), TextAlignment = a, LineHeight = lh };

        // ---- Letterhead: logo + shop on one side, INVOICE + number on the other ----
        var head = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 16) };
        Cols(head, W, -74, 1.4, 1);
        var hg = new TableRowGroup();
        var hr = new TableRow();
        var logo = Branding.ScreenLogo();
        hr.Cells.Add(new TableCell(logo != null
            ? new BlockUIContainer(new Image { Source = logo, Width = 64, Height = 64, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left })
            : new Paragraph()));
        var shop = P(lh: 15);
        shop.Inlines.Add(R(s.ShopName.ToUpperInvariant(), 20, FontWeights.Black));
        if (!string.IsNullOrWhiteSpace(s.Tagline)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(R(s.Tagline, 10, FontWeights.SemiBold, Muted)); }
        var addr = s.Setting(SettingKeys.ShopAddress);
        if (!string.IsNullOrWhiteSpace(addr)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(R(addr, 9.5, null, Muted)); }
        var phone = s.Setting(SettingKeys.ShopPhone);
        if (!string.IsNullOrWhiteSpace(phone)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(R(L("Phone") + ": ", 9.5, null, Muted)); shop.Inlines.Add(R(phone, 9.5, FontWeights.SemiBold)); }
        var ntn = s.Setting(SettingKeys.ShopTaxNo);
        if (!string.IsNullOrWhiteSpace(ntn)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(R(L("NTN") + ": ", 9.5, null, Muted)); shop.Inlines.Add(R(ntn, 9.5, FontWeights.SemiBold)); }
        hr.Cells.Add(new TableCell(shop) { Padding = new Thickness(8, 2, 0, 0) });
        var title = P(TextAlignment.Right, 18);
        title.Inlines.Add(R(copy ? L("INVOICE (COPY)") : L("INVOICE"), 24, FontWeights.Black, HeadBg));
        title.Inlines.Add(new LineBreak());
        title.Inlines.Add(R("# " + sale.InvoiceNo, 12, FontWeights.SemiBold, Muted));
        hr.Cells.Add(new TableCell(title));
        var codeCell = new TableCell(new BlockUIContainer(new Border
        {
            HorizontalAlignment = rtl ? HorizontalAlignment.Left : HorizontalAlignment.Right, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 6, 0, 0),
            Child = BarcodeVisual(sale.InvoiceNo, 150, 26)
        }));
        hg.Rows.Add(hr);
        var hr2 = new TableRow();
        hr2.Cells.Add(new TableCell(new Paragraph()) { ColumnSpan = 2 });
        hr2.Cells.Add(codeCell);
        hg.Rows.Add(hr2);
        head.RowGroups.Add(hg);
        doc.Blocks.Add(head);
        doc.Blocks.Add(new BlockUIContainer(new Border { Height = 3, Background = AccentBrush, CornerRadius = new CornerRadius(1.5) }) { Margin = new Thickness(0, 0, 0, 14) });

        // ---- Bill to / invoice details ----
        var info = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 16) };
        Cols(info, W, 1, -16, 1);
        double half = info.Columns[2].Width.Value;
        var ig = new TableRowGroup();
        var ir = new TableRow();
        var billTo = P(lh: 16);
        billTo.Inlines.Add(R(L("BILL TO"), 8, FontWeights.Bold, Muted));
        billTo.Inlines.Add(new LineBreak());
        billTo.Inlines.Add(R(sale.Customer?.Name ?? sale.WalkInName ?? L("Walk-in customer"), 13, FontWeights.Bold));
        if (sale.Customer != null && sale.WalkInName != null) { billTo.Inlines.Add(new LineBreak()); billTo.Inlines.Add(R(L("Taken by") + ": " + sale.WalkInName, 10, FontWeights.SemiBold)); }
        if (!string.IsNullOrWhiteSpace(sale.Customer?.Phone)) { billTo.Inlines.Add(new LineBreak()); billTo.Inlines.Add(R(sale.Customer!.Phone!, 10, null, Muted)); }
        if (!string.IsNullOrWhiteSpace(sale.Customer?.Address)) { billTo.Inlines.Add(new LineBreak()); billTo.Inlines.Add(R(sale.Customer!.Address!, 10, null, Muted)); }
        ir.Cells.Add(new TableCell(billTo) { Background = Soft, Padding = new Thickness(12, 10, 12, 10) });
        ir.Cells.Add(new TableCell(new Paragraph()));
        var det = new Table { CellSpacing = 0 };
        Cols(det, half - 26, 1, 1.3);
        var dg = new TableRowGroup();
        void D(string k, string v, bool bold = false)
        {
            var row = new TableRow();
            row.Cells.Add(new TableCell(new Paragraph(R(k, 9.5, null, Muted)) { Margin = new Thickness(0) }) { Padding = new Thickness(0, 2, 0, 2) });
            row.Cells.Add(new TableCell(new Paragraph(R(v, 10, bold ? FontWeights.Bold : FontWeights.SemiBold)) { Margin = new Thickness(0), TextAlignment = TextAlignment.Right }) { Padding = new Thickness(0, 2, 0, 2) });
            dg.Rows.Add(row);
        }
        D(L("Invoice no."), sale.InvoiceNo, true);
        D(L("Date"), sale.Date.ToString("dd MMM yyyy"));
        D(L("Time"), sale.Date.ToString("hh:mm tt"));
        D(L("Cashier"), sale.User?.FullName ?? "");
        D(L("Payment"), sale.CreditAmount <= 0 ? L("Paid") : sale.PaidAmount > 0 ? L("Part credit") : L("Credit"));
        det.RowGroups.Add(dg);
        ir.Cells.Add(new TableCell(det) { Padding = new Thickness(12, 8, 12, 8), BorderBrush = Line, BorderThickness = new Thickness(1) });
        ig.Rows.Add(ir);
        info.RowGroups.Add(ig);
        doc.Blocks.Add(info);

        // ---- Items ----
        var items = new Table { CellSpacing = 0 };
        double[] widths = { 0.35, 2.6, 0.95, 0.9, 0.95, 0.85, 1.1 };
        Cols(items, W, widths);
        var ihead = new TableRowGroup();
        var ihr = new TableRow { Background = HeadBg };
        string[] heads = { "#", L("ITEM"), L("CODE"), L("QTY"), L("RATE"), L("DISCOUNT"), L("AMOUNT") };
        for (int i = 0; i < heads.Length; i++)
        {
            var c = Cell(heads[i], i >= 3, true);
            c.Foreground = Brushes.White; c.FontSize = 8.5; c.Padding = new Thickness(7, 7, 7, 7); c.BorderThickness = new Thickness(0);
            ihr.Cells.Add(c);
        }
        ihead.Rows.Add(ihr);
        items.RowGroups.Add(ihead);
        var ib = new TableRowGroup();
        int n = 0;
        foreach (var l in sale.Lines)
        {
            n++;
            var row = new TableRow { Background = n % 2 == 0 ? Zebra : null };
            var disc = l.GrossAmount - l.LineTotal;
            TableCell C(string t, bool right, bool bold = false, Brush? fg = null)
            {
                var c = Cell(t, right, bold);
                c.Padding = new Thickness(7, 6, 7, 6);
                if (fg != null) c.Foreground = fg;
                return c;
            }
            row.Cells.Add(C(n.ToString(), false, false, Muted));
            var name = new Paragraph { Margin = new Thickness(0) };
            name.Inlines.Add(R(l.ItemName, 10, FontWeights.SemiBold));
            if (l.ReturnedQty > 0) { name.Inlines.Add(new LineBreak()); name.Inlines.Add(R($"{L("Returned")}: {Ui.Qty(l.ReturnedQty)} {l.UnitSymbol}  (−{l.ReturnedAmount:N2})", 8.5, null, Bad)); }
            row.Cells.Add(new TableCell(name) { Padding = new Thickness(7, 6, 7, 6), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 0.75) });
            row.Cells.Add(C(l.Item?.Code ?? "", false, false, Muted));
            row.Cells.Add(C($"{Ui.Qty(l.Qty)} {l.UnitSymbol}".Trim(), true));
            row.Cells.Add(C(l.UnitPrice.ToString("N2"), true));
            row.Cells.Add(C(disc > 0 ? "−" + disc.ToString("N2") : "—", true, false, disc > 0 ? Bad : Muted));
            row.Cells.Add(C(l.LineTotal.ToString("N2"), true, true));
            ib.Rows.Add(row);
        }
        items.RowGroups.Add(ib);
        doc.Blocks.Add(items);

        // ---- Totals (right) + amount in words (left) ----
        var tot = new Table { CellSpacing = 0, Margin = new Thickness(0, 14, 0, 0) };
        Cols(tot, W, 1.2, -18, 1);
        var tg = new TableRowGroup();
        var tr = new TableRow();
        var words = P(lh: 15);
        words.Inlines.Add(R(L("AMOUNT IN WORDS"), 8, FontWeights.Bold, Muted));
        words.Inlines.Add(new LineBreak());
        words.Inlines.Add(R(AmountWords.Rupees(sale.Total - sale.ReturnedAmount), 10, FontWeights.SemiBold));
        words.Inlines.Add(new LineBreak()); words.Inlines.Add(new LineBreak());
        words.Inlines.Add(R(L("ITEMS") + ": ", 8.5, FontWeights.Bold, Muted));
        words.Inlines.Add(R($"{sale.Lines.Count}    ", 9.5, FontWeights.SemiBold));
        words.Inlines.Add(R(L("TOTAL QTY") + ": ", 8.5, FontWeights.Bold, Muted));
        words.Inlines.Add(R(Ui.Qty(sale.Lines.Sum(l => l.Qty)), 9.5, FontWeights.SemiBold));
        if (sale.TotalDiscount > 0)
        {
            words.Inlines.Add(new LineBreak()); words.Inlines.Add(new LineBreak());
            words.Inlines.Add(R($"{L("You saved")} {s.Currency} {sale.TotalDiscount:N2}", 10, FontWeights.Bold, Good));
        }
        tr.Cells.Add(new TableCell(words) { Padding = new Thickness(0, 4, 0, 0) });
        tr.Cells.Add(new TableCell(new Paragraph()));
        var sums = new Table { CellSpacing = 0 };
        Cols(sums, tot.Columns[2].Width.Value - 2, 1.2, 1);
        var sg = new TableRowGroup();
        void S(string k, string v, bool strong = false, Brush? fg = null, Brush? bg = null)
        {
            var row = new TableRow { Background = bg };
            var pad = strong ? new Thickness(10, 7, 10, 7) : new Thickness(10, 3, 10, 3);
            row.Cells.Add(new TableCell(new Paragraph(R(k, strong ? 11 : 10, strong ? FontWeights.Bold : FontWeights.Normal, fg ?? (strong ? Ink : Muted))) { Margin = new Thickness(0) }) { Padding = pad });
            row.Cells.Add(new TableCell(new Paragraph(R(v, strong ? 13 : 10, strong ? FontWeights.Black : FontWeights.SemiBold, fg ?? Ink)) { Margin = new Thickness(0), TextAlignment = TextAlignment.Right }) { Padding = pad });
            sg.Rows.Add(row);
        }
        S(L("Sub-total"), sale.GrossAmount.ToString("N2"));
        if (sale.LineDiscount > 0) S(L("Item discounts"), "−" + sale.LineDiscount.ToString("N2"));
        if (sale.BillDiscount > 0) S(L("Bill discount"), "−" + sale.BillDiscount.ToString("N2"));
        if (sale.ServiceCharge > 0) S(L("Service charges") + (sale.ServiceNote != null ? $" · {sale.ServiceNote}" : ""), sale.ServiceCharge.ToString("N2"));
        S(L("TOTAL") + $" ({s.Currency})", sale.Total.ToString("N2"), true, Brushes.White, HeadBg);
        foreach (var p in sale.Payments)
            S($"{L("Paid")} · {p.Account?.Name}" + (p.Reference != null ? $" · {L("Ref")} {p.Reference}" : ""), p.Amount.ToString("N2"));
        if (sale.Change > 0) S(L("Change returned"), sale.Change.ToString("N2"));
        if (sale.ReturnedAmount > 0)
        {
            S(L("Returned"), "−" + sale.ReturnedAmount.ToString("N2"), false, Bad);
            S(L("Net after returns"), (sale.Total - sale.ReturnedAmount).ToString("N2"));
        }
        if (sale.CreditAmount > 0)
        {
            if (sale.Customer != null && previousBalance != null)
            {
                S(L("Previous balance"), previousBalance.Value.ToString("N2"));
                S(L("This invoice (credit)"), sale.CreditAmount.ToString("N2"));
                S(L("Balance due"), (previousBalance.Value + sale.CreditAmount).ToString("N2"), true, Ink, AccentSoftBrush);
            }
            else S(L("Balance due"), sale.CreditAmount.ToString("N2"), true, Ink, AccentSoftBrush);
        }
        sums.RowGroups.Add(sg);
        tr.Cells.Add(new TableCell(sums));
        tg.Rows.Add(tr);
        tot.RowGroups.Add(tg);
        doc.Blocks.Add(tot);

        // ---- Signatures + footer ----
        var sig = new Table { CellSpacing = 0, Margin = new Thickness(0, 54, 0, 0) };
        Cols(sig, W, 1, 1, 1);
        var sgg = new TableRowGroup();
        var sr = new TableRow();
        TableCell Sign(string label, TextAlignment a) => new(new Paragraph(R(label, 9, FontWeights.SemiBold, Muted)) { Margin = new Thickness(0), TextAlignment = a })
        { BorderBrush = Ink, BorderThickness = new Thickness(0, 0.75, 0, 0), Padding = new Thickness(0, 5, 0, 0) };
        sr.Cells.Add(Sign(L("Customer signature"), TextAlignment.Left));
        sr.Cells.Add(new TableCell(new Paragraph()));
        sr.Cells.Add(Sign(L("Authorised signature"), TextAlignment.Right));
        sgg.Rows.Add(sr);
        sig.RowGroups.Add(sgg);
        doc.Blocks.Add(sig);

        var footer = s.Setting(SettingKeys.ReceiptFooter);
        var thanks = new Paragraph { Margin = new Thickness(0, 26, 0, 0), TextAlignment = TextAlignment.Center, LineHeight = 15 };
        if (!string.IsNullOrWhiteSpace(footer)) thanks.Inlines.Add(R(footer, 11, FontWeights.Bold));
        var contact = string.Join("   ·   ", new[] { phone, addr }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (contact.Length > 0) { thanks.Inlines.Add(new LineBreak()); thanks.Inlines.Add(R(contact, 9, null, Muted)); }
        doc.Blocks.Add(thanks);
        return doc;
    }

    private static TableCell Cell(string text, bool right, bool bold) =>
        new(new Paragraph(new Run(text)) { TextAlignment = right ? TextAlignment.Right : TextAlignment.Left, Margin = new Thickness(0) })
        {
            Padding = new Thickness(6, 4, 6, 4), FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 0.75)
        };

    public static bool IsNumeric(ColKind k) => k is ColKind.Money or ColKind.Qty or ColKind.Percent or ColKind.Integer;

    public static string FormatValue(object? v, ColKind kind) => v switch
    {
        null => "",
        decimal d => kind switch
        {
            ColKind.Money => d.ToString("N2"),
            ColKind.Qty => d.ToString("#,##0.###"),
            ColKind.Percent => d.ToString("0.00") + "%",
            ColKind.Integer => d.ToString("N0"),
            _ => d.ToString("N2")
        },
        int i => i.ToString("N0"),
        DateTime dt => kind == ColKind.Date ? dt.ToString("dd-MMM-yy") : dt.ToString("dd-MMM-yy HH:mm"),
        _ => v.ToString() ?? ""
    };
}
