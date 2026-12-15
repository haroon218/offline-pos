using System.Printing;
using System.Runtime.InteropServices;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// Opens the cash drawer that is plugged into the receipt printer ("DK" / "Cash Drawer" port), by sending the
/// printer's drawer command straight to it. Nothing is printed and no paper is used.
/// </summary>
public static class CashDrawer
{
    public static bool Enabled => AppHost.Session.Setting(SettingKeys.CashDrawer) == "on";

    private static int CashAccountId => AppHost.Accounts.GetAccounts().First(a => a.IsSystem).Id;

    /// <summary>After a sale: opens only when cash was taken or change given. Never stops the sale if it fails.</summary>
    public static void ForSale(Sale sale)
    {
        if (!Enabled) return;
        Quiet(() => { if (CashDrawerRules.OpensForSale(sale, CashAccountId)) Kick(); });
    }

    /// <summary>After a refund or a payment received: opens only when the money goes through the cash drawer.</summary>
    public static void ForCash(int? accountId, decimal amount)
    {
        if (!Enabled) return;
        Quiet(() => { if (CashDrawerRules.OpensForAccount(accountId, amount, CashAccountId)) Kick(); });
    }

    /// <summary>Opens the drawer on request (button). Errors are shown to the user.</summary>
    public static void OpenNow() => Kick();

    /// <summary>Settings "Test drawer": opens through the printer picked on screen, before it is saved.</summary>
    public static void Test(string? printer) => Kick(printer);

    private static void Quiet(Action a)
    {
        try { a(); }
        catch (Exception ex) { Ui.LogError(ex); }
    }

    /// <summary>Cuts the receipt paper after a slip, if turned on in Settings. Never stops printing if it fails.</summary>
    public static void CutPaper(string printer)
    {
        if (SmokeTest.Active || AppHost.Session.Setting(SettingKeys.ReceiptCut) == "off") return;
        Quiet(() => { if (!SendRaw(printer, CashDrawerRules.CutCommand, "Cut paper")) Ui.LogError(new Exception($"Paper cut command failed on {printer}")); });
    }

    /// <summary>The receipt printer chosen in Settings, or the Windows default printer.</summary>
    public static string PrinterName(string? chosen = null)
    {
        var name = chosen ?? AppHost.Session.Setting(SettingKeys.ReceiptPrinter);
        if (!string.IsNullOrWhiteSpace(name)) return name;
        return LocalPrintServer.GetDefaultPrintQueue().FullName;
    }

    private static void Kick(string? chosen = null)
    {
        if (SmokeTest.Active) return; // the self-test never talks to hardware
        var printer = PrinterName(chosen);
        if (!SendRaw(printer, CashDrawerRules.KickCommand))
            throw new BusinessException($"Could not open the cash drawer through \"{printer}\". " +
                                        "Check that the printer is on and the drawer cable is in the printer's drawer port.");
    }

    // ---- Windows print spooler, RAW mode ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class DocInfo
    {
        public string DocName = "Open cash drawer";
        public string? OutputFile;
        public string DataType = "RAW";
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr handle);
    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int StartDocPrinter(IntPtr handle, int level, [In] DocInfo info);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr handle, byte[] bytes, int count, out int written);

    private static bool SendRaw(string printer, byte[] bytes, string docName = "Open cash drawer")
    {
        if (!OpenPrinter(printer, out var h, IntPtr.Zero)) return false;
        try
        {
            if (StartDocPrinter(h, 1, new DocInfo { DocName = docName }) == 0) return false;
            try
            {
                if (!StartPagePrinter(h)) return false;
                var ok = WritePrinter(h, bytes, bytes.Length, out var written) && written == bytes.Length;
                EndPagePrinter(h);
                return ok;
            }
            finally { EndDocPrinter(h); }
        }
        finally { ClosePrinter(h); }
    }
}
