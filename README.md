# CH Aslam Autos POS

A fully offline point-of-sale and back-office system for a tractor and auto parts shop (it works for any retail shop), built as a Windows desktop application.
It covers selling, stock, purchases, customers and suppliers, expenses, cash and bank accounts, shifts and day closing,
and 22 reports. Everything is stored in one local SQLite database file. No internet or server is needed.

The design and accounting rules are described in [docs/PLAN.md](docs/PLAN.md).

## Features

- **Point of sale.** Barcode scanning (type `3*code` to sell 3), live search by name, code or barcode, keyboard shortcuts for every action,
  hold and recall bills, split cash and card payment, credit sales to customers within a credit limit, thermal receipts with the invoice barcode.
- **Discount control.** Each item has a maximum discount (fixed amount or percent). The cashier cannot sell below the
  item's minimum price, and a bill discount is spread so that no line goes under its minimum. Only an Admin can override, and every override is logged.
- **Items.** Categories, units (pieces, kg, metre, litre and others, with or without decimals), codes, barcodes
  (scan the existing one or generate an in-store EAN-13), sale price, cost, reorder level and barcode label printing.
- **Exact stock.** Every change is a stock movement (sale, return, purchase, purchase return, adjustment). Stock can never go negative.
  Cost uses the moving weighted average, and purchase discount and freight are included in the landed cost.
- **Profit.** The cost is recorded on every sale line, so profit per item, category, invoice and day is exact. See [docs/PROFIT.md](docs/PROFIT.md) for how cost and profit are worked out across units.
- **Low-stock warnings.** These show on the dashboard, in the item list, in the POS after a sale, and in the Low Stock / Reorder report with suggested order quantities.
- **Money.** Cash drawer and bank or wallet accounts, other income, and expenses by category.
  (Transfers between accounts and owner deposits / withdrawals are built in but their buttons are hidden for now;
  uncomment them in `AccountsView.xaml` to bring them back.)
- **Customers and suppliers.** Running balances, receive and pay, opening balances, statements.
- **Shifts.** The cashier opens a shift with counted cash and closes it with counted cash. Expected cash, any short or excess amount, and a full breakdown are shown.
  A shift belongs to the user who opened it; see "Shifts and users" below.
- **Reports.** These include the daily report (opening and closing cash and bank, sales, profit, stock opening and closing, expenses), profit and loss,
  sales register, item-wise and category-wise sales and profit, stock summary (opening, in, out, closing), current stock valuation,
  low stock, item ledger, dead stock, purchases, returns, adjustments, expenses, cash and bank book, receivables, payables, party ledger,
  shifts, sales by user, and the audit log. Every report can be printed (A4) or exported to Excel.
- **Invoices.** Thermal receipt (58 or 80 mm) or a full A4 invoice with letterhead, bill-to, amount in words and signature lines
  (Settings → Print sales on). Both show the shop phone, address and optional NTN from Settings. The receipt can carry a barcode, a QR code, both or neither.
- **Bulk import from Excel.** Items & Stock → Import from Excel. Download the template, fill items (only name and sale price are required),
  customers and suppliers with opening balances, then choose the file. Every row is checked and shown first; nothing is saved until you click Import.
  Importing again updates names and prices but never changes stock. Ready-made template: [docs/import](docs/import).
- **Dashboard.** Today's sales against yesterday, a 7 or 30 day sales and profit chart, sales by category, best sellers and low stock.
- **Receipts and returns.** The receipt prints the shop logo, the invoice details and the invoice barcode.
  When a customer comes back, scan the receipt in the POS or in Sales & Returns: the full order opens, and you pick which items and how many to return
  (or press "Return all"). Scanning an item in Sales & Returns lists every invoice that contains it.
- **Unit change.** When an item's unit changes (for example box to pieces), the program asks "1 box = how many pcs?" and converts the stock, the cost and the history.
  Returns against older invoices are converted automatically.
- **Logo and branding.** Built-in tractor logo, or choose your own picture (Settings → Shop). Shop name and tagline appear on the login screen, sidebar and receipts.
- **Urdu (اردو).** Switch the language in Settings or with the button on the login screen. The screens, receipts and reports switch to Urdu with right-to-left layout.
- **Users and roles.** Admin, Manager and Cashier. Passwords are hashed with PBKDF2.
  A cashier can record expenses (tea, transport ...) paid from the cash drawer and sees only their own; only a manager or admin
  adds expense categories or pays an expense from a bank or wallet account.
- **Data safety.** Automatic daily backups, plus a backup at every shift close and when the program exits. Backups can also be copied to a USB drive,
  restored with one click, and checked with a data check that rebuilds cached balances from the ledgers.

## Screenshots

| | |
|---|---|
| ![Login](docs/screenshots/01-login.png) | ![Dashboard](docs/screenshots/02-dashboard.png) |
| ![Point of sale](docs/screenshots/03-point-of-sale.png) | ![A4 invoice](docs/screenshots/06-invoice-A4.png) |
| ![Import from Excel](docs/screenshots/09-import-from-excel.png) | ![Printed profit and loss](docs/screenshots/16-profit-and-loss-printed.png) |

More in [docs/screenshots](docs/screenshots).

## Invoices, receipts and PDF

- **Every document number opens its document.** In reports, customer/supplier statements, the cash and bank book, Sales, Purchases and Expenses, the numbers (INV-, SR-, PUR-, PR-, RCV-, PAY-, EXP-, DEP-, WDL-, INC-, TRF-) are links. Click one, or double-click the row.
- **Payment receipts.** Receiving money from a customer (or paying a supplier) opens a slip showing the amount, how it was paid (cash / bank / wallet) with the slip or ref no., and the balance before and after. Print it or save it as PDF to send on WhatsApp. It can be reprinted any time from the statement.
- **Return slips** after every sale return (amount refunded and how), and **purchase / purchase return** slips from the purchase screen.
- **Thermal and A4.** Every invoice and slip previews on the receipt roll or on A4. 80 mm paper prints in the 72 mm a thermal printer can reach (58 mm paper prints in 48 mm), centred to the driver's printable area so nothing is cut off.
- **Save PDF** from every preview and every report (Reports page and report windows), alongside Excel export.

## Card, bank and wallet payments

The payment window has four choices: **Cash**, **Online / Bank**, **Cash + Online** and **Credit** (on the customer's account). The POS also has quick **Cash**, **Online** and **Credit** buttons above *Take payment*.

Add each card machine, bank account or wallet (JazzCash, Easypaisa) in **Cash & Bank → New account**. They appear as buttons under *Online / Bank*; the last one used is picked for the next sale. Type the machine's **slip / ref no.** or the transaction ID in the optional box. It is printed on the receipt and invoice, shown in that account's book, and you can type it in the Sales search to find the invoice. Card numbers are refused and never stored.

## Returning goods to a supplier

**Purchases → Return to supplier.** Type the purchase number from the bill to return against it (the price you paid is used and the quantity is checked), or choose the supplier and add the items when there is no bill. Choose a **reason** (damaged, wrong item, extra quantity, expired, warranty, price difference, slow-moving or your own words) and how the supplier settles it:

- **Deduct from balance**: you owe the supplier less (or the supplier owes you, if you had already paid).
- **Money received now**: cash or bank, the full amount or part of it; the rest comes off the balance.

Stock goes down at its average cost. The reason is printed on the return slip and shown in the Purchases list and the *Purchase Returns* report.

## Shifts and users

There is one cash drawer, so only one shift is open at a time, and it belongs to the user who opened it.

- Only that user can sell on it. Another user who signs in sees "Shift of ... is open" in the sidebar and on the POS.
- To start selling, the next user goes to **Shift / Day Close**, counts the cash in the drawer and presses **Take over shift**.
  The previous shift is closed with that count, and any short or excess is recorded on it. A new shift then opens in the new user's name with the same cash.
- A manager or administrator can also close somebody else's shift.
- **Opening cash.** The very first count of the drawer is recorded as the shop's opening cash, not as profit.
  Later, when the drawer does not match the books at opening, the program asks why: money the owner put in or took out
  (not profit) or a real short/excess (shows in profit and loss).
- Cashiers see only their own shifts, sales and returns. Managers and administrators can see everybody's, and can filter the Sales & Returns page by user.
- In **Reports**, the Sales Register, Item-wise and Category-wise Sales, Sales Returns and Shift Report have a user filter.
  Sales by User compares all users side by side.

## Adding stock

Stock follows the usual inventory rules (IAS 2): goods are carried at cost, and only real gains and losses reach profit and loss.

- **New goods from a supplier or the market:** Purchases → New purchase. This sets the cost and the supplier balance.
- **Opening stock:** goods already in the shop when you start. Enter them with the Excel import, the item form, or
  Stock Adjustments. Stock added or corrected for an item **before its first purchase or sale** is recorded automatically
  as that item's opening stock, at the cost you enter: it adds to the stock value and is not profit.
- **After an item has been bought or sold**, adjustments are real gains or losses (found, count difference, damage,
  loss, expiry, internal use) and show in Profit & Loss. New goods must then come through Purchases.
- Saved entries are never edited. A mistake is corrected with a new, opposite adjustment, so the history stays complete.
  Adjustments made with older versions before an item's first purchase or sale are classified as opening stock on start.

## Item location (shelf, row, cabin)

Every item can have a place in the shop: **Shelf** (A, B, Oil rack ...), **Row** (1, 2, 3 ...) and **Cabin / box** (12 ...).
Each part is optional and at most 20 letters.

- **Set up the shelves first (once):** *Items & Stock → Shelves → Set up shelves*. Type the shelf names — `A-H`
  makes A to H, `1-10` makes 1 to 10, or a list like `A, B, Oil rack, Counter` — and how many rows each shelf has
  and how many cabins each row has (e.g. 5 rows × 10 cabins). These fill the drop-downs. *Edit shelf* renames a
  shelf (its items move with it) or changes its rows and cabins; untick *Active* to hide it from the drop-downs.
- **Set it** in the item form (section *Location in shop*: pick a shelf, then its rows and cabins appear; a new place
  can still be typed), or in the
  Excel import columns *Shelf*, *Row* and *Cabin*. An empty cell keeps the old place when an item is updated.
- **The cashier sees it** as a yellow pin badge — `Shelf A │ Row 3 │ Cabin 12` — in the POS search list, on every
  bill line, in the item picker and on purchase lines (where to put new goods).
- **Items & Stock → Shelves** lists every shelf with its item, low-stock and out-of-stock counts, and the items on it
  in row and cabin order. Items without a place are grouped under *Not placed*. From there print a **count sheet** or
  barcode labels for that shelf.
- **When goods arrive (Purchases → New purchase):** every line shows the item's place, or *Not placed*. Click it to
  give or change the place; the line is marked *new place* and the place is saved to the item together with the
  purchase (and written to the audit log). After saving, print the **put-away list**: the goods of that purchase
  shelf by shelf in row and cabin order, with the quantity received and a *Done* column to tick. It can be printed
  again from the purchase (Purchases → open a purchase → Put-away list). A new item created during a purchase gets
  its place in the item form.
- **Reports:** *Shelf Count Sheet* (one section per shelf, an empty *Counted* column for stock taking), and a
  *Location* column in *Current Stock* and *Low Stock / Reorder*. The items list can be filtered and searched by shelf.

## Tables and reports

- In every table the headings of amount and quantity columns are right-aligned, exactly above their numbers, and no heading is cut off.
- Report columns are as wide as their contents. When a report has more columns than fit, the table scrolls sideways:
  use the scrollbar at the bottom of the table, or hold **Shift** and turn the mouse wheel. Long text shows in full when you point at it.
- A long table scrolls inside itself with its heading row always visible.
- Printed reports and PDFs: wide reports print landscape. Amounts, quantities and dates never break onto two lines; text columns share the rest of the page.

## Small and large screens

Pages fit the screen by themselves: on small laptops (for example 1366 × 768 at 125 %) the menu shows icons only and pages zoom out a little; on big monitors they zoom in a little. If text looks too small or too big, choose a fixed size in **Settings → Screen size**.

**Tables adjust themselves and can be adjusted:**
- Each column grows to fit what it holds, so names, places and amounts are not cut off. Long item names wrap onto a second line.
- On a small screen the less important columns (for example reorder level, average cost, minimum price, address, user) step aside so the table fits without sideways scrolling.
- **Right-click any column heading** to show or hide columns, *Fit columns to their contents*, or *Reset columns*.
  Drag a heading's edge to make a column wider. These choices are remembered on this computer.
- Text that is still cut off with "…" shows in full when you hold the mouse over it.

## Receipt printer

Receipts are printed exactly as long as the slip, with almost no blank paper above or below.
After each receipt the program sends the paper-cut command, so printers with a cutter cut the slip off.
If your printer driver already cuts (or cuts twice), turn off **Settings → Cut the paper after each receipt**.
In the printer's own Windows settings, choose the roll paper size (for example 80 mm × receipt or 72 mm × 3276 mm), not A4 or Letter.

## Cash drawer

1. Plug the drawer's cable (RJ11/RJ12) into the **DK / Cash Drawer** port on the back of the receipt printer.
2. In **Settings → Printers**, choose the receipt printer, tick **Open the cash drawer for cash sales, refunds and payments**, then press **Test drawer**.
3. If the printer driver has its own "open drawer" option, turn it off, so the drawer doesn't open twice.

The drawer opens by itself for cash sales (and whenever change is given), cash refunds and cash payments to or from customers and suppliers. Card, bank and credit sales do not open it. Admin and manager see an **Open drawer** button on the POS. It asks for a reason, and every opening is recorded in the **Audit log** report. Cashiers cannot open the drawer without a sale.

## Requirements

- Windows 10 or 11, 64-bit. A Core i3 with 4 GB RAM is enough.
- Any Windows printer driver for the receipt printer (58 mm or 80 mm thermal) and the label printer. Any printer can print labels on A4 sticker sheets.
- A USB barcode scanner in keyboard mode, set to send Enter after each scan (the factory default on most scanners).

## Build and install

Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on any computer, then run:

```bash
dotnet publish src/OfflinePos.App -c Release -o publish
```

Copy the `publish` folder to the shop computer and run `OfflinePOS.exe`. The output is self-contained, so the shop
computer does not need .NET installed. Create a desktop shortcut to `OfflinePOS.exe`.

The database is created on first run at `%LOCALAPPDATA%\OfflinePOS\pos.db`. Backups go to `%LOCALAPPDATA%\OfflinePOS\Backups`,
or to a folder you choose in Settings. Error logs are in `%LOCALAPPDATA%\OfflinePOS\Logs`.

## First run

1. Sign in as **admin** with the initial password (`Database.DefaultAdminPassword` in the code; it is not shown on screen). You will be asked to set a new password.
2. **Settings.** Enter the shop name, address, phone, currency and receipt footer. Choose the receipt and label printers, then print a test receipt.
   Set an extra backup folder on a USB drive or second disk.
3. **Items & Stock → Categories and Units.** Add your categories and any extra units.
4. **Items & Stock → Import from Excel** to load the whole stock list at once from the template, or **New item** to enter each item with its sale price, cost, maximum discount, reorder level and opening stock.
   Print barcode labels for items that have no barcode.
5. **Customers / Suppliers.** Add credit customers and suppliers with their old balances (or include them in the import file).
6. **Cash & Bank.** Add your bank account or card machine.
7. **Users.** Create a login for each cashier.
8. **Shift.** Count the cash in the drawer, open a shift, and start selling.

## Keyboard shortcuts (POS)

The screen shows buttons only; these keys do the same things for fast cashiers.

| Key | Action |
|-----|--------|
| F2 | Change quantity of the selected line |
| F3 | Browse items |
| F4 | Discount on the selected line (up to the item's limit) |
| F5 | Bill discount |
| F6 | Choose customer |
| F7 | Hold bill |
| F8 | Recall held bill |
| F9 | Clear bill |
| F12 | Pay |
| + / − | Increase / decrease the selected line's quantity |
| Del | Remove the selected line |

## Development

```bash
dotnet build OfflinePos.sln
```

```bash
dotnet test tests/OfflinePos.Tests
```

- `src/OfflinePos.Core`: domain, EF Core and SQLite data access, ledger services, report engine and Excel export. It has no UI dependencies.
- `src/OfflinePos.App`: the WPF desktop app (MVVM with CommunityToolkit.Mvvm).
- `tests/OfflinePos.Tests`: tests against a real SQLite database for stock, costing, discounts, payments, returns, shifts,
  reconciliation of every report against the ledgers, and backup and restore.

To add a database migration after changing the model:

```bash
dotnet tool restore
```

```bash
dotnet ef migrations add <Name> --project src/OfflinePos.Core --output-dir Data/Migrations
```

Migrations are applied automatically when the program starts.
