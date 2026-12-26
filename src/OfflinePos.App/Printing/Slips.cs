using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using OfflinePos.App.Infrastructure;
using OfflinePos.Core.Common;
using OfflinePos.Core.Data;
using OfflinePos.Core.Domain;
using OfflinePos.Core.Services;

namespace OfflinePos.App.Printing;

public sealed record SlipLine(string Name, string Qty, string Rate, string Amount, string? Sub = null);

public sealed record SlipTotal(string Label, string Value, bool Strong = false);

/// <summary>
/// Everything printed on a slip that is not a sale invoice: payment receipts and vouchers, return slips,
/// purchases. One model, printed the same way on 80/58 mm thermal paper and on A4.
/// </summary>
public sealed class SlipModel
{
    public string Title { get; init; } = "";
    public string Number { get; init; } = "";
    public DateTime Date { get; init; }
    /// <summary>Who the slip is for: "Received from", "Paid to", "Customer", "Supplier".</summary>
    public string? PartyLabel { get; init; }
    public string? PartyName { get; init; }
    public string? PartyPhone { get; init; }
    /// <summary>Label / value pairs shown under the heading (date, by, method, against invoice …).</summary>
    public List<(string Label, string Value)> Info { get; } = new();
    public List<SlipLine> Lines { get; } = new();
    public List<SlipTotal> Totals { get; } = new();
    /// <summary>The headline amount (payment slips): printed large.</summary>
    public string? AmountLabel { get; init; }
    public decimal? Amount { get; init; }
    public string? Note { get; init; }
    public string LeftSignature { get; init; } = "Received by";
    public string RightSignature { get; init; } = "Authorised signature";
}

public static class SlipModels
{
    private static string L(string en) => Loc.T(en);

    /// <summary>"Cash", or the account's own name ("Meezan card machine", "JazzCash").</summary>
    private static string Method(string account, AccountType type) =>
        type == AccountType.Cash || string.IsNullOrWhiteSpace(account) ? L(type == AccountType.Cash ? "Cash" : type == AccountType.Bank ? "Bank / card" : "Wallet") : account;

    public static SlipModel FromVoucher(Voucher v)
    {
        bool party = v.PartyName != null;
        var m = new SlipModel
        {
            Title = L(v.Title), Number = v.Number, Date = v.Date,
            PartyLabel = party ? (v.MoneyIn ? L("Received from") : L("Paid to")) : null,
            PartyName = v.PartyName, PartyPhone = v.PartyPhone,
            AmountLabel = v.MoneyIn ? L("AMOUNT RECEIVED") : L("AMOUNT PAID"), Amount = v.Amount,
            Note = v.Note,
            LeftSignature = v.MoneyIn ? L("Paid by") : L("Received by"),
        };
        m.Info.Add((L("Date"), v.Date.ToString("dd MMM yyyy, hh:mm tt")));
        if (v.ToAccountName != null)
        {
            m.Info.Add((L("From"), v.AccountName));
            m.Info.Add((L("To"), v.ToAccountName));
        }
        else m.Info.Add((L("Payment method"), Method(v.AccountName, v.AccountType)));
        if (v.Category != null) m.Info.Add((L("Category"), v.Category));
        if (v.UserName != null) m.Info.Add((L("By"), v.UserName));
        if (v.BalanceBefore != null && v.BalanceAfter != null)
        {
            bool cust = v.PartyType == PartyType.Customer;
            m.Totals.Add(new SlipTotal(L("Previous balance"), v.BalanceBefore.Value.ToString("N2")));
            m.Totals.Add(new SlipTotal(v.MoneyIn ? L("Received now") : L("Paid now"), "−" + v.Amount.ToString("N2")));
            m.Totals.Add(new SlipTotal(cust ? L("Balance still owed") : L("Balance still payable"), v.BalanceAfter.Value.ToString("N2"), true));
        }
        return m;
    }

    public static SlipModel FromSaleReturn(SaleReturn r)
    {
        var m = new SlipModel
        {
            Title = L("RETURN RECEIPT"), Number = r.ReturnNo, Date = r.Date,
            PartyLabel = r.Customer != null ? L("Customer") : null, PartyName = r.Customer?.Name, PartyPhone = r.Customer?.Phone,
            AmountLabel = r.RefundAmount > 0 ? L("AMOUNT REFUNDED") : L("ADJUSTED IN ACCOUNT"),
            Amount = r.RefundAmount > 0 ? r.RefundAmount : r.CreditAmount,
            Note = r.Reason, LeftSignature = L("Customer signature")
        };
        m.Info.Add((L("Date"), r.Date.ToString("dd MMM yyyy, hh:mm tt")));
        m.Info.Add((L("Against invoice"), r.Sale?.InvoiceNo ?? L("No invoice")));
        if (r.User != null) m.Info.Add((L("By"), r.User.FullName));
        foreach (var l in r.Lines)
            m.Lines.Add(new SlipLine(l.ItemName, $"{Ui.Qty(l.Qty)} {l.Item?.Unit?.Symbol}".Trim(),
                l.Qty == 0 ? "" : (l.LineTotal / l.Qty).ToString("N2"), l.LineTotal.ToString("N2")));
        if (r.ServiceCharge > 0) m.Totals.Add(new SlipTotal(L("Service charges"), r.ServiceCharge.ToString("N2")));
        m.Totals.Add(new SlipTotal(L("Return total"), r.Total.ToString("N2"), true));
        if (r.RefundAmount > 0)
            m.Totals.Add(new SlipTotal($"{L("Refunded")} · {(r.RefundAccount == null ? "" : Method(r.RefundAccount.Name, r.RefundAccount.Type))}", r.RefundAmount.ToString("N2")));
        if (r.CreditAmount > 0)
            m.Totals.Add(new SlipTotal(L("Deducted from customer balance"), r.CreditAmount.ToString("N2")));
        return m;
    }

    public static SlipModel FromPurchase(Purchase p)
    {
        var m = new SlipModel
        {
            Title = L("PURCHASE"), Number = p.PurchaseNo, Date = p.Date,
            PartyLabel = L("Supplier"), PartyName = p.Supplier?.Name ?? L("Cash purchase"), PartyPhone = p.Supplier?.Phone,
            Note = p.Notes, LeftSignature = L("Received by")
        };
        m.Info.Add((L("Date"), p.Date.ToString("dd MMM yyyy, hh:mm tt")));
        if (!string.IsNullOrWhiteSpace(p.SupplierInvoiceNo)) m.Info.Add((L("Supplier bill no."), p.SupplierInvoiceNo!));
        if (p.User != null) m.Info.Add((L("By"), p.User.FullName));
        foreach (var l in p.Lines)
            m.Lines.Add(new SlipLine(l.ItemName, $"{Ui.Qty(l.Qty)} {l.UnitSymbol}".Trim(), l.UnitCost.ToString("N2"), l.LineTotal.ToString("N2"),
                l.ReturnedQty > 0 ? $"{L("Returned")}: {Ui.Qty(l.ReturnedQty)} {l.UnitSymbol}" : null));
        m.Totals.Add(new SlipTotal(L("Sub-total"), p.SubTotal.ToString("N2")));
        if (p.Discount > 0) m.Totals.Add(new SlipTotal(L("Discount"), "−" + p.Discount.ToString("N2")));
        if (p.OtherCharges > 0) m.Totals.Add(new SlipTotal(L("Other charges"), p.OtherCharges.ToString("N2")));
        m.Totals.Add(new SlipTotal(L("TOTAL"), p.Total.ToString("N2"), true));
        if (p.PaidAmount > 0)
            m.Totals.Add(new SlipTotal($"{L("Paid")} · {(p.PaidAccount == null ? "" : Method(p.PaidAccount.Name, p.PaidAccount.Type))}", p.PaidAmount.ToString("N2")));
        if (p.CreditAmount > 0) m.Totals.Add(new SlipTotal(L("On supplier account (credit)"), p.CreditAmount.ToString("N2")));
        return m;
    }

    public static SlipModel FromPurchaseReturn(PurchaseReturn r)
    {
        var m = new SlipModel
        {
            Title = L("PURCHASE RETURN"), Number = r.ReturnNo, Date = r.Date,
            PartyLabel = L("Supplier"), PartyName = r.Supplier?.Name, PartyPhone = r.Supplier?.Phone,
            Note = r.Notes, LeftSignature = L("Supplier signature")
        };
        m.Info.Add((L("Date"), r.Date.ToString("dd MMM yyyy, hh:mm tt")));
        if (r.Purchase != null) m.Info.Add((L("Against purchase"), r.Purchase.PurchaseNo));
        else m.Info.Add((L("Against purchase"), L("No purchase bill")));
        if (!string.IsNullOrWhiteSpace(r.Reason)) m.Info.Add((L("Reason"), L(r.Reason)));
        if (r.User != null) m.Info.Add((L("By"), r.User.FullName));
        foreach (var l in r.Lines)
            m.Lines.Add(new SlipLine(l.ItemName, $"{Ui.Qty(l.Qty)} {l.Item?.Unit?.Symbol}".Trim(), l.UnitPrice.ToString("N2"), l.LineTotal.ToString("N2")));
        m.Totals.Add(new SlipTotal(L("Return total"), r.Total.ToString("N2"), true));
        if (r.RefundAmount > 0)
            m.Totals.Add(new SlipTotal($"{L("Refund received")} · {(r.RefundAccount == null ? "" : Method(r.RefundAccount.Name, r.RefundAccount.Type))}", r.RefundAmount.ToString("N2")));
        if (r.CreditAmount > 0) m.Totals.Add(new SlipTotal(L("Adjusted in supplier account"), r.CreditAmount.ToString("N2")));
        return m;
    }
}

public static partial class PrintService
{
    // =====================================================================
    // Slip on roll paper
    // =====================================================================
    public static FrameworkElement BuildSlip(SlipModel m, double width)
    {
        var s = AppHost.Session;
        var font = new FontFamily("Segoe UI");
        var panel = new StackPanel { Width = width, FlowDirection = Loc.IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        double small = width < 200 ? 9 : 10;
        TextBlock T(string text, double size, FontWeight? weight = null, TextAlignment align = TextAlignment.Left, Brush? fg = null) =>
            new() { Text = text, FontSize = size, FontFamily = font, FontWeight = weight ?? FontWeights.Normal, TextAlignment = align, TextWrapping = TextWrapping.Wrap, Foreground = fg ?? Brushes.Black };
        Grid Row(string left, string right, bool bold = false, double? size = null)
        {
            var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var w = bold ? FontWeights.Bold : FontWeights.Normal;
            g.Children.Add(T(left, size ?? small + 1, w));
            var r = T(right, size ?? small + 1, w, TextAlignment.Right);
            r.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(r, 1);
            g.Children.Add(r);
            return g;
        }
        UIElement Line(bool dashed = true) => new Rectangle
        {
            Height = 1, Margin = new Thickness(0, 5, 0, 5), SnapsToDevicePixels = true,
            Stroke = Brushes.Black, StrokeThickness = 1, StrokeDashArray = dashed ? new DoubleCollection { 3, 2 } : null
        };

        ThermalHeader(panel, width, T, small);
        panel.Children.Add(new Border
        {
            Background = Brushes.Black, Margin = new Thickness(0, 8, 0, 6), Padding = new Thickness(0, 3, 0, 3),
            Child = T(m.Title, small + 1, FontWeights.Bold, TextAlignment.Center, Brushes.White)
        });
        panel.Children.Add(Row(Loc.T("No.") + ": " + m.Number, m.Date.ToString("dd-MMM-yyyy"), true, small + 0.5));
        foreach (var (k, v) in m.Info.Where(i => i.Label != Loc.T("Date")))
            panel.Children.Add(Row(k + ": " + v, "", false, small));
        if (m.PartyName != null)
        {
            panel.Children.Add(Row($"{m.PartyLabel}: {m.PartyName}", "", true, small));
            if (!string.IsNullOrWhiteSpace(m.PartyPhone)) panel.Children.Add(Row(Loc.T("Phone") + ": " + m.PartyPhone, "", false, small));
        }
        panel.Children.Add(Line(false));

        if (m.Lines.Count > 0)
        {
            panel.Children.Add(Row(Loc.T("Item") + " / " + Loc.T("Qty") + " × " + Loc.T("Rate"), Loc.T("Amount"), true, small - 0.5));
            panel.Children.Add(Line());
            int n = 0;
            foreach (var l in m.Lines)
            {
                n++;
                panel.Children.Add(T($"{n}. {l.Name}", small + 1, FontWeights.SemiBold));
                panel.Children.Add(Row($"   {l.Qty} × {l.Rate}", l.Amount, false, small + 0.5));
                if (l.Sub != null) panel.Children.Add(T("   " + l.Sub, small));
            }
            panel.Children.Add(Line());
        }

        if (m.Amount != null)
        {
            var big = Row(m.AmountLabel ?? "", $"{s.Currency} {m.Amount.Value:N2}", true, width < 200 ? 13 : 15);
            foreach (var tb in big.Children.OfType<TextBlock>()) tb.Foreground = Brushes.White;
            panel.Children.Add(new Border { Background = Brushes.Black, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 4, 0, 4), Child = big });
            panel.Children.Add(T(AmountWords.Rupees(m.Amount.Value), small, FontWeights.SemiBold, TextAlignment.Center));
        }
        foreach (var t in m.Totals) panel.Children.Add(Row(t.Label, t.Value, t.Strong));
        if (!string.IsNullOrWhiteSpace(m.Note))
        {
            panel.Children.Add(Line());
            panel.Children.Add(T(Loc.T("Note") + ": " + m.Note, small));
        }
        panel.Children.Add(Line(false));
        panel.Children.Add(new Border { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Child = BarcodeVisual(m.Number, Math.Min(width * 0.9, 240), 30) });
        panel.Children.Add(T(m.Number, small, FontWeights.SemiBold, TextAlignment.Center));
        panel.Children.Add(new Rectangle { Height = 22 });
        var sig = new Grid();
        sig.ColumnDefinitions.Add(new ColumnDefinition());
        sig.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        sig.ColumnDefinitions.Add(new ColumnDefinition());
        Border Sign(string label, int col)
        {
            var b = new Border { BorderBrush = Brushes.Black, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 3, 0, 0), Child = T(label, small - 1, null, TextAlignment.Center) };
            Grid.SetColumn(b, col);
            return b;
        }
        sig.Children.Add(Sign(Loc.T(m.LeftSignature), 0));
        sig.Children.Add(Sign(Loc.T(m.RightSignature), 2));
        panel.Children.Add(sig);
        panel.Children.Add(new Rectangle { Height = 6 });
        var footer = s.Setting(SettingKeys.ReceiptFooter);
        if (!string.IsNullOrWhiteSpace(footer)) panel.Children.Add(T(footer, small, FontWeights.SemiBold, TextAlignment.Center));
        panel.Children.Add(T($"{Loc.T("Printed")} {DateTime.Now:dd-MMM-yyyy hh:mm tt}", small - 1.5, null, TextAlignment.Center));
        return panel;
    }

    /// <summary>Logo, shop name, tagline, address, phone and NTN centred at the top of a roll-paper slip.</summary>
    private static void ThermalHeader(StackPanel panel, double width, Func<string, double, FontWeight?, TextAlignment, Brush?, TextBlock> T, double small)
    {
        var s = AppHost.Session;
        var logo = Branding.ReceiptLogo();
        if (logo != null)
            panel.Children.Add(new Image { Source = logo, Width = Math.Min(70, width * 0.3), Height = Math.Min(70, width * 0.3), Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 4), HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(T(s.ShopName.ToUpperInvariant(), width < 200 ? 15 : 18, FontWeights.Black, TextAlignment.Center, null));
        if (!string.IsNullOrWhiteSpace(s.Tagline)) panel.Children.Add(T(s.Tagline, small + 0.5, FontWeights.SemiBold, TextAlignment.Center, null));
        var addr = s.Setting(SettingKeys.ShopAddress);
        if (!string.IsNullOrWhiteSpace(addr)) panel.Children.Add(T(addr, small, null, TextAlignment.Center, null));
        var phone = s.Setting(SettingKeys.ShopPhone);
        if (!string.IsNullOrWhiteSpace(phone)) panel.Children.Add(T(Loc.T("Phone") + ": " + phone, small + 1, FontWeights.SemiBold, TextAlignment.Center, null));
        var ntn = s.Setting(SettingKeys.ShopTaxNo);
        if (!string.IsNullOrWhiteSpace(ntn)) panel.Children.Add(T(Loc.T("NTN") + ": " + ntn, small, null, TextAlignment.Center, null));
    }

    // =====================================================================
    // Slip on A4
    // =====================================================================
    public static FlowDocument BuildSlipA4(SlipModel m, Size pageSize)
    {
        var s = AppHost.Session;
        bool rtl = Loc.IsRtl;
        const double margin = 44;
        double W = pageSize.Width - 2 * margin;
        var doc = new FlowDocument
        {
            PageWidth = pageSize.Width, PageHeight = pageSize.Height, ColumnWidth = pageSize.Width,
            PagePadding = new Thickness(margin, margin, margin, margin + 16),
            FontFamily = new FontFamily("Segoe UI"), FontSize = 10, Foreground = Ink,
            FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
        };
        Run R(string text, double size, FontWeight? w = null, Brush? fg = null) => new(text) { FontSize = size, FontWeight = w ?? FontWeights.Normal, Foreground = fg ?? Ink };
        Paragraph P(TextAlignment a = TextAlignment.Left, double lh = 15) => new() { Margin = new Thickness(0), TextAlignment = a, LineHeight = lh };

        Letterhead(doc, W, m.Title, m.Number);

        // ---- Party (left) and details (right) ----
        var info = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 16) };
        Cols(info, W, 1, -16, 1);
        double half = info.Columns[2].Width.Value;
        var ig = new TableRowGroup();
        var ir = new TableRow();
        var who = P(lh: 16);
        if (m.PartyName != null)
        {
            who.Inlines.Add(R((m.PartyLabel ?? "").ToUpperInvariant(), 8, FontWeights.Bold, Muted));
            who.Inlines.Add(new LineBreak());
            who.Inlines.Add(R(m.PartyName, 13, FontWeights.Bold));
            if (!string.IsNullOrWhiteSpace(m.PartyPhone)) { who.Inlines.Add(new LineBreak()); who.Inlines.Add(R(m.PartyPhone!, 10, null, Muted)); }
        }
        ir.Cells.Add(new TableCell(who) { Background = m.PartyName != null ? Soft : null, Padding = new Thickness(12, 10, 12, 10) });
        ir.Cells.Add(new TableCell(new Paragraph()));
        var det = new Table { CellSpacing = 0 };
        Cols(det, half - 26, 1, 1.4);
        var dg = new TableRowGroup();
        void D(string k, string v, bool bold = false)
        {
            var row = new TableRow();
            row.Cells.Add(new TableCell(new Paragraph(R(k, 9.5, null, Muted)) { Margin = new Thickness(0) }) { Padding = new Thickness(0, 2, 0, 2) });
            row.Cells.Add(new TableCell(new Paragraph(R(v, 10, bold ? FontWeights.Bold : FontWeights.SemiBold)) { Margin = new Thickness(0), TextAlignment = TextAlignment.Right }) { Padding = new Thickness(0, 2, 0, 2) });
            dg.Rows.Add(row);
        }
        D(Loc.T("No."), m.Number, true);
        foreach (var (k, v) in m.Info) D(k, v);
        det.RowGroups.Add(dg);
        ir.Cells.Add(new TableCell(det) { Padding = new Thickness(12, 8, 12, 8), BorderBrush = Line, BorderThickness = new Thickness(1) });
        ig.Rows.Add(ir);
        info.RowGroups.Add(ig);
        doc.Blocks.Add(info);

        // ---- Headline amount ----
        if (m.Amount != null)
        {
            var band = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 16), Background = HeadBg };
            Cols(band, W, 1, 1);
            var bg = new TableRowGroup();
            var br = new TableRow();
            var left = P(lh: 16);
            left.Inlines.Add(R(m.AmountLabel ?? "", 9, FontWeights.Bold, AccentBrush));
            left.Inlines.Add(new LineBreak());
            left.Inlines.Add(R(AmountWords.Rupees(m.Amount.Value), 10.5, FontWeights.SemiBold, Brushes.White));
            br.Cells.Add(new TableCell(left) { Padding = new Thickness(16, 12, 8, 12) });
            br.Cells.Add(new TableCell(new Paragraph(R($"{s.Currency} {m.Amount.Value:N2}", 24, FontWeights.Black, Brushes.White)) { Margin = new Thickness(0), TextAlignment = TextAlignment.Right })
            { Padding = new Thickness(8, 12, 16, 12) });
            bg.Rows.Add(br);
            band.RowGroups.Add(bg);
            doc.Blocks.Add(band);
        }

        // ---- Lines ----
        if (m.Lines.Count > 0)
        {
            var items = new Table { CellSpacing = 0 };
            Cols(items, W, 0.35, 3, 1, 1, 1.1);
            var ihead = new TableRowGroup();
            var ihr = new TableRow { Background = HeadBg };
            string[] heads = { "#", Loc.T("ITEM"), Loc.T("QTY"), Loc.T("RATE"), Loc.T("AMOUNT") };
            for (int i = 0; i < heads.Length; i++)
            {
                var c = Cell(heads[i], i >= 2, true);
                c.Foreground = Brushes.White; c.FontSize = 8.5; c.Padding = new Thickness(7, 7, 7, 7); c.BorderThickness = new Thickness(0);
                ihr.Cells.Add(c);
            }
            ihead.Rows.Add(ihr);
            items.RowGroups.Add(ihead);
            var ib = new TableRowGroup();
            int n = 0;
            foreach (var l in m.Lines)
            {
                n++;
                var row = new TableRow { Background = n % 2 == 0 ? Zebra : null };
                TableCell C(string t, bool right, bool bold = false, Brush? fg = null)
                {
                    var c = Cell(t, right, bold);
                    c.Padding = new Thickness(7, 6, 7, 6);
                    if (fg != null) c.Foreground = fg;
                    return c;
                }
                row.Cells.Add(C(n.ToString(), false, false, Muted));
                var name = new Paragraph { Margin = new Thickness(0) };
                name.Inlines.Add(R(l.Name, 10, FontWeights.SemiBold));
                if (l.Sub != null) { name.Inlines.Add(new LineBreak()); name.Inlines.Add(R(l.Sub, 8.5, null, Bad)); }
                row.Cells.Add(new TableCell(name) { Padding = new Thickness(7, 6, 7, 6), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 0.75) });
                row.Cells.Add(C(l.Qty, true));
                row.Cells.Add(C(l.Rate, true));
                row.Cells.Add(C(l.Amount, true, true));
                ib.Rows.Add(row);
            }
            items.RowGroups.Add(ib);
            doc.Blocks.Add(items);
        }

        // ---- Totals (right), note (left) ----
        if (m.Totals.Count > 0 || !string.IsNullOrWhiteSpace(m.Note))
        {
            var tot = new Table { CellSpacing = 0, Margin = new Thickness(0, 14, 0, 0) };
            Cols(tot, W, 1.2, -18, 1);
            var tg = new TableRowGroup();
            var tr = new TableRow();
            var note = P(lh: 15);
            if (!string.IsNullOrWhiteSpace(m.Note))
            {
                note.Inlines.Add(R(Loc.T("NOTE"), 8, FontWeights.Bold, Muted));
                note.Inlines.Add(new LineBreak());
                note.Inlines.Add(R(m.Note!, 10, FontWeights.SemiBold));
            }
            tr.Cells.Add(new TableCell(note) { Padding = new Thickness(0, 4, 0, 0) });
            tr.Cells.Add(new TableCell(new Paragraph()));
            var sums = new Table { CellSpacing = 0 };
            Cols(sums, tot.Columns[2].Width.Value - 2, 1.4, 1);
            var sg = new TableRowGroup();
            foreach (var t in m.Totals)
            {
                var row = new TableRow { Background = t.Strong ? AccentSoftBrush : null };
                var pad = t.Strong ? new Thickness(10, 7, 10, 7) : new Thickness(10, 3, 10, 3);
                row.Cells.Add(new TableCell(new Paragraph(R(t.Label, t.Strong ? 11 : 10, t.Strong ? FontWeights.Bold : FontWeights.Normal, t.Strong ? Ink : Muted)) { Margin = new Thickness(0) }) { Padding = pad });
                row.Cells.Add(new TableCell(new Paragraph(R(t.Value, t.Strong ? 13 : 10, t.Strong ? FontWeights.Black : FontWeights.SemiBold)) { Margin = new Thickness(0), TextAlignment = TextAlignment.Right }) { Padding = pad });
                sg.Rows.Add(row);
            }
            sums.RowGroups.Add(sg);
            tr.Cells.Add(new TableCell(sums));
            tg.Rows.Add(tr);
            tot.RowGroups.Add(tg);
            doc.Blocks.Add(tot);
        }

        Signatures(doc, W, Loc.T(m.LeftSignature), Loc.T(m.RightSignature));
        return doc;
    }

    /// <summary>Logo and shop on one side, document title, number and barcode on the other, then the accent rule.</summary>
    private static void Letterhead(FlowDocument doc, double W, string titleText, string number)
    {
        var s = AppHost.Session;
        bool rtl = Loc.IsRtl;
        Run R(string text, double size, FontWeight? w = null, Brush? fg = null) => new(text) { FontSize = size, FontWeight = w ?? FontWeights.Normal, Foreground = fg ?? Ink };
        var head = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 16) };
        Cols(head, W, -74, 1.4, 1);
        var hg = new TableRowGroup();
        var hr = new TableRow();
        var logo = Branding.ScreenLogo();
        hr.Cells.Add(new TableCell(logo != null
            ? new BlockUIContainer(new Image { Source = logo, Width = 64, Height = 64, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left })
            : new Paragraph()));
        var shop = new Paragraph { Margin = new Thickness(0), LineHeight = 15 };
        shop.Inlines.Add(R(s.ShopName.ToUpperInvariant(), 20, FontWeights.Black));
        if (!string.IsNullOrWhiteSpace(s.Tagline)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(R(s.Tagline, 10, FontWeights.SemiBold, Muted)); }
        var addr = s.Setting(SettingKeys.ShopAddress);
        if (!string.IsNullOrWhiteSpace(addr)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(R(addr, 9.5, null, Muted)); }
        var phone = s.Setting(SettingKeys.ShopPhone);
        if (!string.IsNullOrWhiteSpace(phone)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(R(Loc.T("Phone") + ": ", 9.5, null, Muted)); shop.Inlines.Add(R(phone, 9.5, FontWeights.SemiBold)); }
        var ntn = s.Setting(SettingKeys.ShopTaxNo);
        if (!string.IsNullOrWhiteSpace(ntn)) { shop.Inlines.Add(new LineBreak()); shop.Inlines.Add(R(Loc.T("NTN") + ": ", 9.5, null, Muted)); shop.Inlines.Add(R(ntn, 9.5, FontWeights.SemiBold)); }
        hr.Cells.Add(new TableCell(shop) { Padding = new Thickness(8, 2, 0, 0) });
        var title = new Paragraph { Margin = new Thickness(0), TextAlignment = TextAlignment.Right, LineHeight = 18 };
        title.Inlines.Add(R(titleText, titleText.Length > 14 ? 18 : 24, FontWeights.Black, HeadBg));
        title.Inlines.Add(new LineBreak());
        title.Inlines.Add(R("# " + number, 12, FontWeights.SemiBold, Muted));
        hr.Cells.Add(new TableCell(title));
        hg.Rows.Add(hr);
        var hr2 = new TableRow();
        hr2.Cells.Add(new TableCell(new Paragraph()) { ColumnSpan = 2 });
        hr2.Cells.Add(new TableCell(new BlockUIContainer(new Border
        {
            HorizontalAlignment = rtl ? HorizontalAlignment.Left : HorizontalAlignment.Right, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 6, 0, 0),
            Child = BarcodeVisual(number, 150, 26)
        })));
        hg.Rows.Add(hr2);
        head.RowGroups.Add(hg);
        doc.Blocks.Add(head);
        doc.Blocks.Add(new BlockUIContainer(new Border { Height = 3, Background = AccentBrush, CornerRadius = new CornerRadius(1.5) }) { Margin = new Thickness(0, 0, 0, 14) });
    }

    private static void Signatures(FlowDocument doc, double W, string left, string right)
    {
        var s = AppHost.Session;
        var sig = new Table { CellSpacing = 0, Margin = new Thickness(0, 54, 0, 0) };
        Cols(sig, W, 1, 1, 1);
        var sgg = new TableRowGroup();
        var sr = new TableRow();
        TableCell Sign(string label, TextAlignment a) => new(new Paragraph(new Run(label) { FontSize = 9, FontWeight = FontWeights.SemiBold, Foreground = Muted }) { Margin = new Thickness(0), TextAlignment = a })
        { BorderBrush = Ink, BorderThickness = new Thickness(0, 0.75, 0, 0), Padding = new Thickness(0, 5, 0, 0) };
        sr.Cells.Add(Sign(left, TextAlignment.Left));
        sr.Cells.Add(new TableCell(new Paragraph()));
        sr.Cells.Add(Sign(right, TextAlignment.Right));
        sgg.Rows.Add(sr);
        sig.RowGroups.Add(sgg);
        doc.Blocks.Add(sig);

        var footer = s.Setting(SettingKeys.ReceiptFooter);
        var phone = s.Setting(SettingKeys.ShopPhone);
        var addr = s.Setting(SettingKeys.ShopAddress);
        var thanks = new Paragraph { Margin = new Thickness(0, 26, 0, 0), TextAlignment = TextAlignment.Center, LineHeight = 15 };
        if (!string.IsNullOrWhiteSpace(footer)) thanks.Inlines.Add(new Run(footer) { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Ink });
        var contact = string.Join("   ·   ", new[] { phone, addr }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (contact.Length > 0) { thanks.Inlines.Add(new LineBreak()); thanks.Inlines.Add(new Run(contact) { FontSize = 9, Foreground = Muted }); }
        doc.Blocks.Add(thanks);
    }
}
