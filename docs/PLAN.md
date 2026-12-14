# Offline POS & ERP — Design Plan

A fully offline, single-PC point-of-sale and back-office system for a retail shop:
POS with barcode scanning, inventory, purchases, customers/suppliers credit,
expenses, cash & bank, shifts (day open/close) and accurate reports.

Target hardware: Intel Core i3 5th gen laptop, 4–8 GB RAM, Windows 10/11, no internet.

---

## 1. Technology

| Concern | Choice | Reason |
|---|---|---|
| Runtime | .NET 8 (LTS), published **self-contained** win-x64 | Nothing to install on the shop PC |
| UI | WPF + MVVM (`CommunityToolkit.Mvvm`) | Native, fast on old CPUs, keyboard-friendly |
| Theme | Custom hand-written theme (no 3rd-party UI kit) | Unique look, small footprint, fast startup |
| Icons | Segoe MDL2 / Fluent icon fonts (built into Windows) | Zero image assets |
| Database | SQLite (single file) via EF Core 8, WAL journal | Zero setup, fully offline, crash safe |
| Money | `decimal` everywhere, stored as exact TEXT; all math in C# | No floating-point rounding errors |
| Excel export | ClosedXML | Every report exports to .xlsx |
| Printing | WPF `FlowDocument` to any Windows printer | Works with any 58/80 mm thermal printer driver and A4 printers |
| Barcodes | Built-in Code 128 encoder | Prints labels on any printer; no dependencies |
| Tests | xUnit, run against a real SQLite database | Stock, money and reports are verified automatically |

## 2. Solution layout

```
OfflinePos.sln
├── src/OfflinePos.Core      Domain entities, EF Core DbContext + migrations, business services,
│                            reports, Code128, backup. Pure .NET 8, no UI → fully unit-tested.
├── src/OfflinePos.App       WPF desktop app (views, view-models, printing, theme).
└── tests/OfflinePos.Tests   Integration tests over a real SQLite file.
```

## 3. Accounting & stock model (the "zero error" core)

Three append-only ledgers. Every business document writes to them **inside one
database transaction**: either everything is saved or nothing is.

1. **Stock ledger** (`StockMovements`): every in/out of every item with quantity **and value**.
   - Item keeps `StockQty` and `StockValue` (cached totals updated in the same transaction).
   - Average cost = `StockValue / StockQty` (moving weighted average).
   - Removing the full remaining quantity removes the full remaining value, so there is
     no rounding drift.
   - **Negative stock is not allowed.** You cannot sell what is not in stock.
2. **Money ledger** (`MoneyTransactions`): every rupee in/out of each payment account
   (Cash, Bank, wallets). Opening and closing balance for any date = sum of entries.
3. **Party ledger** (`PartyTransactions`): customers' receivables and suppliers' payables.

Documents are **immutable**. Mistakes are corrected with a return or an adjustment, never by editing
or deleting history. The only exception is deleting an expense entered the same day (Admin, audit-logged).
An **Integrity Check** tool rebuilds every cached balance from the ledgers and reports any difference.

### Cost of goods & profit
- Each sale line stores the item's average cost at the moment of sale (`UnitCost`, `CostTotal`),
  so profit per invoice, item and category is exact and never changes later.
- Sale returns put stock back at the original line cost.
- Purchase discounts and freight/other charges are spread over the purchase lines as
  **landed cost**, so the cost of goods includes them.
- Purchase returns remove stock at average cost; any difference against the supplier
  credit is shown in P&L as *Purchase return difference*.
- Stock adjustments (damage, loss, count correction) are valued at average cost and shown in P&L.

### Profit & Loss
```
Gross sales − Sales returns                = Net sales
− Cost of goods sold (net of returns)      = Gross profit
+ Other income
± Purchase return difference
± Stock adjustments (loss/gain)
± Cash short/excess (from shift closing)
− Expenses (by category)                   = Net profit
```

## 4. Pricing & discount rules

- Each item has a **Sale Price** and a **Max Discount**: *None*, *Fixed amount per unit* or *Percent*.
- The minimum price = Sale Price − Max Discount. The POS blocks any line discount or bill discount
  that would sell an item below its minimum price.
- Bill discount is spread across lines in proportion to each line's remaining allowed discount,
  so no line can go below its minimum and item-level profit stays exact.
- Only **Admin** can override the limit; each override needs confirmation and is audit-logged.
- Units: each item has a unit (Pcs, Kg, Litre, Box, Meter…). A unit marked *decimal* allows
  fractional quantities (e.g. 1.250 kg); others accept whole numbers only.

## 5. Modules & screens

| Screen | Contents |
|---|---|
| Login | Username/password (PBKDF2 hashed), forced password change for default admin |
| Dashboard | Today's sales, profit, cash in hand, receivables, payables, low-stock list, 7-day sales chart |
| **POS** | Scan barcode / type code / search by name; keyboard shortcuts; cart with qty & discount; customer; split payment (cash/bank/wallet/credit); change calculation; hold & recall bills; print receipt |
| Sales history | Search invoices, view, reprint, **return** (partial/full) |
| Items | List, search, filter by category, low-stock highlight; add/edit item with opening stock; **print barcode labels** |
| Categories & Units | Manage lists |
| Purchases | New purchase (scan to add), discount/freight, pay now or on credit, update sale prices; history; purchase return |
| Stock adjustment | Damage/loss/count correction with reason |
| Customers / Suppliers | Balances, ledger statement, receive payment / pay supplier, credit limit |
| Expenses | Categories, entries |
| Cash & Bank | Accounts, transfers, owner deposit/withdrawal, other income, account book |
| Shift | Open with counted cash; close with counted cash → short/excess posted |
| Reports | All reports listed below, each with date filter, print, Excel export |
| Users | Admin, Manager, Cashier roles |
| Settings | Shop info, receipt footer, printers, label size, backup folder, backup/restore, integrity check |

### Roles
| Action | Cashier | Manager | Admin |
|---|:-:|:-:|:-:|
| POS, own shift, receive customer payment | ✔ | ✔ | ✔ |
| Sales history & reprint | ✔ | ✔ | ✔ |
| Sale returns | | ✔ | ✔ |
| Items, purchases, stock, expenses, suppliers, cash & bank | | ✔ | ✔ |
| Reports | | ✔ | ✔ |
| Users, settings, restore, discount override | | | ✔ |

## 6. Reports

All reports use the same engine: date range, on-screen grid with totals, print (A4), export to Excel.

1. **Daily Report (Day Book)**: cash/bank opening → every in/out by type → closing; sales by payment
   type; returns; receipts; payments; purchases; expenses; gross & net profit; stock value opening/closing.
2. **Profit & Loss** for any period.
3. **Sales Register**: every invoice with discount, cost, profit, payment split.
4. **Item-wise Sales & Profit**: qty sold, returned, net sales, cost, profit, margin %.
5. **Category-wise Sales & Profit**.
6. **Stock Summary**: per item opening qty/value, in, out, closing qty/value for any period.
7. **Current Stock & Valuation**: qty, avg cost, stock value, sale value, potential profit.
8. **Low Stock / Reorder**: items at or below reorder level, with suggested order quantity.
9. **Item Stock Ledger**: every movement of one item with running balance.
10. **Dead Stock**: items in stock with no sales in N days.
11. **Purchase Register**.
12. **Expense Report** (by category and detail).
13. **Cash / Bank Book**: running balance with opening and closing.
14. **Customer Receivables** and **Supplier Payables** summaries.
15. **Party Ledger / Statement**.
16. **Shift Report**: per shift opening, sales, cash in/out, expected vs counted.
17. **Cashier Performance**: sales by user.

Low-stock warnings appear in three places: dashboard widget, red highlight in item lists, and a
warning in the POS when an item sold falls to its reorder level.

## 7. Performance on a Core i3 5th gen
- SQLite with WAL, indexes on barcode, code, dates and foreign keys.
- POS keeps an in-memory item index (barcode/code dictionary + name search), so scans resolve instantly.
- UI virtualization on all grids; no blur effects or animations on hot paths.
- ReadyToRun publish for faster startup.
- Reports aggregate in memory over date-filtered rows (exact decimals).

## 8. Data safety
- Database in `%LOCALAPPDATA%\OfflinePOS\pos.db`.
- Automatic backup at first start of each day and on exit (keeps the last 30) using SQLite's online
  backup API; optional second backup folder (e.g. USB drive).
- Manual backup / restore from Settings (restore takes a safety backup first).
- Single-instance guard so two copies can't write at the same time.
- EF Core migrations applied automatically on startup for future upgrades.

## 9. Verification
Automated tests cover: purchase → average cost, sales with discounts and caps, bill-discount
allocation, stock never negative, partial/full returns with exact value reversal, purchase returns,
adjustments, party balances, cash book opening/closing, P&L consistency, daily report consistency,
and that the integrity check finds no drift after mixed workloads.
