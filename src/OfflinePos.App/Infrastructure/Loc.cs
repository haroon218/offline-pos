using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// User-interface language. English is built into the screens; for Urdu every visible English text is looked up
/// in Lang-Urdu.txt (one "English ⇥ Urdu" pair per line). Texts with numbers or names use {0}, {1} placeholders.
/// Screens are translated as they load, so XAML does not need to change, and the layout switches to right-to-left.
/// </summary>
public static class Loc
{
    private static Dictionary<string, string> _map = new(StringComparer.Ordinal);
    private static List<(Regex Pattern, string Target)> _patterns = new();
    private static bool _hooked;

    public static string Language { get; private set; } = "en";
    public static bool IsUrdu => Language == "ur";
    public static bool IsRtl => IsUrdu;
    public static int Count => _map.Count + _patterns.Count;

    public static void Load(string? language)
    {
        Language = language == "ur" ? "ur" : "en";
        _map = new(StringComparer.Ordinal);
        _patterns = new();
        if (!IsUrdu) return;
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("OfflinePos.App.Lang-Urdu.txt");
        if (stream == null) return;
        using var reader = new StreamReader(stream);
        LoadText(reader.ReadToEnd());
        Hook();
    }

    /// <summary>Parses the dictionary text (public for tests).</summary>
    public static void LoadText(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            var en = line[..tab].Replace("\\n", "\n");
            var ur = line[(tab + 1)..].Replace("\\n", "\n");
            if (ur.Length == 0) continue;
            if (en.Contains("{0}"))
            {
                // "Only {0} in stock" → ^Only (.+?) in stock$
                var rx = "^" + Regex.Replace(Regex.Escape(en), @"\\\{(\d)}", m => $"(?<p{m.Groups[1].Value}>.+?)") + "$";
                _patterns.Add((new Regex(rx, RegexOptions.Singleline | RegexOptions.CultureInvariant), ur));
            }
            else _map[en] = ur;
        }
        // Longer patterns first so the most specific one wins.
        _patterns = _patterns.OrderByDescending(p => p.Pattern.ToString().Length).ToList();
    }

    /// <summary>Translates a text. Unknown texts are returned unchanged.</summary>
    public static string T(string? text)
    {
        if (string.IsNullOrEmpty(text) || !IsUrdu) return text ?? "";
        if (_map.TryGetValue(text, out var hit)) return hit;
        var trimmed = text.Trim();
        if (trimmed.Length != text.Length)
        {
            if (trimmed.Length == 0) return text;
            var inner = T(trimmed);
            return ReferenceEquals(inner, trimmed) || inner == trimmed ? text : text.Replace(trimmed, inner);
        }
        foreach (var (rx, target) in _patterns)
        {
            var m = rx.Match(text);
            if (!m.Success) continue;
            return Regex.Replace(target, @"\{(\d)}", g =>
            {
                var grp = m.Groups["p" + g.Groups[1].Value];
                return grp.Success ? T(grp.Value) : g.Value;
            });
        }
        // Multi-line messages: translate each paragraph separately.
        if (text.Contains('\n'))
        {
            var parts = text.Split('\n');
            if (parts.Length > 1) return string.Join("\n", parts.Select(p => p.Length == 0 ? p : T(p)));
        }
        return text;
    }

    // ------------------------------------------------------------------
    // Automatic translation of screens
    // ------------------------------------------------------------------
    private static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Translate(s as FrameworkElement)), true);
        // Every window (and so every control inside it) is laid out right-to-left. Window already overrides
        // FlowDirection metadata itself, so it is set on each window as it is created and loaded.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => MakeRtl(s as Window)), true);
        // Tool tips and menus live in their own popups.
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is ToolTip t && t.Content is string str) t.Content = T(str);
        }), true);
    }

    private static bool IsLiteral(DependencyObject d, DependencyProperty p)
    {
        if (System.Windows.Data.BindingOperations.IsDataBound(d, p)) return false;
        var src = DependencyPropertyHelper.GetValueSource(d, p);
        if (src.IsExpression) return false;
        return src.BaseValueSource is BaseValueSource.Local or BaseValueSource.ParentTemplate;
    }

    private static void SetIfLiteral(DependencyObject d, DependencyProperty p)
    {
        if (d.GetValue(p) is not string str || str.Length == 0 || !IsLiteral(d, p)) return;
        var t = T(str);
        if (!ReferenceEquals(t, str) && t != str) d.SetValue(p, t);
    }

    private static void MakeRtl(Window? w)
    {
        if (w != null && IsRtl && w.FlowDirection != FlowDirection.RightToLeft) w.FlowDirection = FlowDirection.RightToLeft;
    }

    public static void Translate(FrameworkElement? e)
    {
        if (e == null || !IsUrdu) return;
        if (e is Window win) MakeRtl(win);
        switch (e)
        {
            case TextBlock tb:
                if (IsLiteral(tb, TextBlock.TextProperty)) SetIfLiteral(tb, TextBlock.TextProperty);
                else foreach (var run in tb.Inlines.OfType<Run>()) SetIfLiteral(run, Run.TextProperty);
                break;
            case TextBox box:
                SetIfLiteral(box, FrameworkElement.TagProperty); // placeholder text
                break;
            case HeaderedItemsControl hic:
                SetIfLiteral(hic, HeaderedItemsControl.HeaderProperty);
                break;
            case HeaderedContentControl hcc:
                SetIfLiteral(hcc, HeaderedContentControl.HeaderProperty);
                SetIfLiteral(hcc, ContentControl.ContentProperty);
                break;
            case Window w:
                SetIfLiteral(w, Window.TitleProperty);
                break;
            case DataGrid grid:
                foreach (var col in grid.Columns)
                    if (col.Header is string h) col.Header = T(h);
                break;
            case ContentControl cc when cc is not ToolTip:
                SetIfLiteral(cc, ContentControl.ContentProperty);
                break;
            case Image img:
                img.FlowDirection = FlowDirection.LeftToRight; // never mirror the logo or pictures
                break;
        }
        if (e.ToolTip is string tip && IsLiteral(e, FrameworkElement.ToolTipProperty)) e.ToolTip = T(tip);
    }
}
