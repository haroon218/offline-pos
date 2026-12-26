namespace OfflinePos.Core.Domain;

public enum Role
{
    Admin = 1,
    Manager = 2,
    Cashier = 3
}

/// <summary>Maximum discount an item may be sold with.</summary>
public enum DiscountType
{
    None = 0,
    /// <summary>Fixed amount per unit.</summary>
    Fixed = 1,
    /// <summary>Percentage of the sale price.</summary>
    Percent = 2,
    /// <summary>Any discount, up to the full price. The default for new items.</summary>
    Unlimited = 3
}

public enum PartyType
{
    Customer = 1,
    Supplier = 2
}

public enum AccountType
{
    Cash = 1,
    Bank = 2,
    Wallet = 3
}

public enum StockMovementType
{
    Opening = 1,
    Purchase = 2,
    PurchaseReturn = 3,
    Sale = 4,
    SaleReturn = 5,
    AdjustmentIn = 6,
    AdjustmentOut = 7,
    /// <summary>Stock re-counted in a new unit (e.g. 5 box → 60 pcs). Value is unchanged.</summary>
    UnitConversion = 8
}

public enum MoneyTxnType
{
    OpeningBalance = 1,
    Sale = 2,
    SaleReturn = 3,
    CustomerReceipt = 4,
    SupplierPayment = 5,
    Purchase = 6,
    PurchaseReturn = 7,
    Expense = 8,
    TransferIn = 9,
    TransferOut = 10,
    OwnerDeposit = 11,
    OwnerWithdrawal = 12,
    OtherIncome = 13,
    CashShortExcess = 14,
    /// <summary>Cash lent to a customer without goods; the customer owes it back.</summary>
    CustomerAdvance = 15
}

public enum PartyTxnType
{
    OpeningBalance = 1,
    Sale = 2,
    SaleReturn = 3,
    Receipt = 4,
    Purchase = 5,
    PurchaseReturn = 6,
    Payment = 7,
    Adjustment = 8,
    CashGiven = 9
}

public enum AdjustmentReason
{
    Damaged = 1,
    Lost = 2,
    Expired = 3,
    CountCorrection = 4,
    InternalUse = 5,
    Found = 6,
    /// <summary>Stock that was in the shop before the program was used. Not a gain: kept out of profit and loss.</summary>
    OpeningStock = 7,
    Other = 9
}

public enum ShiftStatus
{
    Open = 1,
    Closed = 2
}
