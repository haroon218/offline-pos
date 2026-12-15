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
public static class PrintService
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
    private static void PrintVisualPage(FrameworkElement content, double widthDip, string? printer, string jobName)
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

        var dlg = CreateDialog(printer);
        dlg.PrintDocument(doc.DocumentPaginator, jobName);
    }

    // =====================================================================
    // Receipt
    // =====================================================================
    public static void PrintReceipt(Sale sale, decimal? previousBalance = null, bool copy = false)
    {
        var s = AppHost.Session;
        var widthMm = decimal.TryParse(s.Setting(SettingKeys.ReceiptWidthMm), out var w) && w >= 40 ? (double)w : 80;
        var printable = (widthMm - 8) * MmToDip; // ~4 mm margin each side
        var content = BuildReceipt(sale, printable, previousBalance, copy);
        var outer = new Border { Padding = new Thickness(4 * MmToDip, 2 * MmToDip, 4 * MmToDip, 8 * MmToDip), Child = content, Background = Brushes.White };
        PrintVisualPage(outer, widthMm * MmToDip, s.Setting(SettingKeys.ReceiptPrinter), "Receipt " + sale.InvoiceNo);
    }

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
        if (!string.IsNullOrWhiteSpace(phone)) panel.Children.Add(T(L("Phone") + ": " + phone, small, null, TextAlignment.Center));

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
        }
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
        var totalRow = Row(L("TOTAL"), $"{s.Currency} {sale.Total:N2}", true, width < 200 ? 14 : 16);
        foreach (var tb in totalRow.Children.OfType<TextBlock>()) tb.Foreground = Brushes.White;
        panel.Children.Add(new Border { Background = Brushes.Black, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 5, 0, 5), Child = totalRow });

        foreach (var p in sale.Payments)
            panel.Children.Add(Row($"{L("Paid")} ({p.Account?.Name})", p.Amount.ToString("N2")));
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

        // ---------- Return code: QR + barcode of the invoice number ----------
        double qr = Math.Min(92, width * 0.36);
        var codeRow = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        codeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        codeRow.ColumnDefinitions.Add(new ColumnDefinition());
        codeRow.Children.Add(QrVisual(sale.InvoiceNo, qr));
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        info.Children.Add(T(L("Returns & exchange"), small + 0.5, FontWeights.Bold));
        info.Children.Add(T(L("Bring this receipt. We scan this code to find your invoice."), small - 0.5));
        info.Children.Add(T(sale.InvoiceNo, small + 1.5, FontWeights.Bold));
        Grid.SetColumn(info, 1);
        codeRow.Children.Add(info);
        panel.Children.Add(codeRow);
        var bar = new Border { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Child = BarcodeVisual(sale.InvoiceNo, Math.Min(width * 0.9, 240), 34) };
        panel.Children.Add(bar);

        var footer = s.Setting(SettingKeys.ReceiptFooter);
        if (!string.IsNullOrWhiteSpace(footer)) panel.Children.Add(T(footer, small, FontWeights.SemiBold, TextAlignment.Center));
        panel.Children.Add(T($"{L("Printed")} {DateTime.Now:dd-MMM-yyyy hh:mm tt}", small - 1.5, null, TextAlignment.Center, Brushes.DimGray));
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
        if (showPrice)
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
            doc.DocumentPaginator.PageSize = new Size(w, h);
            foreach (var item in labels)
            {
                var page = new FixedPage { Width = w, Height = h, Background = Brushes.White };
                page.Children.Add(BuildLabel(item, wMm, hMm, showPrice, showShop));
                AddPage(doc, page);
            }
            CreateDialog(labelPrinter).PrintDocument(doc.DocumentPaginator, "Barcode labels");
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
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() == true) dlg.PrintDocument(doc.DocumentPaginator, "Barcode labels");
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
    public static void PrintReport(ReportResult report)
    {
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;
        bool landscape = report.Sections.Any(s => s.Columns.Count > 7);
        var size = new Size(dlg.PrintableAreaWidth, dlg.PrintableAreaHeight);
        if (landscape && size.Width < size.Height)
        {
            dlg.PrintTicket.PageOrientation = PageOrientation.Landscape;
            size = new Size(size.Height, size.Width);
        }
        var doc = BuildReportDocument(report, size);
        dlg.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator, report.Title);
    }

    public static FlowDocument BuildReportDocument(ReportResult report, Size pageSize)
    {
        var s = AppHost.Session;
        var doc = new FlowDocument
        {
            PageWidth = pageSize.Width, PageHeight = pageSize.Height, ColumnWidth = pageSize.Width,
            PagePadding = new Thickness(36), FontFamily = new FontFamily("Segoe UI"), FontSize = 10, Foreground = Brushes.Black,
            FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        doc.Blocks.Add(new Paragraph(new Run(s.ShopName)) { FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0) });
        doc.Blocks.Add(new Paragraph(new Run(Loc.T(report.Title))) { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) });
        doc.Blocks.Add(new Paragraph(new Run($"{report.Period}    ·    Printed {report.GeneratedAt:dd MMM yyyy HH:mm} by {s.User?.FullName}"))
        { Foreground = Brushes.DimGray, Margin = new Thickness(0, 2, 0, 10) });

        if (report.Kpis.Count > 0)
        {
            var t = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 10) };
            foreach (var _ in report.Kpis) t.Columns.Add(new TableColumn());
            var g = new TableRowGroup();
            var labels = new TableRow();
            var values = new TableRow();
            foreach (var k in report.Kpis)
            {
                labels.Cells.Add(new TableCell(new Paragraph(new Run(Loc.T(k.Label))) { Foreground = Brushes.DimGray, FontSize = 9 }) { Padding = new Thickness(6, 4, 6, 0), Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6)) });
                values.Cells.Add(new TableCell(new Paragraph(new Run(FormatValue(k.Value, k.Kind))) { FontSize = 13, FontWeight = FontWeights.Bold }) { Padding = new Thickness(6, 0, 6, 4), Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6)) });
            }
            g.Rows.Add(labels);
            g.Rows.Add(values);
            t.RowGroups.Add(g);
            doc.Blocks.Add(t);
        }

        foreach (var sec in report.Sections)
        {
            doc.Blocks.Add(new Paragraph(new Run(Loc.T(sec.Title))) { FontSize = 12, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 10, 0, 4) });
            var table = new Table { CellSpacing = 0, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 0, 0, 0.5) };
            foreach (var c in sec.Columns) table.Columns.Add(new TableColumn { Width = new GridLength(c.Width, GridUnitType.Star) });
            var group = new TableRowGroup();
            var head = new TableRow { Background = new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF0)) };
            foreach (var c in sec.Columns)
                head.Cells.Add(Cell(Loc.T(c.Header), IsNumeric(c.Kind), true));
            group.Rows.Add(head);
            for (int r = 0; r < sec.Rows.Count; r++)
            {
                var style = sec.Styles[r];
                var row = new TableRow();
                if (style == RowStyle.Warning) row.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xD6));
                if (style == RowStyle.Heading) row.Background = new SolidColorBrush(Color.FromRgb(0xF6, 0xF7, 0xF9));
                bool bold = style is RowStyle.Bold or RowStyle.Heading or RowStyle.Positive or RowStyle.Negative;
                for (int c = 0; c < sec.Columns.Count; c++)
                {
                    var cell = Cell(sec.Rows[r][c] is string cs ? Loc.T(cs) : FormatValue(sec.Rows[r][c], sec.Columns[c].Kind), IsNumeric(sec.Columns[c].Kind), bold);
                    if (style == RowStyle.Negative) cell.Foreground = Brushes.DarkRed;
                    row.Cells.Add(cell);
                }
                group.Rows.Add(row);
            }
            if (sec.HasTotals)
            {
                var t = sec.TotalsRow();
                var row = new TableRow { Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6)) };
                for (int c = 0; c < sec.Columns.Count; c++) row.Cells.Add(Cell(FormatValue(t[c], sec.Columns[c].Kind), IsNumeric(sec.Columns[c].Kind), true));
                group.Rows.Add(row);
            }
            table.RowGroups.Add(group);
            doc.Blocks.Add(table);
        }
        foreach (var n in report.Notes)
            doc.Blocks.Add(new Paragraph(new Run(Loc.T(n))) { FontStyle = FontStyles.Italic, Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 0) });
        return doc;
    }

    private static TableCell Cell(string text, bool right, bool bold) =>
        new(new Paragraph(new Run(text)) { TextAlignment = right ? TextAlignment.Right : TextAlignment.Left, Margin = new Thickness(0) })
        {
            Padding = new Thickness(4, 2, 4, 2), FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 0.5)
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
