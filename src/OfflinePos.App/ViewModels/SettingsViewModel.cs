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
    [ObservableProperty] private string _shopTaxNo = "";
    [ObservableProperty] private string _invoicePaper = PaperReceipt;
    [ObservableProperty] private string _receiptCode = CodeBarcode;
    [ObservableProperty] private string _currencySymbol = "";
    [ObservableProperty] private string? _receiptPrinter;
    [ObservableProperty] private string _receiptWidth = "80";
    [ObservableProperty] private bool _autoPrintReceipt;
    [ObservableProperty] private string? _labelPrinter;
    [ObservableProperty] private bool _cashDrawer;
    [ObservableProperty] private bool _receiptCut = true;
    [ObservableProperty] private string? _a4Printer;
    [ObservableProperty] private bool _askPrinter = true;
    [ObservableProperty] private string? _zoom;

    /// <summary>Screen size choices: automatic fit, or a fixed zoom.</summary>
    public static readonly (string Key, string Label)[] ZoomChoices =
    {
        ("auto", "Automatic (fits the screen)"), ("80", "80% (very small screen)"), ("90", "90%"), ("100", "100%"),
        ("110", "110%"), ("125", "125% (big screen)"), ("150", "150% (very big screen)"),
    };
    public List<string> Zooms { get; } = ZoomChoices.Select(z => Loc.T(z.Label)).ToList();
    [ObservableProperty] private string _labelWidth = "38";
    [ObservableProperty] private string _labelHeight = "25";
    [ObservableProperty] private string _backupFolder = "";
    [ObservableProperty] private string _extraBackupFolder = "";
    [ObservableProperty] private bool _requireShift;
    [ObservableProperty] private BackupRow? _selectedBackup;
    [ObservableProperty] private string _integrityText = "";
    [ObservableProperty] private string _tagline = "";
    [ObservableProperty] private string _logoMode = LogoBuiltIn;
    [ObservableProperty] private string _language = LangEnglish;

    public const string LogoBuiltIn = "Built-in tractor logo";
    public const string LogoCustom = "My own picture";
    public const string LogoNone = "No logo";
    public const string PaperReceipt = "Receipt printer (thermal)";
    public const string PaperA4 = "A4 invoice (normal printer)";
    public const string CodeBarcode = "Barcode";
    public const string CodeQr = "QR code";
    public const string CodeBoth = "QR code and barcode";
    public const string CodeNone = "None";
    public ObservableCollection<string> InvoicePapers { get; } = new() { PaperReceipt, PaperA4 };
    public ObservableCollection<string> ReceiptCodes { get; } = new() { CodeBarcode, CodeQr, CodeBoth, CodeNone };
    public const string LangEnglish = "English";
    public const string LangUrdu = "اردو (Urdu)";
    public Session S => Session;
    public ObservableCollection<string> LogoModes { get; } = new() { LogoBuiltIn, LogoCustom, LogoNone };
    public ObservableCollection<string> Languages { get; } = new() { LangEnglish, LangUrdu };

    public ObservableCollection<string> Printers { get; } = new();
    public ObservableCollection<string> ReceiptWidths { get; } = new() { "58", "80" };
    public ObservableCollection<BackupRow> Backups { get; } = new();
    public string DataFolder => AppHost.DataFolder;
    public string DefaultBackupFolder => AppHost.Backup.DefaultFolder;

    private const string NoPrinter = "(Windows default printer)";

    public override void OnActivated() => Load();

    private void Load() => Try(() =>
    {
        var s = AppHost.Settings.GetAll();
        string G(string k) => s.TryGetValue(k, out var v) ? v : "";
        ShopName = G(SettingKeys.ShopName);
        ShopAddress = G(SettingKeys.ShopAddress);
        ShopPhone = G(SettingKeys.ShopPhone);
        ReceiptFooter = G(SettingKeys.ReceiptFooter);
        ShopTaxNo = G(SettingKeys.ShopTaxNo);
        InvoicePaper = G(SettingKeys.InvoicePaper) == "a4" ? PaperA4 : PaperReceipt;
        ReceiptCode = G(SettingKeys.ReceiptCode) switch { "qr" => CodeQr, "both" => CodeBoth, "none" => CodeNone, _ => CodeBarcode };
        Tagline = G(SettingKeys.ShopTagline);
        LogoMode = G(SettingKeys.ShopLogo) switch { "custom" => LogoCustom, "none" => LogoNone, _ => LogoBuiltIn };
        Language = G(SettingKeys.Language) == "ur" ? LangUrdu : LangEnglish;
        CurrencySymbol = G(SettingKeys.CurrencySymbol);
        ReceiptWidth = G(SettingKeys.ReceiptWidthMm) == "58" ? "58" : "80";
        AutoPrintReceipt = G(SettingKeys.AutoPrintReceipt) == "true";
        CashDrawer = G(SettingKeys.CashDrawer) == "on";
        ReceiptCut = G(SettingKeys.ReceiptCut) != "off";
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
        A4Printer = Pick(G(SettingKeys.A4Printer));
        AskPrinter = G(SettingKeys.AskPrinter) != "false";
        var zi = Array.FindIndex(ZoomChoices, z => z.Key == G(SettingKeys.UiZoom));
        Zoom = Zooms[zi < 0 ? 0 : zi];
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
            // Barcode stickers on the receipt roll: almost always a wrong pick in the list.
            if (LabelPrinter is { } lp && lp != NoPrinter && lp == ReceiptPrinter)
                throw new BusinessException("The label printer is the same as the receipt printer, so barcode stickers would print on the receipt roll. Choose the barcode (label) printer under LABEL PRINTER.");
            foreach (var folder in new[] { BackupFolder, ExtraBackupFolder }.Where(f => !string.IsNullOrWhiteSpace(f)))
                if (!Path.IsPathRooted(folder)) throw new BusinessException($"\"{folder}\" is not a full folder path (for example D:\\POS Backups).");
            if (LogoMode == LogoCustom && !File.Exists(Branding.CustomLogoFile))
                throw new BusinessException("Choose a picture for the logo first, or pick another logo option.");
            var newLang = Language == LangUrdu ? "ur" : "en";
            bool langChanged = newLang != Session.Setting(SettingKeys.Language);
            AppHost.Settings.Save(Session.Actor, new Dictionary<string, string>
            {
                [SettingKeys.ShopName] = ShopName.Trim(),
                [SettingKeys.ShopTagline] = Tagline.Trim(),
                [SettingKeys.ShopLogo] = LogoMode == LogoCustom ? "custom" : LogoMode == LogoNone ? "none" : "builtin",
                [SettingKeys.Language] = newLang,
                [SettingKeys.ShopAddress] = ShopAddress.Trim(),
                [SettingKeys.ShopPhone] = ShopPhone.Trim(),
                [SettingKeys.ReceiptFooter] = ReceiptFooter.Trim(),
                [SettingKeys.ShopTaxNo] = ShopTaxNo.Trim(),
                [SettingKeys.InvoicePaper] = InvoicePaper == PaperA4 ? "a4" : "receipt",
                [SettingKeys.ReceiptCode] = ReceiptCode switch { CodeQr => "qr", CodeBoth => "both", CodeNone => "none", _ => "barcode" },
                [SettingKeys.CurrencySymbol] = string.IsNullOrWhiteSpace(CurrencySymbol) ? "Rs" : CurrencySymbol.Trim(),
                [SettingKeys.ReceiptPrinter] = ReceiptPrinter == NoPrinter || ReceiptPrinter == null ? "" : ReceiptPrinter,
                [SettingKeys.ReceiptWidthMm] = ReceiptWidth,
                [SettingKeys.AutoPrintReceipt] = AutoPrintReceipt ? "true" : "false",
                [SettingKeys.CashDrawer] = CashDrawer ? "on" : "off",
                [SettingKeys.ReceiptCut] = ReceiptCut ? "on" : "off",
                [SettingKeys.LabelPrinter] = LabelPrinter == NoPrinter || LabelPrinter == null ? "" : LabelPrinter,
                [SettingKeys.A4Printer] = A4Printer == NoPrinter || A4Printer == null ? "" : A4Printer,
                [SettingKeys.AskPrinter] = AskPrinter ? "true" : "false",
                [SettingKeys.UiZoom] = ZoomChoices[Math.Max(0, Zooms.IndexOf(Zoom ?? ""))].Key,
                [SettingKeys.LabelWidthMm] = lw.ToString(),
                [SettingKeys.LabelHeightMm] = lh.ToString(),
                [SettingKeys.BackupFolder] = BackupFolder.Trim(),
                [SettingKeys.ExtraBackupFolder] = ExtraBackupFolder.Trim(),
                [SettingKeys.RequireShiftForSales] = RequireShift ? "true" : "false",
            });
            Session.RefreshSettings();
            if (langChanged)
            {
                Loc.Load(newLang);
                Dialogs.Success("Settings saved. The app will now restart in the new language.");
                ((App)System.Windows.Application.Current).Restart();
                return;
            }
            (System.Windows.Application.Current.MainWindow as Views.MainWindow)?.Relayout();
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
    private void ChooseLogo() => Try(() =>
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choose logo picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dlg.ShowDialog(Ui.ActiveWindow) != true) return;
        Branding.SetCustomLogo(dlg.FileName);
        LogoMode = LogoCustom;
        AppHost.Settings.Save(Session.Actor, new Dictionary<string, string> { [SettingKeys.ShopLogo] = "custom" });
        Session.RefreshSettings();
    });

    /// <summary>A sample sale used to preview and test the receipt layout.</summary>
    public static Core.Domain.Sale SampleSale()
    {
        var cash = new Core.Domain.PaymentAccount { Name = "Cash", IsSystem = true };
        var sale = new Core.Domain.Sale
        {
            InvoiceNo = "INV-000123", Date = DateTime.Now, User = AppHost.Session.User,
            Lines =
            {
                new Core.Domain.SaleLine { ItemName = "Engine Oil 20W-50", UnitSymbol = "ltr", Qty = 7.5m, UnitPrice = 1150, LineTotal = 8625 },
                new Core.Domain.SaleLine { ItemName = "Oil Filter (MF-240)", UnitSymbol = "pcs", Qty = 1, UnitPrice = 850, DiscountPerUnit = 50, LineTotal = 800 },
                new Core.Domain.SaleLine { ItemName = "Clutch Plate 11 inch", UnitSymbol = "pcs", Qty = 2, UnitPrice = 7200, DiscountPerUnit = 250, LineTotal = 13900 },
            },
        };
        sale.GrossAmount = sale.Lines.Sum(l => l.GrossAmount);
        sale.LineDiscount = sale.GrossAmount - sale.Lines.Sum(l => l.LineTotal);
        sale.Total = sale.Lines.Sum(l => l.LineTotal);
        sale.PaidAmount = sale.Total;
        sale.Tendered = 25000;
        sale.Change = sale.Tendered - sale.Total;
        sale.Payments.Add(new Core.Domain.SalePayment { Amount = sale.Total, Account = cash });
        return sale;
    }

    [RelayCommand]
    private void PreviewReceipt() => Try(() => Views.ReceiptPreviewWindow.Show(SampleSale(), null, false));

    [RelayCommand]
    private void TestReceipt() => Try(() => PrintService.PrintReceipt(SampleSale()));

    [RelayCommand]
    private void TestDrawer() => Try(() =>
    {
        Infrastructure.CashDrawer.Test(ReceiptPrinter == NoPrinter ? null : ReceiptPrinter);
        Dialogs.Success("The open command was sent. If the drawer did not open, check that its cable is in the printer's drawer port and the printer is on.");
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
        if (!Dialogs.Confirm($"Restore the shop data from\n{Path.GetFileName(file)}?\n\nAll data entered after this backup will be replaced. " +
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
                IntegrityText = Loc.T($"Checked {DateTime.Now:hh:mm tt}: all stock, account and party balances match their ledgers.");
                Dialogs.Success("Everything matches. Stock, cash/bank and customer/supplier balances agree with their ledgers.");
                return;
            }
            var list = string.Join("\n", issues.Take(15).Select(i => $"• {i.Area} – {i.Name}: expected {i.Expected:N3}, found {i.Found:N3}"));
            IntegrityText = Loc.T($"{issues.Count} difference(s) found.");
            if (Dialogs.Confirm($"{issues.Count} cached balance(s) differ from the ledger:\n\n{list}\n\nRepair now? Cached balances will be rebuilt from the ledgers (a backup is made first).",
                    "Data check", "Repair", "Not now"))
            {
                AppHost.Backup.BackupNow("before-repair");
                var fixedIssues = AppHost.Integrity.Repair(Session.Actor);
                IntegrityText = Loc.T($"Repaired {fixedIssues.Count} balance(s) at {DateTime.Now:hh:mm tt}.");
                Dialogs.Success(IntegrityText);
            }
        });
    }
}
