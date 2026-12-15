using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.Printing;

/// <summary>Something that can be shown, printed on roll paper and/or A4, and saved as PDF.</summary>
public abstract class PrintDoc
{
    /// <summary>Window title and PDF title, e.g. "Invoice INV-000012".</summary>
    public abstract string Name { get; }
    public virtual bool HasThermal => true;
    public virtual bool HasA4 => true;
    /// <summary>Which paper the preview opens on.</summary>
    public virtual bool PreferA4 => !HasThermal;
    /// <summary>The roll-paper content, laid out for the printable width.</summary>
    public abstract FrameworkElement Thermal(double printableWidth);
    /// <summary>A4 pages (portrait unless the document says otherwise).</summary>
    public abstract DocumentPaginator A4(Size page);
    public virtual bool Landscape => false;

    public string FileName => string.Concat(Name.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
}

public sealed class SaleDoc : PrintDoc
{
    private readonly Sale _sale;
    private readonly decimal? _previousBalance;
    private readonly bool _copy;
    public SaleDoc(Sale sale, decimal? previousBalance = null, bool copy = false) { _sale = sale; _previousBalance = previousBalance; _copy = copy; }
    public Sale Sale => _sale;
    public override string Name => Loc.T("Invoice") + " " + _sale.InvoiceNo;
    public override bool PreferA4 => AppHost.Session.Setting(SettingKeys.InvoicePaper) == "a4";
    public override FrameworkElement Thermal(double w) => PrintService.BuildReceipt(_sale, w, _previousBalance, _copy);
    public override DocumentPaginator A4(Size page) => PrintService.InvoicePaginator(PrintService.BuildInvoiceA4(_sale, page, _previousBalance, _copy), _sale);
}

public sealed class SlipDoc : PrintDoc
{
    private readonly SlipModel _m;
    public SlipDoc(SlipModel m) => _m = m;
    public override string Name => $"{_m.Title} {_m.Number}";
    public override FrameworkElement Thermal(double w) => PrintService.BuildSlip(_m, w);
    public override DocumentPaginator A4(Size page) =>
        new BrandedPaginator(((IDocumentPaginatorSource)PrintService.BuildSlipA4(_m, page)).DocumentPaginator, AppHost.Session.ShopName,
            $"{_m.Title} {_m.Number}", $"{Loc.T("Printed")} {DateTime.Now:dd MMM yyyy, hh:mm tt}");
}

public sealed class ReportDoc : PrintDoc
{
    private readonly ReportResult _r;
    public ReportDoc(ReportResult r) => _r = r;
    public override string Name => $"{Loc.T(_r.Title)} {_r.GeneratedAt:yyyy-MM-dd HHmm}";
    public override bool HasThermal => false;
    public override bool Landscape => _r.Sections.Any(s => s.Columns.Count > 7);
    public override FrameworkElement Thermal(double w) => throw new NotSupportedException();
    public override DocumentPaginator A4(Size page) => PrintService.ReportPaginator(PrintService.BuildReportDocument(_r, page), _r);
}

public static partial class PrintService
{
    /// <summary>
    /// Roll paper from Settings, and the width a thermal printer can actually print on it:
    /// 80 mm paper prints 72 mm (576 dots), 58 mm paper prints 48 mm (384 dots).
    /// </summary>
    public static (double PaperMm, double PrintableMm) ThermalPaper()
    {
        var paper = decimal.TryParse(AppHost.Session.Setting(SettingKeys.ReceiptWidthMm), out var w) && w >= 40 ? (double)w : 80;
        double printable = paper >= 76 ? 72 : paper >= 56 && paper <= 60 ? 48 : paper - 8;
        return (paper, printable);
    }

    /// <summary>Whether Print buttons show the printer choice first (Settings → Printers).</summary>
    public static bool AskPrinter => AppHost.Session.Setting(SettingKeys.AskPrinter) != "false";

    /// <summary>
    /// The print dialog with the right printer already selected. When asking, the user can pick another printer
    /// or cancel (returns null). Everything prints through here, so every Print button behaves the same.
    /// </summary>
    private static PrintDialog? ChoosePrinter(string? printer, bool? ask)
    {
        var dlg = CreateDialog(printer);
        if ((ask ?? AskPrinter) && dlg.ShowDialog() != true) return null;
        return dlg;
    }

    /// <summary>Prints on the receipt printer: one page exactly as long as the content, centred in what the printer can print.</summary>
    public static void PrintThermal(PrintDoc doc, bool? ask = null)
    {
        var s = AppHost.Session;
        var (paperMm, printableMm) = ThermalPaper();
        var dlg = ChoosePrinter(s.Setting(SettingKeys.ReceiptPrinter), ask);
        if (dlg == null) return;
        double paper = paperMm * MmToDip, content = printableMm * MmToDip, left = (paper - content) / 2;
        try
        {
            // Respect what the driver says it can print, so nothing is cut off on the right.
            var caps = dlg.PrintQueue.GetPrintCapabilities(dlg.PrintTicket);
            var area = caps.PageImageableArea;
            if (area != null && area.ExtentWidth > 50)
            {
                content = Math.Min(content, area.ExtentWidth - 2);
                left = area.OriginWidth + Math.Max(0, (area.ExtentWidth - content) / 2);
                paper = Math.Max(paper, left + content);
            }
        }
        catch (Exception ex) { Ui.LogError(ex); }

        var body = doc.Thermal(content);
        // Hardly any space above; a little below so the last line clears the tear bar / cutter.
        var outer = new Border { Padding = new Thickness(left, 0.5 * MmToDip, Math.Max(0, paper - left - content), 4 * MmToDip), Child = body, Background = Brushes.White };
        PrintVisualPage(outer, paper, dlg, doc.Name, rollPaper: true);
        CashDrawer.CutPaper(dlg.PrintQueue.FullName);
    }

    /// <summary>Prints A4 pages on the A4 printer from Settings (or the Windows default printer).</summary>
    public static void PrintA4(PrintDoc doc, bool? ask = null)
    {
        var dlg = ChoosePrinter(AppHost.Session.Setting(SettingKeys.A4Printer), ask);
        if (dlg == null) return;
        var size = new Size(dlg.PrintableAreaWidth > 0 ? dlg.PrintableAreaWidth : A4.Width, dlg.PrintableAreaHeight > 0 ? dlg.PrintableAreaHeight : A4.Height);
        if (doc.Landscape && size.Width < size.Height)
        {
            dlg.PrintTicket.PageOrientation = PageOrientation.Landscape;
            size = new Size(size.Height, size.Width);
        }
        dlg.PrintDocument(doc.A4(size), doc.Name);
    }

    public static void Print(PrintDoc doc, bool a4, bool? ask = null)
    {
        if (a4 || !doc.HasThermal) PrintA4(doc, ask);
        else PrintThermal(doc, ask);
    }

    // =====================================================================
    // PDF
    // =====================================================================
    /// <summary>
    /// Pages of the document as pictures for a PDF: A4 pages, or one roll-paper page as long as the slip.
    /// Pages are drawn one at a time while the file is written, so long reports do not fill the memory.
    /// </summary>
    public static (int Count, Func<int, PdfPage> Page) PdfPages(PrintDoc doc, bool a4)
    {
        if (a4 || !doc.HasThermal)
        {
            var size = doc.Landscape ? new Size(A4.Height, A4.Width) : A4;
            var pag = doc.A4(size);
            pag.ComputePageCount();
            int count = pag.PageCount;
            double scale = (count > 6 ? 150 : 200) / 96.0; // sharp invoices; lighter files for long reports
            return (count, i => ToPdfPage(RenderPage(pag, i, scale), size.Width / MmToDip, size.Height / MmToDip));
        }
        var page = ThermalPdfPage(doc);
        return (1, _ => page);
    }

    private static PdfPage ThermalPdfPage(PrintDoc doc)
    {
        const double PdfDpi = 203; // thermal printer resolution
        double scale = PdfDpi / 96.0;

        var (paperMm, printableMm) = ThermalPaper();
        double paper = paperMm * MmToDip, content = printableMm * MmToDip;
        var body = doc.Thermal(content);
        var outer = new Border { Padding = new Thickness((paper - content) / 2, 4 * MmToDip, (paper - content) / 2, 6 * MmToDip), Child = body, Background = Brushes.White, Width = paper };
        outer.Measure(new Size(paper, double.PositiveInfinity));
        outer.Arrange(new Rect(outer.DesiredSize));
        outer.UpdateLayout();
        double height = Math.Ceiling(outer.ActualHeight);
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(paper * scale), (int)Math.Ceiling(height * scale), PdfDpi, PdfDpi, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, paper, height));
        rtb.Render(dv);
        rtb.Render(outer);
        return ToPdfPage(rtb, paperMm, height / MmToDip);
    }

    private static PdfPage ToPdfPage(BitmapSource bmp, double widthMm, double heightMm)
    {
        var rgb24 = new FormatConvertedBitmap(bmp, PixelFormats.Rgb24, null, 0);
        int w = rgb24.PixelWidth, h = rgb24.PixelHeight, stride = w * 3;
        var pixels = new byte[stride * h];
        rgb24.CopyPixels(pixels, stride, 0);
        return new PdfPage(w, h, pixels, widthMm, heightMm);
    }

    public static void SavePdf(PrintDoc doc, bool a4, string path)
    {
        var (count, page) = PdfPages(doc, a4);
        PdfWriter.Save(path, count, page, doc.Name);
    }

    /// <summary>Asks where to save, writes the PDF and offers to open it.</summary>
    public static void SavePdfAs(PrintDoc doc, bool a4)
    {
        var folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), AppHost.Session.ShopName.Trim() is { Length: > 0 } n ? n : "POS", "PDF");
        try { System.IO.Directory.CreateDirectory(folder); } catch { folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); }
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = doc.FileName + ".pdf", InitialDirectory = folder,
            Filter = "PDF document (*.pdf)|*.pdf", DefaultExt = ".pdf"
        };
        if (dlg.ShowDialog(Ui.ActiveWindow) != true) return;
        Mouse(() => SavePdf(doc, a4, dlg.FileName));
        if (Dialogs.Confirm($"{Loc.T("Saved to")}\n{dlg.FileName}\n\n{Loc.T("Open it now?")}", Loc.T("PDF saved"), Loc.T("Open"), Loc.T("Close")))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
    }

    private static void Mouse(Action a)
    {
        var old = System.Windows.Input.Mouse.OverrideCursor;
        System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        try { a(); }
        finally { System.Windows.Input.Mouse.OverrideCursor = old; }
    }
}
