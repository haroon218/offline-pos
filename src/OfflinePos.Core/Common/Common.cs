using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Common;

/// <summary>A rule was broken. The message is safe to show to the user.</summary>
public class BusinessException : Exception
{
    public BusinessException(string message) : base(message) { }
}

public interface IClock
{
    DateTime Now { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime Now => DateTime.Now;
}

/// <summary>The user performing an operation.</summary>
public sealed record Actor(int UserId, Role Role, string Name = "")
{
    public bool IsAdmin => Role == Role.Admin;
    public bool Can(Permission p) => Permissions.Allows(Role, p);
    public void Demand(Permission p)
    {
        if (!Can(p)) throw new BusinessException("You do not have permission for this action.");
    }
}

public enum Permission
{
    Pos,
    ViewSales,
    SaleReturn,
    ReceiveCustomerPayment,
    ManageItems,
    ManagePurchases,
    AdjustStock,
    ManageParties,
    ManageExpenses,
    ManageAccounts,
    ViewReports,
    ViewCostAndProfit,
    ManageUsers,
    ManageSettings,
    OverrideDiscount,
    CloseAnyShift,
    /// <summary>Open the cash drawer without a sale (for change, counting). Every opening is logged.</summary>
    OpenDrawer,
    /// <summary>Record a running expense (tea, transport ...). Cashiers pay it from the cash drawer only.</summary>
    AddExpense,
    /// <summary>Add a new item (from the till). Changing existing items needs ManageItems.</summary>
    AddItem,
    /// <summary>Correct a saved invoice (the old one is reversed and kept). Returns still need SaleReturn.</summary>
    EditSale
}

public static class Permissions
{
    private static readonly HashSet<Permission> Cashier = new()
    {
        Permission.Pos, Permission.ViewSales, Permission.ReceiveCustomerPayment, Permission.AddExpense, Permission.AddItem, Permission.EditSale
    };

    private static readonly HashSet<Permission> Manager = new(Cashier)
    {
        Permission.SaleReturn, Permission.ManageItems, Permission.ManagePurchases, Permission.AdjustStock,
        Permission.ManageParties, Permission.ManageExpenses, Permission.ManageAccounts, Permission.ViewReports,
        Permission.ViewCostAndProfit, Permission.CloseAnyShift, Permission.OpenDrawer
    };

    public static bool Allows(Role role, Permission p) => role switch
    {
        Role.Admin => true,
        Role.Manager => Manager.Contains(p),
        Role.Cashier => Cashier.Contains(p),
        _ => false
    };
}

public static class DateRange
{
    /// <summary>Start of the day (inclusive).</summary>
    public static DateTime From(DateTime d) => d.Date;
    /// <summary>Start of the next day (exclusive upper bound).</summary>
    public static DateTime ToExclusive(DateTime d) => d.Date >= DateTime.MaxValue.Date ? DateTime.MaxValue : d.Date.AddDays(1);
}
