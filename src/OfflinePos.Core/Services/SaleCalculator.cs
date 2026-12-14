using OfflinePos.Core.Domain;

namespace OfflinePos.Core.Services;

public sealed record CalcLineInput(decimal Qty, decimal UnitPrice, decimal MaxDiscountPerUnit, decimal DiscountPerUnit, string Name = "");

public sealed class CalcLineResult
{
    public decimal Gross { get; init; }
    public decimal LineDiscount { get; init; }
    public decimal NetBeforeBill { get; init; }
    public decimal BillShare { get; set; }
    public decimal LineTotal => NetBeforeBill - BillShare;
    /// <summary>Discount still allowed on this line after the line discount.</summary>
    public decimal RemainingAllowance { get; init; }
    public bool ExceedsLimit { get; init; }
}

public sealed class CalcResult
{
    public List<CalcLineResult> Lines { get; } = new();
    public decimal Gross { get; set; }
    public decimal LineDiscount { get; set; }
    public decimal BillDiscount { get; set; }
    public decimal Total { get; set; }
    /// <summary>Largest bill discount allowed by item limits.</summary>
    public decimal MaxBillDiscount { get; set; }
    public List<string> Violations { get; } = new();
    public bool IsValid => Violations.Count == 0;
}

/// <summary>
/// Single source of truth for invoice maths. Used live by the POS screen and again by the
/// sales service when saving, so what the cashier sees is exactly what is stored.
/// </summary>
public static class SaleCalculator
{
    public static CalcResult Calculate(IReadOnlyList<CalcLineInput> lines, decimal billDiscount, bool overrideLimits)
    {
        var r = new CalcResult();
        billDiscount = Money.Round(billDiscount);
        if (billDiscount < 0) r.Violations.Add("Bill discount cannot be negative.");

        var weights = new List<decimal>();
        var nets = new List<decimal>();
        foreach (var l in lines)
        {
            var d = Money.Round(l.DiscountPerUnit);
            var gross = Money.Round(l.Qty * l.UnitPrice);
            var lineDisc = Money.Round(l.Qty * d);
            var net = gross - lineDisc;
            var maxLine = Money.Round(l.Qty * l.MaxDiscountPerUnit);
            bool exceeds = false;
            if (d < 0) r.Violations.Add($"Discount on \"{l.Name}\" cannot be negative.");
            if (d > l.UnitPrice) r.Violations.Add($"Discount on \"{l.Name}\" is more than its price.");
            else if (!overrideLimits && d > l.MaxDiscountPerUnit)
            {
                exceeds = true;
                r.Violations.Add($"\"{l.Name}\": max discount is {l.MaxDiscountPerUnit:N2} per unit " +
                                 $"(minimum price {l.UnitPrice - l.MaxDiscountPerUnit:N2}).");
            }
            var remaining = Math.Max(0, Math.Min(maxLine - lineDisc, net));
            r.Lines.Add(new CalcLineResult
            {
                Gross = gross, LineDiscount = lineDisc, NetBeforeBill = net,
                RemainingAllowance = remaining, ExceedsLimit = exceeds
            });
            weights.Add(remaining);
            nets.Add(Math.Max(net, 0));
            r.Gross += gross;
            r.LineDiscount += lineDisc;
        }

        r.MaxBillDiscount = weights.Sum();
        var netTotal = r.Lines.Sum(x => x.NetBeforeBill);

        if (billDiscount > 0 && lines.Count > 0)
        {
            decimal[] shares;
            if (!overrideLimits)
            {
                if (billDiscount > r.MaxBillDiscount)
                {
                    r.Violations.Add($"Bill discount is more than allowed. Maximum: {r.MaxBillDiscount:N2}.");
                    shares = new decimal[lines.Count];
                }
                else shares = Money.Allocate(billDiscount, weights, capByWeight: true);
            }
            else
            {
                if (billDiscount > netTotal)
                {
                    r.Violations.Add("Bill discount cannot be more than the bill amount.");
                    shares = new decimal[lines.Count];
                }
                else shares = Money.Allocate(billDiscount, nets, capByWeight: true);
            }
            for (int i = 0; i < shares.Length; i++) r.Lines[i].BillShare = shares[i];
            r.BillDiscount = shares.Sum();
        }

        r.Total = r.Lines.Sum(x => x.LineTotal);
        return r;
    }
}
