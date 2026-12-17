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
        Cache.Clear();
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
            if (en.Contains("{0}") || en.Contains("{0!}"))
            {
                // "Only {0} in stock" → ^Only (.+?) in stock$. "{0!}" is a short code: one word with a digit or of at
                // most 3 letters ("Cabin 12", "Shelf A"), so the part name "Cabin Filter" stays as it is.
                var rx = "^" + Regex.Replace(Regex.Escape(en), @"\\\{(\d)(!?)}",
                    m => m.Groups[2].Value == "!" ? $"(?<p{m.Groups[1].Value}>(?=\\S*\\d|\\S{{1,3}}(?!\\S))\\S+)" : $"(?<p{m.Groups[1].Value}>.+?)") + "$";
                _patterns.Add((new Regex(rx, RegexOptions.Singleline | RegexOptions.CultureInvariant), ur));
            }
            else _map[en] = ur;
        }
        // Longer patterns first so the most specific one wins.
        _patterns = _patterns.OrderByDescending(p => p.Pattern.ToString().Length).ToList();
    }

    private static readonly Dictionary<string, string> Cache = new(StringComparer.Ordinal);

    /// <summary>Translates a text. Unknown texts are returned unchanged.</summary>
    public static string T(string? text)
    {
        if (string.IsNullOrEmpty(text) || !IsUrdu) return text ?? "";
        if (Cache.TryGetValue(text, out var cached)) return cached;
        var result = TCore(text);
        if (Cache.Count > 20000) Cache.Clear();
        Cache[text] = result;
        return result;
    }

    private static string TCore(string text)
    {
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
        // Bullet points and "a · b · c" summaries: translate each piece.
        if (text.StartsWith("• ")) { var rest = T(text[2..]); return rest == text[2..] ? text : "• " + rest; }
        if (text.Contains('·'))
        {
            var pieces = text.Split('·');
            var done = pieces.Select(p => p.Trim().Length == 0 ? p : p.Replace(p.Trim(), T(p.Trim()))).ToArray();
            if (!done.SequenceEqual(pieces)) return string.Join("·", done);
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

    /// <summary>
    /// Translates a text property. Text written in the screen is replaced; text that comes from data
    /// (a binding) gets a translated current value, which keeps the binding alive for the next update.
    /// </summary>
    private static void SetIfLiteral(DependencyObject d, DependencyProperty p, bool alsoData = false)
    {
        if (d.GetValue(p) is not string str || str.Length == 0) return;
        var literal = IsLiteral(d, p);
        if (!literal && !alsoData) return;
        var t = T(str);
        if (ReferenceEquals(t, str) || t == str) return;
        if (literal) d.SetValue(p, t);
        else d.SetCurrentValue(p, t);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, object> Watched = new();
    private static bool _walkPending;
    /// <summary>Errors met while translating (shown by the self-test).</summary>
    public static readonly List<string> Problems = new();
    private static DateTime _lastWalk;

    private static IEnumerable<Run> Runs(InlineCollection inlines)
    {
        foreach (var i in inlines.ToList())
        {
            if (i is Run r) yield return r;
            else if (i is Span sp) foreach (var inner in Runs(sp.Inlines)) yield return inner;
        }
    }

    private static void MakeRtl(Window? w)
    {
        if (w == null || !IsRtl) return;
        if (w.FlowDirection != FlowDirection.RightToLeft) w.FlowDirection = FlowDirection.RightToLeft;
        if (Watched.TryGetValue(w, out _)) return;
        Watched.Add(w, new object());
        w.LayoutUpdated += (_, _) => ScheduleWalk();
        ScheduleWalk();
    }

    /// <summary>
    /// WPF raises Loaded only on elements that listen for it, so new text (pages, list rows, messages) is picked up
    /// by walking every open window and popup shortly after its layout changes. Cached, so a walk costs ~1 ms.
    /// </summary>
    private static void ScheduleWalk()
    {
        if (_walkPending) return;
        _walkPending = true;
        var wait = TimeSpan.FromMilliseconds(150) - (DateTime.UtcNow - _lastWalk);
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        { Interval = wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _walkPending = false;
            _lastWalk = DateTime.UtcNow;
            try
            {
                foreach (var src in PresentationSource.CurrentSources.OfType<PresentationSource>().ToList())
                    if (src.RootVisual != null) Walk(src.RootVisual);
            }
            catch (Exception ex) { if (Problems.Count < 20) Problems.Add("walk: " + ex); }
        };
        timer.Start();
    }

    private static void Walk(DependencyObject d)
    {
        if (d is FrameworkElement fe)
        {
            try { Translate(fe); }
            catch (Exception ex)
            {
                // One odd element must not stop the rest of the screen from being translated.
                if (Problems.Count < 20) Problems.Add($"{fe.GetType().Name} '{(fe as TextBlock)?.Text}': {ex.GetType().Name}: {ex.Message}");
            }
            if (fe is TextBox or PasswordBox) return; // never touch what the user types
        }
        int n = VisualTreeHelper.GetChildrenCount(d);
        for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i));
    }

    public static void Translate(FrameworkElement? e)
    {
        if (e == null || !IsUrdu) return;
        if (e is Window win) MakeRtl(win);
        switch (e)
        {
            case TextBlock tb:
                // Text made of <Run>s reports a computed value: translate the runs so their bindings survive.
                if (DependencyPropertyHelper.GetValueSource(tb, TextBlock.TextProperty).BaseValueSource == BaseValueSource.Default)
                    foreach (var run in Runs(tb.Inlines).ToList()) SetIfLiteral(run, Run.TextProperty, alsoData: true);
                else SetIfLiteral(tb, TextBlock.TextProperty, alsoData: true);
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
                    if (col.Header is string h && T(h) is var th && th != h) col.Header = th;
                break;
            case ContentControl cc when cc is not ToolTip:
                SetIfLiteral(cc, ContentControl.ContentProperty);
                break;
            case Image img:
                img.FlowDirection = FlowDirection.LeftToRight; // never mirror the logo or pictures
                break;
        }
        if (e.ToolTip is string) SetIfLiteral(e, FrameworkElement.ToolTipProperty, alsoData: true);
    }
}
