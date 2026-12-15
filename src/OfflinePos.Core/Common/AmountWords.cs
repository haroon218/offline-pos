namespace OfflinePos.Core.Common;

/// <summary>Writes an amount in words the way invoices in Pakistan do (thousand, lakh, crore).</summary>
public static class AmountWords
{
    private static readonly string[] Ones =
    {
        "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve",
        "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
    };
    private static readonly string[] Tens = { "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety" };

    /// <summary>For example 125450.50 → "Rupees One Lakh Twenty Five Thousand Four Hundred Fifty and Fifty Paisa Only".</summary>
    public static string Rupees(decimal amount, string currencyWord = "Rupees")
    {
        var neg = amount < 0;
        amount = Math.Round(Math.Abs(amount), 2, MidpointRounding.AwayFromZero);
        var whole = (long)Math.Floor(amount);
        var paisa = (int)Math.Round((amount - whole) * 100);
        var text = $"{currencyWord} {Words(whole)}";
        if (paisa > 0) text += $" and {Words(paisa)} Paisa";
        return (neg ? "Minus " : "") + text + " Only";
    }

    public static string Words(long n)
    {
        if (n == 0) return Ones[0];
        if (n < 0) return "Minus " + Words(-n);
        var parts = new List<string>();
        void Add(long value, string name)
        {
            if (value > 0) parts.Add(Small((int)value) + (name.Length > 0 ? " " + name : ""));
        }
        var crore = n / 10_000_000;
        if (crore > 0)
        {
            // Very large amounts: the crore count itself can exceed 99.
            parts.Add((crore >= 100 ? Words(crore) : Small((int)crore)) + " Crore");
            n %= 10_000_000;
        }
        Add(n / 100_000, "Lakh"); n %= 100_000;
        Add(n / 1000, "Thousand"); n %= 1000;
        Add(n / 100, "Hundred"); n %= 100;
        Add(n, "");
        return string.Join(" ", parts);
    }

    private static string Small(int n) => n < 20 ? Ones[n] : Tens[n / 10] + (n % 10 > 0 ? " " + Ones[n % 10] : "");
}
