using System.IO;
using System.Windows;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Views;

/// <summary>Bulk import of items, customers and suppliers from the Excel template, with a row-by-row preview.</summary>
public partial class ImportWindow : Window
{
    private ImportPreview? _preview;
    public bool Imported { get; private set; }

    public ImportWindow()
    {
        InitializeComponent();
        RowsGrid.Visibility = Visibility.Collapsed;
    }

    /// <summary>Saves an empty template, e.g. to the Desktop, so it can be sent to whoever fills the stock list.</summary>
    private void Template_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Loc.T("Save import template"), Filter = "Excel workbook (*.xlsx)|*.xlsx",
                FileName = $"{AppHost.Session.ShopName} - stock import template.xlsx",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            };
            if (dlg.ShowDialog(this) != true) return;
            ImportService.CreateTemplate(dlg.FileName, AppHost.Session.ShopName);
            Dialogs.Success($"Template saved:\n{dlg.FileName}\n\nFill it in Excel (or send it to the owner), then choose it here to import.");
        }
        catch (IOException ex)
        {
            Dialogs.Error("The file could not be saved. If it is open in Excel, close it and try again.\n\n" + ex.Message);
        }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }

    private void Choose_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("Choose Excel file"), Filter = "Excel workbook (*.xlsx)|*.xlsx" };
        if (dlg.ShowDialog(this) != true) return;
        LoadFile(dlg.FileName);
    }

    public void LoadFile(string file)
    {
        try
        {
            _preview = AppHost.Import.Read(file);
            FileText.Text = Path.GetFileName(file);
            FileHint.Text = file;
            ShowPreview();
        }
        catch (Exception ex)
        {
            _preview = null;
            ShowPreview();
            Dialogs.Exception(ex);
        }
    }

    private void ShowPreview()
    {
        var p = _preview;
        bool has = p != null && p.Rows.Count > 0;
        Summary.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        RowsGrid.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        if (p == null)
        {
            ImportButton.IsEnabled = false;
            ImportText.Text = Loc.T("Import");
            FooterText.Text = "";
            return;
        }
        NewText.Text = $"{p.Count(ImportStatus.New)} {Loc.T("new")}";
        UpdateText.Text = $"{p.Count(ImportStatus.Update)} {Loc.T("to update")}";
        SkipText.Text = $"{p.Count(ImportStatus.Skip)} {Loc.T("already there")}";
        ErrorText.Text = $"{p.Count(ImportStatus.Error)} {Loc.T("with problems")}";
        Filter_Changed(this, new RoutedEventArgs());
        ImportButton.IsEnabled = p.ToImport > 0;
        ImportText.Text = $"{Loc.T("Import")} {p.ToImport} {Loc.T("rows")}";
        FooterText.Text = p.Rows.Count == 0
            ? Loc.T("The file has no filled rows.")
            : p.Count(ImportStatus.Error) > 0
                ? Loc.T("Rows with problems are skipped. Fix them in Excel and choose the file again, or import the good rows now.")
                : Loc.T("All rows look good.");
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_preview == null || RowsGrid == null) return;
        RowsGrid.ItemsSource = ErrorsOnly.IsChecked == true
            ? _preview.Rows.Where(r => r.Status == ImportStatus.Error).ToList()
            : _preview.Rows.OrderBy(r => r.Status == ImportStatus.Error ? 0 : 1).ToList();
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_preview == null || _preview.ToImport == 0) return;
        try
        {
            AppHost.Backup.BackupNow("before import");
        }
        catch (Exception ex) { Ui.LogError(ex); }
        try
        {
            var r = AppHost.Import.Import(AppHost.Session.Actor, _preview);
            Imported = true;
            var lines = new List<string>();
            if (r.ItemsAdded > 0) lines.Add($"{r.ItemsAdded} {Loc.T("items added")}");
            if (r.ItemsUpdated > 0) lines.Add($"{r.ItemsUpdated} {Loc.T("items updated")}");
            if (r.CategoriesAdded > 0) lines.Add($"{r.CategoriesAdded} {Loc.T("new categories")}");
            if (r.CustomersAdded > 0) lines.Add($"{r.CustomersAdded} {Loc.T("customers added")}");
            if (r.SuppliersAdded > 0) lines.Add($"{r.SuppliersAdded} {Loc.T("suppliers added")}");
            if (r.Failed.Count > 0)
                Dialogs.Warning(string.Join("\n", lines) + "\n\n" + Loc.T("Not imported") + ":\n" + string.Join("\n", r.Failed.Take(15)));
            else
                Dialogs.Success(Loc.T("Import finished.") + "\n\n" + string.Join("\n", lines));
            Close();
        }
        catch (Exception ex) { Dialogs.Exception(ex); }
    }
}
