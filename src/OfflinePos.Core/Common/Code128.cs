namespace OfflinePos.Core.Common;

/// <summary>Code 128 barcode encoder (sets B and C with automatic switching for digits).</summary>
public static class Code128
{
    // Bar/space widths for symbol values 0..106 (106 = stop).
    internal static readonly string[] Patterns =
    {
        "212222","222122","222221","121223","121322","131222","122213","122312","132212","221213",
        "221312","231212","112232","122132","122231","113222","123122","123221","223211","221132",
        "221231","213212","223112","312131","311222","321122","321221","312212","322112","322211",
        "212123","212321","232121","111323","131123","131321","112313","132113","132311","211313",
        "231113","231311","112133","112331","132131","113123","113321","133121","313121","211331",
        "231131","213113","213311","213131","311123","311321","331121","312113","312311","332111",
        "314111","221411","431111","111224","111422","121124","121421","141122","141221","112214",
        "112412","122114","122411","142112","142211","241211","221114","413111","241112","134111",
        "111242","121142","121241","114212","124112","124211","411212","421112","421211","212141",
        "214121","412121","111143","111341","131141","114113","114311","411113","411311","113141",
        "114131","311141","411131","211412","211214","211232","2331112"
    };

    private const int StartB = 104, StartC = 105, CodeB = 100, CodeC = 99, Stop = 106;

    /// <summary>Returns the symbol values including start, check digit and stop.</summary>
    public static List<int> EncodeValues(string text)
    {
        if (string.IsNullOrEmpty(text)) throw new ArgumentException("Nothing to encode.");
        foreach (var ch in text)
            if (ch < 32 || ch > 126) throw new ArgumentException($"Character '{ch}' cannot be printed in a barcode.");

        var values = new List<int>();
        int i = 0;
        bool useC = DigitRun(text, 0) >= 4;
        values.Add(useC ? StartC : StartB);
        while (i < text.Length)
        {
            if (useC)
            {
                if (DigitRun(text, i) >= 2)
                {
                    values.Add((text[i] - '0') * 10 + (text[i + 1] - '0'));
                    i += 2;
                    continue;
                }
                values.Add(CodeB);
                useC = false;
            }
            else
            {
                int run = DigitRun(text, i);
                // Switch to C for long digit runs (even count, or the run reaches the end).
                if (run >= 6 || (run >= 4 && i + run == text.Length))
                {
                    if (run % 2 == 1)
                    {
                        values.Add(text[i] - 32);
                        i++;
                    }
                    values.Add(CodeC);
                    useC = true;
                    continue;
                }
                values.Add(text[i] - 32);
                i++;
            }
        }
        int sum = values[0];
        for (int k = 1; k < values.Count; k++) sum += values[k] * k;
        values.Add(sum % 103);
        values.Add(Stop);
        return values;
    }

    /// <summary>Module widths alternating bar, space, bar… starting with a bar.</summary>
    public static List<int> EncodeWidths(string text)
    {
        var widths = new List<int>();
        foreach (var v in EncodeValues(text))
            foreach (var c in Patterns[v]) widths.Add(c - '0');
        return widths;
    }

    private static int DigitRun(string s, int start)
    {
        int n = 0;
        while (start + n < s.Length && char.IsAsciiDigit(s[start + n])) n++;
        return n;
    }
}
