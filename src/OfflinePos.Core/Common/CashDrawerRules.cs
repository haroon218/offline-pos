using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Common;

/// <summary>When the cash drawer opens, and the printer command that opens it.</summary>
public static class CashDrawerRules
{
    public const string ManualOpenAction = "DrawerOpen";

    /// <summary>
    /// ESC/POS "pulse": ESC p m t1 t2, sent for both drawer connectors (pin 2 and pin 5) so it works with
    /// whichever one the drawer uses. Understood by practically every thermal receipt printer.
    /// </summary>
    /// <summary>
    /// ESC/POS "feed and cut": feeds the paper just past the cutter blade and cuts (partial cut, so the slip
    /// does not fall). Printers without a cutter ignore it.
    /// </summary>
    public static byte[] CutCommand { get; } = { 0x1D, 0x56, 0x42, 0x00 };

    public static byte[] KickCommand { get; } =
    {
        0x1B, 0x40,                   // initialise (no paper is fed)
        0x1B, 0x70, 0x00, 0x19, 0xFA, // pulse pin 2: on 50 ms, off 500 ms
        0x1B, 0x70, 0x01, 0x19, 0xFA, // pulse pin 5
    };

    /// <summary>A sale opens the drawer only when cash changes hands (cash paid or change given). Card and credit sales do not.</summary>
    public static bool OpensForSale(Sale sale, int cashAccountId) =>
        sale.Change > 0 || sale.Payments.Any(p => p.AccountId == cashAccountId && p.Amount > 0);

    /// <summary>Refunds and receipts open the drawer when the money goes to or from the cash account.</summary>
    public static bool OpensForAccount(int? accountId, decimal amount, int cashAccountId) =>
        accountId == cashAccountId && amount > 0;
}
