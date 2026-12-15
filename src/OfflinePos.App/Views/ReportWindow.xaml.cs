using System.Windows;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.Views;

public partial class ReportWindow : Window
{
    private readonly ReportResult _report;

    public ReportWindow(ReportResult report)
    {
        InitializeComponent();
        _report = report;
        Title = report.Title;
        Viewer.Report = report;
    }

    /// <summary>Runs a report and shows it in its own window.</summary>
    public static void Show(ReportParameters p)
    {
        try
        {
            var r = AppHost.Reports.Run(AppHost.Session.Actor, p);
            var w = new ReportWindow(r) { Owner = Ui.ActiveWindow };
            w.Show();
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }

    private void Print_Click(object sender, RoutedEventArgs e) => ReportActions.Print(_report);
    private void Excel_Click(object sender, RoutedEventArgs e) => ReportActions.Export(_report);
    private void Pdf_Click(object sender, RoutedEventArgs e) => ReportActions.Pdf(_report);
}

public static class ReportActions
{
    public static void Print(ReportResult report)
    {
        try { PrintService.PrintReport(report); }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }

    public static void Pdf(ReportResult report)
    {
        try { PrintService.SavePdfAs(new ReportDoc(report), a4: true); }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }

    public static void Export(ReportResult report)
    {
        try
        {
            var safe = string.Concat(report.Title.Split(System.IO.Path.GetInvalidFileNameChars()));
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"{safe} {DateTime.Now:yyyy-MM-dd HHmm}.xlsx",
                Filter = "Excel workbook (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx"
            };
            if (dlg.ShowDialog(Ui.ActiveWindow) != true) return;
            ExcelExporter.Export(report, AppHost.Session.ShopName, dlg.FileName);
            if (Dialogs.Confirm($"Saved to\n{dlg.FileName}\n\nOpen it now?", "Exported", "Open", "Close"))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Dialogs.Exception(ex);
        }
    }
}
