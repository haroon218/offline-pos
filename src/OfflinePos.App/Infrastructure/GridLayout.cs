using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// Tables that adjust to the screen and to the user:
/// - fixed columns grow to fit what they hold (names, places, amounts), so nothing is cut off;
/// - on a narrow screen, columns marked Optional (less important ones) step aside until the table fits;
/// - right-click a heading to show or hide any column, fit the columns or reset them;
/// - column widths the user drags and the columns they show or hide are remembered on this computer;
/// - text that is still cut off shows in full on hover.
/// </summary>
public static partial class GridBehavior
{
    /// <summary>On a column: may be hidden on a narrow screen (the user can still show it from the heading menu).</summary>
    public static readonly DependencyProperty OptionalProperty =
        DependencyProperty.RegisterAttached("Optional", typeof(bool), typeof(GridBehavior), new PropertyMetadata(false));
    public static bool GetOptional(DependencyObject d) => (bool)d.GetValue(OptionalProperty);
    public static void SetOptional(DependencyObject d, bool v) => d.SetValue(OptionalProperty, v);

    /// <summary>Name under which the grid's layout is remembered (default: its screen and its columns).</summary>
    public static readonly DependencyProperty LayoutKeyProperty =
        DependencyProperty.RegisterAttached("LayoutKey", typeof(string), typeof(GridBehavior), new PropertyMetadata(null));
    public static string? GetLayoutKey(DependencyObject d) => (string?)d.GetValue(LayoutKeyProperty);
    public static void SetLayoutKey(DependencyObject d, string? v) => d.SetValue(LayoutKeyProperty, v);

    /// <summary>Widest a column grows by itself to fit its values.</summary>
    public const double MaxFitWidth = 320;

    private sealed class State
    {
        public string? Key;
        public bool Applied;
        public readonly Dictionary<DataGridColumn, DataGridLength> Original = new();
        public readonly HashSet<DataGridColumn> AutoHidden = new();
        public readonly HashSet<DataGridColumn> UserSized = new();
    }

    private static readonly ConditionalWeakTable<DataGrid, State> States = new();
    private static State StateOf(DataGrid g) => States.GetValue(g, _ => new State());

    /// <summary>Called once per grid from AutoTidy.</summary>
    private static void AttachLayout(DataGrid g)
    {
        g.Loaded += (_, _) => ApplySaved(g);
        g.SizeChanged += (_, e) => { if (e.WidthChanged) FitWidth(g); };
        g.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (FindParent<DataGridColumnHeader>(e.OriginalSource as DependencyObject) is not { Column: not null }) return;
            e.Handled = true;
            ShowMenu(g);
        };
        // A column the user drags keeps that width (also next time).
        g.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            if (FindParent<DataGridColumnHeader>(e.OriginalSource as DependencyObject) == null) return;
            var st = StateOf(g);
            foreach (var c in g.Columns.Where(c => c.Visibility == Visibility.Visible))
                if (c.Width.IsAbsolute) st.UserSized.Add(c);
            Save(g);
            FitWidth(g);
        }));
        g.PreviewMouseMove += (_, e) => TipIfCut(e.OriginalSource as TextBlock);
    }

    private static string KeyOf(DataGrid g)
    {
        var st = StateOf(g);
        if (st.Key != null) return st.Key;
        if (GetLayoutKey(g) is { Length: > 0 } k) return st.Key = k;
        DependencyObject? p = g;
        while (p != null && p is not UserControl && p is not Window) p = VisualTreeHelper.GetParent(p) ?? LogicalTreeHelper.GetParent(p);
        var owner = p?.GetType().Name ?? "?";
        var cols = string.Join(",", g.Columns.Select(c => c.SortMemberPath ?? ""));
        return st.Key = $"{owner}/{g.Name}/{cols}";
    }

    private static void ApplySaved(DataGrid g)
    {
        var st = StateOf(g);
        if (st.Applied) return;
        st.Applied = true;
        foreach (var c in g.Columns) st.Original[c] = c.Width;
        var prefs = Store.Get(KeyOf(g));
        if (prefs == null) return;
        for (int i = 0; i < g.Columns.Count; i++)
        {
            var c = g.Columns[i];
            if (prefs.Hidden.Contains(i)) c.Visibility = Visibility.Collapsed;
            if (prefs.Widths.TryGetValue(i, out var w) && w > 10) { c.Width = new DataGridLength(w); st.UserSized.Add(c); }
        }
    }

    private static void Save(DataGrid g)
    {
        var st = StateOf(g);
        var prefs = Store.Get(KeyOf(g)) ?? new LayoutPrefs();
        prefs.Widths.Clear();
        for (int i = 0; i < g.Columns.Count; i++)
            if (st.UserSized.Contains(g.Columns[i]) && g.Columns[i].Width.IsAbsolute) prefs.Widths[i] = Math.Round(g.Columns[i].Width.Value);
        Store.Set(KeyOf(g), prefs);
    }

    /// <summary>Fixed columns grow to fit the values on screen (never past <see cref="MaxFitWidth"/>).</summary>
    private static void FitContent(DataGrid g)
    {
        var st = StateOf(g);
        if (g.Items.Count == 0) return;
        var items = g.Items.Cast<object>().Take(60).ToList();
        foreach (var col in g.Columns)
        {
            if (col.Visibility != Visibility.Visible || !col.Width.IsAbsolute || st.UserSized.Contains(col)) continue;
            double need = 0;
            bool editable = false;
            foreach (var item in items)
            {
                if (col.GetCellContent(item) is not FrameworkElement fe) continue;
                editable |= fe is TextBox or ComboBox || Ui.FindChild<TextBox>(fe) != null;
                fe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                need = Math.Max(need, fe.DesiredSize.Width);
            }
            if (need <= 0) continue;
            var grow = Math.Ceiling(Math.Min(MaxFitWidth, need + 22)); // cell padding 10 + 10, plus a little air
            if (grow > col.Width.Value + 1) { col.Width = new DataGridLength(grow); continue; }
            // Much wider than its values: give the room back (keeping space for a longer value further down),
            // so more columns fit on a small screen. Never narrower than the heading or the column's minimum.
            if (editable) continue; // room to type stays as designed
            var shrink = Math.Ceiling(Math.Max(col.MinWidth, need + 22 + 16));
            if (shrink < col.Width.Value - 12) col.Width = new DataGridLength(shrink);
        }
    }

    /// <summary>On a narrow screen optional columns step aside (from the right); they come back when there is room.</summary>
    private static void FitWidth(DataGrid g)
    {
        if (g.HorizontalAlignment != HorizontalAlignment.Stretch || g.ActualWidth <= 0) return;
        var st = StateOf(g);
        var prefs = Store.Get(KeyOf(g));
        double avail = g.ActualWidth - 2 - 12; // border and the vertical scroll bar
        static double W(DataGridColumn c) => c.Width.IsStar ? Math.Max(c.MinWidth, 60) : c.Width.IsAbsolute ? c.Width.Value : Math.Max(c.ActualWidth, c.MinWidth);
        double need = g.Columns.Where(c => c.Visibility == Visibility.Visible).Sum(W);

        if (need > avail)
        {
            for (int i = g.Columns.Count - 1; i >= 0 && need > avail; i--)
            {
                var c = g.Columns[i];
                if (!GetOptional(c) || c.Visibility != Visibility.Visible || prefs?.Shown.Contains(i) == true) continue;
                c.Visibility = Visibility.Collapsed;
                st.AutoHidden.Add(c);
                need -= W(c);
            }
        }
        else
        {
            for (int i = 0; i < g.Columns.Count; i++)
            {
                var c = g.Columns[i];
                if (!st.AutoHidden.Contains(c)) continue;
                if (need + W(c) > avail) break;
                c.Visibility = Visibility.Visible;
                st.AutoHidden.Remove(c);
                need += W(c);
                Schedule(g); // its cells are new: fit them and check its heading
            }
        }
    }

    private static void ShowMenu(DataGrid g)
    {
        var st = StateOf(g);
        var menu = new ContextMenu { PlacementTarget = g, Placement = PlacementMode.MousePoint };
        menu.Items.Add(new MenuItem { Header = Loc.T("Show columns"), IsEnabled = false });
        var mainCol = g.Columns.FirstOrDefault(c => c.Width.IsStar) ?? g.Columns.FirstOrDefault();
        for (int i = 0; i < g.Columns.Count; i++)
        {
            var c = g.Columns[i];
            var name = c.Header as string;
            if (string.IsNullOrWhiteSpace(name) || HiddenByScreen(g, c, i)) continue;
            int idx = i;
            var mi = new MenuItem { Header = name, IsCheckable = true, IsChecked = c.Visibility == Visibility.Visible, IsEnabled = c != mainCol, StaysOpenOnClick = true };
            mi.Click += (_, _) =>
            {
                var prefs = Store.Get(KeyOf(g)) ?? new LayoutPrefs();
                st.AutoHidden.Remove(c);
                if (mi.IsChecked)
                {
                    c.Visibility = Visibility.Visible;
                    prefs.Hidden.Remove(idx);
                    if (!prefs.Shown.Contains(idx)) prefs.Shown.Add(idx);
                }
                else
                {
                    c.Visibility = Visibility.Collapsed;
                    prefs.Shown.Remove(idx);
                    if (!prefs.Hidden.Contains(idx)) prefs.Hidden.Add(idx);
                }
                Store.Set(KeyOf(g), prefs);
                Schedule(g);
            };
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());
        var fit = new MenuItem { Header = Loc.T("Fit columns to their contents") };
        fit.Click += (_, _) =>
        {
            foreach (var c in st.UserSized) if (st.Original.TryGetValue(c, out var w)) c.Width = w;
            st.UserSized.Clear();
            Save(g);
            Schedule(g);
        };
        menu.Items.Add(fit);
        var reset = new MenuItem { Header = Loc.T("Reset columns") };
        reset.Click += (_, _) =>
        {
            var prefs = Store.Get(KeyOf(g));
            for (int i = 0; i < g.Columns.Count; i++)
            {
                var c = g.Columns[i];
                if (st.Original.TryGetValue(c, out var w)) c.Width = w;
                if (st.AutoHidden.Contains(c) || prefs?.Hidden.Contains(i) == true) c.Visibility = Visibility.Visible;
            }
            st.UserSized.Clear();
            st.AutoHidden.Clear();
            Store.Set(KeyOf(g), null);
            Schedule(g);
        };
        menu.Items.Add(reset);
        menu.IsOpen = true;
    }

    /// <summary>A column the screen itself hides (cost for cashiers, credit limit for suppliers): not the user's to show.</summary>
    private static bool HiddenByScreen(DataGrid g, DataGridColumn c, int index) =>
        c.Visibility != Visibility.Visible && !StateOf(g).AutoHidden.Contains(c) && Store.Get(KeyOf(g))?.Hidden.Contains(index) != true;

    private static readonly DependencyProperty OwnTipProperty =
        DependencyProperty.RegisterAttached("OwnTip", typeof(bool), typeof(GridBehavior), new PropertyMetadata(false));

    /// <summary>Text cut off with "…" shows in full when the mouse is over it.</summary>
    private static void TipIfCut(TextBlock? tb)
    {
        if (tb == null || tb.TextTrimming == TextTrimming.None || string.IsNullOrEmpty(tb.Text)) return;
        bool own = (bool)tb.GetValue(OwnTipProperty);
        if (!own && tb.ToolTip != null) return; // the screen gave it its own tip
        var cut = TextWidth(tb, tb.Text, tb.FontSize, tb.FontWeight, tb.FontFamily) > tb.ActualWidth - tb.Padding.Left - tb.Padding.Right + 0.5;
        if (cut) { tb.ToolTip = tb.Text; tb.SetValue(OwnTipProperty, true); }
        else if (own) { tb.ClearValue(FrameworkElement.ToolTipProperty); tb.ClearValue(OwnTipProperty); }
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private sealed class LayoutPrefs
    {
        public List<int> Hidden { get; set; } = new();
        public List<int> Shown { get; set; } = new();
        public Dictionary<int, double> Widths { get; set; } = new();
    }

    /// <summary>Column layouts, kept in grid-layout.json next to the database.</summary>
    private static class Store
    {
        private static Dictionary<string, LayoutPrefs>? _all;
        private static string? File => string.IsNullOrEmpty(AppHost.DataFolder) ? null : Path.Combine(AppHost.DataFolder, "grid-layout.json");

        private static Dictionary<string, LayoutPrefs> All()
        {
            if (_all != null) return _all;
            try
            {
                if (File is { } f && System.IO.File.Exists(f))
                    _all = JsonSerializer.Deserialize<Dictionary<string, LayoutPrefs>>(System.IO.File.ReadAllText(f));
            }
            catch { /* a damaged file only loses the column layout */ }
            return _all ??= new();
        }

        public static LayoutPrefs? Get(string key) => All().TryGetValue(key, out var p) ? p : null;

        public static void Set(string key, LayoutPrefs? prefs)
        {
            var all = All();
            if (prefs == null || (prefs.Hidden.Count == 0 && prefs.Shown.Count == 0 && prefs.Widths.Count == 0)) all.Remove(key);
            else all[key] = prefs;
            try
            {
                if (File is { } f) System.IO.File.WriteAllText(f, JsonSerializer.Serialize(all));
            }
            catch { /* not worth stopping the shop for */ }
        }
    }
}
