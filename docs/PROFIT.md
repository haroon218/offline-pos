# How cost and profit are worked out

## Cost of each item: moving average

Every item keeps its stock quantity and its stock value (at cost). The cost per unit is value ÷ quantity.

- **Opening stock:** 100 ltr oil entered at 980 → value 98,000, cost 980 per ltr.
- **Purchase:** 92.5 ltr in stock (worth 90,650). You buy 107.5 ltr at 1,010 = 108,575. Bill discount and freight are shared across the lines.
  New cost = (90,650 + 108,575) ÷ 200 = **996.125 per ltr**.
- **Sale:** the cost at that moment is saved on the invoice line. 10 ltr sold → cost 9,961.25. Later purchases never change the profit of an old sale.

## Different units

Each item has one unit (pcs, box, ltr, m, kg …). Price, cost and stock are all per that unit.

- Loose items can be sold in decimals: 7.5 ltr × 1,130 = 8,475 sale, 7.5 × 980 = 7,350 cost, profit 1,125.
- Pieces, boxes and dozens must be whole numbers.
- **Changing the unit** (e.g. box → pcs, 1 box = 100 pcs):
  - 8 box @ 1,800 becomes 800 pcs @ 18. The stock value stays the same (14,400), so profit is not affected.
  - Old invoices keep "box". Returning 1 box from an old invoice puts 100 pcs back at the old cost (1,800).
  - Reports show all quantities in the current unit: 2 box + 150 pcs sold = 350 pcs.
- **Buying in boxes, selling in pieces:** enter the purchase in the selling unit.
  For example, 5 boxes of 12 filters at 7,200 a box = 60 pcs at 600 each.

## The profit & loss statement

| Line | Where it comes from |
|---|---|
| Sales | Invoice totals after line and bill discounts |
| − Sales returns | Amount refunded or credited back |
| **Net sales** | |
| − Cost of goods sold | Cost saved on each sold line, less the cost of returned goods (they go back into stock) |
| **Gross profit** | |
| + Other income | Money in that is not a sale (e.g. scrap) |
| ± Purchase return difference | Price the supplier credits for returned goods − their cost in our books |
| − Stock adjustments | Damaged, lost or counted-short stock at cost (count-excess adds) |
| ± Cash short / excess | Difference found when the shift is closed |
| − Expenses | By category (rent, electricity, tea …) |
| **Net profit** | |

**Not profit:**
- Owner deposits and withdrawals.
- Opening balances and opening stock.
- Money received from customers or paid to suppliers. These only settle balances; the sale or purchase was already counted.

## The proof used in the tests

Net worth = cash + bank + stock at cost + what customers owe − what we owe suppliers.

For any period: **net worth at the end = net worth at the start + net profit + owner deposits − owner withdrawals**.

The test `ProfitAndLossTests` works through a full trading day by hand and checks this to the paisa. The day includes litres, metres, kg, pieces, a box→pcs unit change, returns, damage, a purchase return, other income, expenses, owner drawings and a short drawer.
It also checks that the P&L, the daily report, the item-wise and category-wise reports, the stock reports and the integrity check all show the same figures.
