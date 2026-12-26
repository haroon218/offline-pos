namespace OfflinePos.Core.Domain;

/// <summary>Central rounding rules. Amounts: 2 decimals. Quantities: 3 decimals. Unit costs: 4 decimals.</summary>
public static class Money
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
    public static decimal RoundQty(decimal value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);
    public static decimal RoundCost(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Splits <paramref name="total"/> across buckets in proportion to <paramref name="weights"/>.
    /// The parts are rounded to 2 decimals and always add up exactly to the total.
    /// Each part never exceeds its weight when <paramref name="capByWeight"/> is set and total ≤ sum(weights).
    /// </summary>
    public static decimal[] Allocate(decimal total, IReadOnlyList<decimal> weights, bool capByWeight = false)
    {
        var result = new decimal[weights.Count];
        if (weights.Count == 0 || total == 0) return result;

        decimal weightSum = weights.Sum();
        if (weightSum == 0)
        {
            // No weights: put everything on the first bucket.
            result[0] = total;
            return result;
        }

        decimal allocated = 0;
        int lastNonZero = -1;
        for (int i = 0; i < weights.Count; i++)
        {
            if (weights[i] == 0) continue;
            lastNonZero = i;
            var part = Round(total * weights[i] / weightSum);
            if (capByWeight && part > weights[i]) part = weights[i];
            result[i] = part;
            allocated += part;
        }

        // Push the rounding remainder onto buckets that can absorb it (last first).
        decimal remainder = total - allocated;
        if (remainder != 0)
        {
            for (int i = weights.Count - 1; i >= 0 && remainder != 0; i--)
            {
                if (weights[i] == 0) continue;
                decimal room = capByWeight ? weights[i] - result[i] : decimal.MaxValue;
                if (remainder > 0)
                {
                    var add = Math.Min(room, remainder);
                    result[i] += add;
                    remainder -= add;
                }
                else
                {
                    // Negative remainder: take back from this bucket (never below zero).
                    var take = Math.Min(result[i], -remainder);
                    result[i] -= take;
                    remainder += take;
                }
            }
            if (remainder != 0 && lastNonZero >= 0) result[lastNonZero] += remainder;
        }
        return result;
    }
}

public static class Pricing
{
    public static decimal MaxDiscountPerUnit(decimal salePrice, DiscountType type, decimal value)
    {
        if (salePrice <= 0) return 0;
        if (type == DiscountType.Unlimited) return salePrice;
        if (value <= 0) return 0;
        var d = type switch
        {
            DiscountType.Fixed => value,
            DiscountType.Percent => Money.Round(salePrice * value / 100m),
            _ => 0m
        };
        return Math.Min(Math.Max(d, 0), salePrice);
    }
}
