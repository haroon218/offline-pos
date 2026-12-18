namespace OfflinePos.Core.Common;

/// <summary>
/// The place of an item in the shop: Shelf → Row → Cabin. Each part is optional, so a shop can use only shelves,
/// shelves and rows, or all three.
/// </summary>
public static class ShopLocation
{
    public const int MaxLength = 20;

    /// <summary>Trims a part; empty becomes null. Longer than <see cref="MaxLength"/> is refused.</summary>
    public static string? Clean(string? part, string label)
    {
        var t = part?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        t = string.Join(' ', t.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (t.Length > MaxLength) throw new BusinessException($"{label} can be at most {MaxLength} characters.");
        return t;
    }

    /// <summary>
    /// Shelf names typed for a quick set-up: "A-H" (A, B ... H), "1-10", "R1-R5", or a list "A, B, Oil rack".
    /// Ranges and names can be mixed: "A-D, Counter". Repeats are dropped; a range is at most 200 shelves.
    /// </summary>
    public static List<string> ParseNames(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (var raw in text.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var piece = raw.Trim();
            if (piece.Length == 0) continue;
            var dash = piece.IndexOf('-');
            if (dash > 0 && dash < piece.Length - 1)
            {
                var a = piece[..dash].Trim();
                var b = piece[(dash + 1)..].Trim();
                // Letters: A-H
                if (a.Length == 1 && b.Length == 1 && char.IsLetter(a[0]) && char.IsLetter(b[0]) && char.ToUpperInvariant(a[0]) <= char.ToUpperInvariant(b[0]))
                {
                    for (var c = char.ToUpperInvariant(a[0]); c <= char.ToUpperInvariant(b[0]); c++) result.Add(c.ToString());
                    continue;
                }
                // Numbers with the same prefix: 1-10, R1-R5
                var (pa, na) = SplitNumber(a);
                var (pb, nb) = SplitNumber(b);
                if (na != null && nb != null && (pb.Length == 0 || string.Equals(pa, pb, StringComparison.OrdinalIgnoreCase)) && na <= nb)
                {
                    if (nb - na >= 200) throw new BusinessException($"\"{piece}\" is too many shelves at once (at most 200).");
                    for (var n = na.Value; n <= nb.Value; n++) result.Add(pa + n);
                    continue;
                }
            }
            result.Add(Clean(piece, "Shelf")!);
        }
        foreach (var r in result) Clean(r, "Shelf");
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static (string Prefix, int? Number) SplitNumber(string s)
    {
        int i = s.Length;
        while (i > 0 && char.IsDigit(s[i - 1])) i--;
        if (i == s.Length || s.Length - i > 4) return (s, null);
        return (s[..i], int.Parse(s[i..]));
    }

    public static string Format(string? shelf, string? row, string? cabin)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(shelf)) parts.Add($"Shelf {shelf.Trim()}");
        if (!string.IsNullOrWhiteSpace(row)) parts.Add($"Row {row.Trim()}");
        if (!string.IsNullOrWhiteSpace(cabin)) parts.Add($"Cabin {cabin.Trim()}");
        return string.Join(" · ", parts);
    }

    /// <summary>Sorts places the way a person walks the shop: A before B, Row 2 before Row 10, unplaced items last.</summary>
    public static int Compare(Domain.Item a, Domain.Item b)
    {
        var c = CompareParts(a.Shelf, b.Shelf);
        if (c != 0) return c;
        c = CompareParts(a.Row, b.Row);
        if (c != 0) return c;
        c = CompareParts(a.Cabin, b.Cabin);
        return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    public static IComparer<Domain.Item> ItemOrder { get; } = Comparer<Domain.Item>.Create(Compare);
    public static IComparer<string?> PartOrder { get; } = Comparer<string?>.Create(CompareParts);

    /// <summary>Natural order ("2" &lt; "10", "A2" &lt; "A10"), case-insensitive; empty sorts last.</summary>
    public static int CompareParts(string? x, string? y)
    {
        var ex = string.IsNullOrWhiteSpace(x);
        var ey = string.IsNullOrWhiteSpace(y);
        if (ex || ey) return ex == ey ? 0 : ex ? 1 : -1;
        int i = 0, j = 0;
        while (i < x!.Length && j < y!.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsDigit(x[i])) i++;
                while (j < y.Length && char.IsDigit(y[j])) j++;
                var nx = x[si..i].TrimStart('0');
                var ny = y[sj..j].TrimStart('0');
                if (nx.Length != ny.Length) return nx.Length.CompareTo(ny.Length);
                var n = string.CompareOrdinal(nx, ny);
                if (n != 0) return n;
            }
            else
            {
                var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (c != 0) return c;
                i++; j++;
            }
        }
        return (x.Length - i).CompareTo(y!.Length - j);
    }
}
