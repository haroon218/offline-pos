namespace OfflinePos.Core.Domain;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string PasswordSalt { get; set; } = "";
    public Role Role { get; set; }
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A shelf (rack, almirah ...) of the shop layout, set up once in Items &amp; Stock → Shelves. Its rows and cabins
/// fill the place drop-downs of the item form and the purchase screen.
/// </summary>
public class ShopShelf
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Number of rows (levels), numbered 1..Rows from the top. 0 = this shelf has no rows.</summary>
    public int Rows { get; set; }
    /// <summary>Cabins (boxes, drawers) in each row, numbered 1..Cabins. 0 = no cabins.</summary>
    public int Cabins { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Unit
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Symbol { get; set; } = "";
    /// <summary>True when fractional quantities are allowed (kg, litre, meter).</summary>
    public bool AllowDecimal { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Item
{
    public int Id { get; set; }
    /// <summary>Unique short code / SKU typed at the counter.</summary>
    public string Code { get; set; } = "";
    public string? Barcode { get; set; }
    public string Name { get; set; } = "";
    public int CategoryId { get; set; }
    public Category? Category { get; set; }
    public int UnitId { get; set; }
    public Unit? Unit { get; set; }

    public decimal SalePrice { get; set; }
    public decimal LastPurchaseCost { get; set; }
    public DiscountType MaxDiscountType { get; set; }
    public decimal MaxDiscountValue { get; set; }
    public decimal ReorderLevel { get; set; }

    /// <summary>Cached on-hand quantity. Always equal to the sum of stock movements.</summary>
    public decimal StockQty { get; set; }
    /// <summary>Cached on-hand value at cost. Always equal to the sum of stock movement values.</summary>
    public decimal StockValue { get; set; }

    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Where the item is kept in the shop: shelf (rack / almirah), row on that shelf, and cabin (box / drawer).</summary>
    public string? Shelf { get; set; }
    public string? Row { get; set; }
    public string? Cabin { get; set; }

    /// <summary>"Shelf A · Row 3 · Cabin 12", or empty when no place is set.</summary>
    public string LocationText => Common.ShopLocation.Format(Shelf, Row, Cabin);
    public bool HasLocation => LocationText.Length > 0;

    /// <summary>Moving weighted average cost per unit.</summary>
    public decimal AverageCost => StockQty > 0 ? Money.RoundCost(StockValue / StockQty) : LastPurchaseCost;

    /// <summary>Maximum discount allowed per unit.</summary>
    public decimal MaxDiscountPerUnit => Pricing.MaxDiscountPerUnit(SalePrice, MaxDiscountType, MaxDiscountValue);

    public decimal MinimumSalePrice => SalePrice - MaxDiscountPerUnit;

    public bool IsLowStock => IsActive && ReorderLevel > 0 && StockQty <= ReorderLevel;
}

public class Party
{
    public int Id { get; set; }
    public PartyType Type { get; set; }
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public string? Address { get; set; }
    /// <summary>0 = no limit (customers only).</summary>
    public decimal CreditLimit { get; set; }
    /// <summary>
    /// Cached balance. Customers: amount they owe the shop (receivable).
    /// Suppliers: amount the shop owes them (payable). Negative means advance.
    /// </summary>
    public decimal Balance { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public class PaymentAccount
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public AccountType Type { get; set; }
    /// <summary>Cached balance. Always equal to the sum of money transactions.</summary>
    public decimal Balance { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>The main cash drawer; cannot be deactivated.</summary>
    public bool IsSystem { get; set; }
}

public class Sale
{
    public int Id { get; set; }
    public string InvoiceNo { get; set; } = "";
    public DateTime Date { get; set; }
    public int? CustomerId { get; set; }
    public Party? Customer { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int? ShiftId { get; set; }

    /// <summary>Sum of qty × list price.</summary>
    public decimal GrossAmount { get; set; }
    public decimal LineDiscount { get; set; }
    public decimal BillDiscount { get; set; }
    /// <summary>Net invoice amount payable by the customer.</summary>
    public decimal Total { get; set; }
    /// <summary>Paid immediately through payment accounts (after change).</summary>
    public decimal PaidAmount { get; set; }
    /// <summary>Put on the customer's account (udhaar).</summary>
    public decimal CreditAmount { get; set; }
    public decimal Tendered { get; set; }
    public decimal Change { get; set; }
    public decimal CostTotal { get; set; }
    public decimal ReturnedAmount { get; set; }
    public bool DiscountOverridden { get; set; }
    public string? Notes { get; set; }
    /// <summary>
    /// The person at the counter, printed on the bill: the buyer's name when no saved customer is chosen,
    /// or whoever the customer sent to collect the goods on their account.
    /// </summary>
    public string? WalkInName { get; set; }
    /// <summary>Labour / workshop service billed with the invoice. Part of Total; has no stock cost.</summary>
    public decimal ServiceCharge { get; set; }
    public string? ServiceNote { get; set; }
    public decimal ReturnedServiceCharge { get; set; }

    public string? BuyerName => Customer == null ? WalkInName : WalkInName == null ? Customer.Name : $"{Customer.Name} ({WalkInName})";

    public List<SaleLine> Lines { get; set; } = new();
    public List<SalePayment> Payments { get; set; } = new();

    public decimal TotalDiscount => LineDiscount + BillDiscount;
    public decimal Profit => Total - CostTotal;
}

public class SaleLine
{
    public int Id { get; set; }
    public int SaleId { get; set; }
    public Sale? Sale { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public string ItemName { get; set; } = "";
    public string UnitSymbol { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPerUnit { get; set; }
    /// <summary>Portion of the bill discount allocated to this line.</summary>
    public decimal BillDiscountShare { get; set; }
    /// <summary>Net amount of the line after all discounts.</summary>
    public decimal LineTotal { get; set; }
    public decimal UnitCost { get; set; }
    public decimal CostTotal { get; set; }
    public decimal ReturnedQty { get; set; }
    public decimal ReturnedAmount { get; set; }
    public decimal ReturnedCost { get; set; }

    public decimal GrossAmount => Money.Round(Qty * UnitPrice);
    public decimal TotalDiscount => GrossAmount - LineTotal;
}

public class SalePayment
{
    public int Id { get; set; }
    public int SaleId { get; set; }
    public int AccountId { get; set; }
    public PaymentAccount? Account { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Card slip / bank transfer / wallet transaction number (optional). Never a card number.</summary>
    public string? Reference { get; set; }
}

public class SaleReturn
{
    public int Id { get; set; }
    public string ReturnNo { get; set; } = "";
    public DateTime Date { get; set; }
    public int? SaleId { get; set; }
    public Sale? Sale { get; set; }
    public int? CustomerId { get; set; }
    public Party? Customer { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int? ShiftId { get; set; }
    public decimal Total { get; set; }
    public decimal CostTotal { get; set; }
    public int? RefundAccountId { get; set; }
    public PaymentAccount? RefundAccount { get; set; }
    public decimal RefundAmount { get; set; }
    /// <summary>Amount deducted from the customer's balance instead of paid back.</summary>
    public decimal CreditAmount { get; set; }
    public string? Reason { get; set; }
    /// <summary>Service charge given back with this return (included in Total).</summary>
    public decimal ServiceCharge { get; set; }
    public List<SaleReturnLine> Lines { get; set; } = new();
}

public class SaleReturnLine
{
    public int Id { get; set; }
    public int SaleReturnId { get; set; }
    public int? SaleLineId { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public string ItemName { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal LineTotal { get; set; }
    public decimal CostTotal { get; set; }
}

public class Purchase
{
    public int Id { get; set; }
    public string PurchaseNo { get; set; } = "";
    public DateTime Date { get; set; }
    public int? SupplierId { get; set; }
    public Party? Supplier { get; set; }
    public string? SupplierInvoiceNo { get; set; }
    public decimal SubTotal { get; set; }
    public decimal Discount { get; set; }
    /// <summary>Freight, loading and other charges added to the cost of the goods.</summary>
    public decimal OtherCharges { get; set; }
    public decimal Total { get; set; }
    public int? PaidAccountId { get; set; }
    public PaymentAccount? PaidAccount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public string? Notes { get; set; }
    public List<PurchaseLine> Lines { get; set; } = new();
}

public class PurchaseLine
{
    public int Id { get; set; }
    public int PurchaseId { get; set; }
    public Purchase? Purchase { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public string ItemName { get; set; } = "";
    /// <summary>Unit of the item when it was bought (items can change unit later).</summary>
    public string UnitSymbol { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineTotal { get; set; }
    /// <summary>Line value after spreading discount and other charges. Added to stock value.</summary>
    public decimal LandedTotal { get; set; }
    public decimal ReturnedQty { get; set; }

    public decimal LandedUnitCost => Qty == 0 ? 0 : Money.RoundCost(LandedTotal / Qty);
}

public class PurchaseReturn
{
    public int Id { get; set; }
    public string ReturnNo { get; set; } = "";
    public DateTime Date { get; set; }
    public int? PurchaseId { get; set; }
    public Purchase? Purchase { get; set; }
    public int? SupplierId { get; set; }
    public Party? Supplier { get; set; }
    /// <summary>Amount the supplier gives back (refund + credit).</summary>
    public decimal Total { get; set; }
    /// <summary>Stock value removed at average cost.</summary>
    public decimal CostTotal { get; set; }
    public int? RefundAccountId { get; set; }
    public PaymentAccount? RefundAccount { get; set; }
    public decimal RefundAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    /// <summary>Why the goods went back, e.g. "Damaged / defective" (see <see cref="PurchaseReturnReasons"/>).</summary>
    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public List<PurchaseReturnLine> Lines { get; set; } = new();

    /// <summary>Gain (positive) or loss (negative) versus stock value.</summary>
    public decimal Difference => Total - CostTotal;
}

public class PurchaseReturnLine
{
    public int Id { get; set; }
    public int PurchaseReturnId { get; set; }
    public int? PurchaseLineId { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public string ItemName { get; set; } = "";
    public decimal Qty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
    public decimal CostTotal { get; set; }
}

public class StockAdjustment
{
    public int Id { get; set; }
    public string AdjustmentNo { get; set; } = "";
    public DateTime Date { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public string ItemName { get; set; } = "";
    /// <summary>Positive = stock added, negative = stock removed.</summary>
    public decimal QtyChange { get; set; }
    /// <summary>Positive = gain, negative = loss.</summary>
    public decimal ValueChange { get; set; }
    public AdjustmentReason Reason { get; set; }
    public string? Notes { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
}

public class StockMovement
{
    public long Id { get; set; }
    public DateTime Date { get; set; }
    public int ItemId { get; set; }
    public Item? Item { get; set; }
    public StockMovementType Type { get; set; }
    public int RefId { get; set; }
    public string RefNo { get; set; } = "";
    public decimal QtyIn { get; set; }
    public decimal QtyOut { get; set; }
    public decimal ValueIn { get; set; }
    public decimal ValueOut { get; set; }
    public int UserId { get; set; }
}

public class MoneyTransaction
{
    public long Id { get; set; }
    public DateTime Date { get; set; }
    public int AccountId { get; set; }
    public PaymentAccount? Account { get; set; }
    public MoneyTxnType Type { get; set; }
    public decimal AmountIn { get; set; }
    public decimal AmountOut { get; set; }
    public int? RefId { get; set; }
    public string? RefNo { get; set; }
    public int? PartyId { get; set; }
    public Party? Party { get; set; }
    public string? Description { get; set; }
    public int UserId { get; set; }
    public int? ShiftId { get; set; }
}

public class PartyTransaction
{
    public long Id { get; set; }
    public DateTime Date { get; set; }
    public int PartyId { get; set; }
    public Party? Party { get; set; }
    public PartyTxnType Type { get; set; }
    /// <summary>Customers: increases receivable. Suppliers: decreases payable.</summary>
    public decimal Debit { get; set; }
    /// <summary>Customers: decreases receivable. Suppliers: increases payable.</summary>
    public decimal Credit { get; set; }
    public int? RefId { get; set; }
    public string? RefNo { get; set; }
    public string? Description { get; set; }
    public int UserId { get; set; }
}

public class ExpenseCategory
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public class Expense
{
    public int Id { get; set; }
    public string ExpenseNo { get; set; } = "";
    public DateTime Date { get; set; }
    public int CategoryId { get; set; }
    public ExpenseCategory? Category { get; set; }
    public int AccountId { get; set; }
    public PaymentAccount? Account { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int? ShiftId { get; set; }
}

public class Shift
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public DateTime OpenedAt { get; set; }
    public decimal OpeningCash { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int? ClosedByUserId { get; set; }
    public decimal ExpectedCash { get; set; }
    public decimal CountedCash { get; set; }
    public decimal Difference { get; set; }
    public string? Notes { get; set; }
    public ShiftStatus Status { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public DateTime Date { get; set; }
    public int? UserId { get; set; }
    public string Action { get; set; } = "";
    public string? Details { get; set; }
}

/// <summary>History of an item's unit changes, so old invoices can still be returned in their own unit.</summary>
public class ItemUnitChange
{
    public int Id { get; set; }
    public int ItemId { get; set; }
    public DateTime Date { get; set; }
    public string FromUnit { get; set; } = "";
    public string ToUnit { get; set; } = "";
    /// <summary>How many new units one old unit equals (1 box = 12 pcs → 12).</summary>
    public decimal Factor { get; set; } = 1;
    public decimal StockBefore { get; set; }
    public decimal StockAfter { get; set; }
    public int UserId { get; set; }
}

public class Setting
{
    public string Key { get; set; } = "";
    public string? Value { get; set; }
}

public class DocumentSequence
{
    public string Prefix { get; set; } = "";
    public int NextNumber { get; set; } = 1;
}

/// <summary>Standard reasons offered when goods go back to a supplier.</summary>
public static class PurchaseReturnReasons
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "Damaged / defective",
        "Wrong item sent",
        "Extra quantity / not ordered",
        "Expired or old stock",
        "Warranty claim",
        "Price difference",
        "Slow-moving stock sent back",
        "Other",
    };
}
