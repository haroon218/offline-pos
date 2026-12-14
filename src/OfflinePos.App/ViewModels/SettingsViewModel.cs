using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OfflinePos.App.Infrastructure;
using OfflinePos.App.Printing;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;

namespace OfflinePos.App.ViewModels;

public sealed record BackupRow(string Path, string Name, DateTime Date, string Size);

public sealed partial class SettingsViewModel : ViewModelBase
{
    [ObservableProperty] private string _shopName = "";
    [ObservableProperty] private string _shopAddress = "";
    [ObservableProperty] private string _shopPhone = "";
    [ObservableProperty] private string _receiptFooter = "";
    [ObservableProperty] private string _currencySymbol = "";
    [ObservableProperty] private string? _receiptPrinter;
    [ObservableProperty] private string _receiptWidth = "80";
    [ObservableProperty] private bool _autoPrintReceipt;
    [ObservableProperty] private string? _labelPrinter;
    [ObservableProperty] private string _labelWidth = "38";
    [ObservableProperty] private string _labelHeight = "25";
    [ObservableProperty] private string _backupFolder = "";
    [ObservableProperty] private string _extraBackupFolder = "";
    [ObservableProperty] private bool _requireShift;
    [ObservableProperty] private BackupRow? _selectedBackup;
    [ObservableProperty] private string _integrityText = "";

    public ObservableCollection<string> Printers { get; } = new();
    public ObservableCollection<string> ReceiptWidths { get; } = new() { "58", "80" };
    public ObservableCollection<BackupRow> Backups { get; } = new();
    public string DataFolder => AppHost.DataFolder;
    public string DefaultBackupFolder => AppHost.Backup.DefaultFolder;

    private const string NoPrinter = "(Ask / Windows default)";

    public override void OnActivated() => Load();

    private void Load() => Try(() =>
    {
        var s = AppHost.Settings.GetAll();
        string G(string k) => s.TryGetValue(k, out var v) ? v : "";
        ShopName = G(SettingKeys.ShopName);
        ShopAddress = G(SettingKeys.ShopAddress);
        ShopPhone = G(SettingKeys.ShopPhone);
        ReceiptFooter = G(SettingKeys.ReceiptFooter);
        CurrencySymbol = G(SettingKeys.CurrencySymbol);
        ReceiptWidth = G(SettingKeys.ReceiptWidthMm) == "58" ? "58" : "80";
        AutoPrintReceipt = G(SettingKeys.AutoPrintReceipt) == "true";
        LabelWidth = G(SettingKeys.LabelWidthMm);
        LabelHeight = G(SettingKeys.LabelHeightMm);
        BackupFolder = G(SettingKeys.BackupFolder);
        ExtraBackupFolder = G(SettingKeys.ExtraBackupFolder);
        RequireShift = G(SettingKeys.RequireShiftForSales) == "true";

        Printers.Clear();
        Printers.Add(NoPrinter);
        try { foreach (var p in PrintService.InstalledPrinters()) Printers.Add(p); }
        catch (Exception ex) { Ui.LogError(ex); }
        ReceiptPrinter = Pick(G(SettingKeys.ReceiptPrinter));
        LabelPrinter = Pick(G(SettingKeys.LabelPrinter));
        LoadBackups();
    });

    private string Pick(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return NoPrinter;
        if (!Printers.Contains(name)) Printers.Add(name);
        return name;
    }

    private void LoadBackups()
    {
        Backups.Clear();
        foreach (var f in AppHost.Backup.ListBackups().Take(60))
            Backups.Add(new BackupRow(f.FullName, f.Name, f.LastWriteTime, $"{f.Length / 1024.0 / 1024.0:0.0} MB"));
    }

    [RelayCommand]
    private void Save()
    {
        Try(() =>
        {
            if (string.IsNullOrWhiteSpace(ShopName)) throw new BusinessException("Shop name is required.");
            if (!int.TryParse(LabelWidth, out var lw) || lw < 20 || lw > 120) throw new BusinessException("Label width must be between 20 and 120 mm.");
            if (!int.TryParse(LabelHeight, out var lh) || lh < 10 || lh > 100) throw new BusinessException("Label height must be between 10 and 100 mm.");
            foreach (var folder in new[] { BackupFolder, ExtraBackupFolder }.Where(f => !string.IsNullOrWhiteSpace(f)))
                if (!Path.IsPathRooted(folder)) throw new BusinessException($"\"{folder}\" is not a full folder path (for example D:\\POS Backups).");
            AppHost.Settings.Save(Session.Actor, new Dictionary<string, string>
            {
                [SettingKeys.ShopName] = ShopName.Trim(),
                [SettingKeys.ShopAddress] = ShopAddress.Trim(),
                [SettingKeys.ShopPhone] = ShopPhone.Trim(),
                [SettingKeys.ReceiptFooter] = ReceiptFooter.Trim(),
                [SettingKeys.CurrencySymbol] = string.IsNullOrWhiteSpace(CurrencySymbol) ? "Rs" : CurrencySymbol.Trim(),
                [SettingKeys.ReceiptPrinter] = ReceiptPrinter == NoPrinter || ReceiptPrinter == null ? "" : ReceiptPrinter,
                [SettingKeys.ReceiptWidthMm] = ReceiptWidth,
                [SettingKeys.AutoPrintReceipt] = AutoPrintReceipt ? "true" : "false",
                [SettingKeys.LabelPrinter] = LabelPrinter == NoPrinter || LabelPrinter == null ? "" : LabelPrinter,
                [SettingKeys.LabelWidthMm] = lw.ToString(),
                [SettingKeys.LabelHeightMm] = lh.ToString(),
                [SettingKeys.BackupFolder] = BackupFolder.Trim(),
                [SettingKeys.ExtraBackupFolder] = ExtraBackupFolder.Trim(),
                [SettingKeys.RequireShiftForSales] = RequireShift ? "true" : "false",
            });
            Session.RefreshSettings();
            Dialogs.Success("Settings saved.");
        });
    }

    [RelayCommand]
    private void BrowseBackup() => Browse(f => BackupFolder = f);

    [RelayCommand]
    private void BrowseExtra() => Browse(f => ExtraBackupFolder = f);

    private static void Browse(Action<string> set)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose folder" };
        if (dlg.ShowDialog(Ui.ActiveWindow) == true) set(dlg.FolderName);
    }

    [RelayCommand]
    private void TestReceipt() => Try(() =>
    {
        var sale = new Core.Domain.Sale
        {
            InvoiceNo = "TEST-000000", Date = DateTime.Now, GrossAmount = 100, Total = 100,
            PaidAmount = 100, Tendered = 100, User = Session.User,
            Lines = { new Core.Domain.SaleLine { ItemName = "Test item", UnitSymbol = "pc", Qty = 1, UnitPrice = 100, LineTotal = 100 } },
            Payments = { new Core.Domain.SalePayment { Amount = 100, Account = new Core.Domain.PaymentAccount { Name = "Cash" } } }
        };
        PrintService.PrintReceipt(sale);
    });

    [RelayCommand]
    private void BackupNow()
    {
        Try(() =>
        {
            var path = AppHost.Backup.BackupNow();
            LoadBackups();
            Dialogs.Success($"Backup saved:\n{path}" + (string.IsNullOrWhiteSpace(ExtraBackupFolder) ? "" : $"\n\nA copy was also written to {ExtraBackupFolder} if that drive is connected."));
        });
    }

    [RelayCommand]
    private void RestoreSelected()
    {
        if (SelectedBackup == null)
        {
            Dialogs.Info("Select a backup in the list first, or use \"Restore from file…\".");
            return;
        }
        Restore(SelectedBackup.Path);
    }

    [RelayCommand]
    private void RestoreFromFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "POS backup (*.db)|*.db", Title = "Choose backup file" };
        if (dlg.ShowDialog(Ui.ActiveWindow) == true) Restore(dlg.FileName);
    }

    private void Restore(string file)
    {
        if (!Dialogs.Confirm($"Restore the database from\n{Path.GetFileName(file)}?\n\nAll data entered after this backup will be replaced. " +
                             "A backup of the current data is made first. The program will restart.", "Restore backup", "Restore", "Cancel")) return;
        if (Try(() => AppHost.Backup.Restore(Session.Actor, file)))
        {
            Dialogs.Success("Restore complete. The program will now restart.");
            ((App)System.Windows.Application.Current).Restart();
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => Try(() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppHost.Backup.BackupFolder) { UseShellExecute = true }));

    [RelayCommand]
    private void CheckIntegrity()
    {
        Try(() =>
        {
            var issues = AppHost.Integrity.Check();
            if (issues.Count == 0)
            {
                IntegrityText = $"Checked {DateTime.Now:hh:mm tt}: all stock, account and party balances match their ledgers.";
                Dialogs.Success("Everything matches. Stock, cash/bank and customer/supplier balances agree with their ledgers.");
                return;
            }
            var list = string.Join("\n", issues.Take(15).Select(i => $"• {i.Area} – {i.Name}: expected {i.Expected:N3}, found {i.Found:N3}"));
            IntegrityText = $"{issues.Count} difference(s) found.";
            if (Dialogs.Confirm($"{issues.Count} cached balance(s) differ from the ledger:\n\n{list}\n\nRepair now? Cached balances will be rebuilt from the ledgers (a backup is made first).",
                    "Integrity check", "Repair", "Not now"))
            {
                AppHost.Backup.BackupNow("before-repair");
                var fixedIssues = AppHost.Integrity.Repair(Session.Actor);
                IntegrityText = $"Repaired {fixedIssues.Count} balance(s) at {DateTime.Now:hh:mm tt}.";
                Dialogs.Success(IntegrityText);
            }
        });
    }
}
