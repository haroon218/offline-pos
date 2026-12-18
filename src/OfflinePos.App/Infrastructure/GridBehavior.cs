using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace OfflinePos.App.Infrastructure;

/// <summary>
/// Applied to every DataGrid through the theme:
/// - headings of number columns are right-aligned, so they sit exactly above their numbers;
/// - no column is narrower than its heading, so headings are never cut off
///   (the grid scrolls sideways instead when there is not enough room).
/// </summary>
public static partial class GridBehavior
{
    public static readonly DependencyProperty AutoTidyProperty =
        DependencyProperty.RegisterAttached("AutoTidy", typeof(bool), typeof(GridBehavior), new PropertyMetadata(false, OnAutoTidy));

    public static bool GetAutoTidy(DependencyObject d) => (bool)d.GetValue(AutoTidyProperty);
    public static void SetAutoTidy(DependencyObject d, bool v) => d.SetValue(AutoTidyProperty, v);

    /// <summary>Left/right padding of a heading (GridHeader style) plus room for the sort arrow.</summary>
    public const double HeaderPadding = 10 + 10 + 6;
    /// <summary>A right-aligned cell ends 14 px from the column edge (cell padding 10 + Cell.Right padding 4).</summary>
    public static readonly Thickness RightHeaderPadding = new(10, 0, 14, 0);

    private static void OnAutoTidy(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid g || e.NewValue is not true) return;
        AttachLayout(g);
        g.Loaded += (_, _) => Schedule(g);
        // A grid on a hidden tab has no cells to judge yet: look again when the tab is shown.
        g.IsVisibleChanged += (_, ev) => { if (ev.NewValue is true) Schedule(g); };
        // Shift + mouse wheel scrolls a wide table sideways.
        g.PreviewMouseWheel += (_, e) =>
        {
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0) return;
            var sv = Ui.FindChild<ScrollViewer>(g);
            if (sv == null || sv.ScrollableWidth <= 0) return;
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        g.Columns.CollectionChanged += (_, _) => Schedule(g);
        // Template columns are judged from their first real cell, so look again when rows arrive.
        ((System.Collections.Specialized.INotifyCollectionChanged)g.Items).CollectionChanged += (_, _) => Schedule(g);
    }

    private static readonly HashSet<DataGrid> Pending = new();

    private static void Schedule(DataGrid g)
    {
        if (!Pending.Add(g)) return; // already queued: one tidy per batch of changes
        // After the language pass has translated the headings.
        g.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            Pending.Remove(g);
            Tidy(g);
        });
    }

    public static void Tidy(DataGrid g)
    {
        // Hidden columns too: one hidden for lack of room may be shown again later.
        foreach (var col in g.Columns)
        {
            // HeaderStyle reads back the grid's shared style when the column has none of its own.
            bool ownStyle = col.ReadLocalValue(DataGridColumn.HeaderStyleProperty) != DependencyProperty.UnsetValue;
            if (!ownStyle && IsRightAligned(col, g))
            {
                var st = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader), g.ColumnHeaderStyle);
                st.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
                st.Setters.Add(new Setter(Control.PaddingProperty, RightHeaderPadding));
                col.HeaderStyle = st;
            }
            if (col.Header is string h && h.Length > 0)
            {
                var need = Math.Ceiling(HeaderWidth(g, h) + HeaderPadding);
                if (col.MinWidth < need) col.MinWidth = need;
                if (col.Width.IsAbsolute && col.Width.Value < need) col.Width = new DataGridLength(need);
            }
        }
        FitContent(g);
        FitWidth(g);
        // Columns sized to their cells settle only after layout: look once more then.
        g.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => FitWidth(g));
    }

    /// <summary>True when the column shows its values on the right (numbers, amounts).</summary>
    public static bool IsRightAligned(DataGridColumn col, DataGrid g)
    {
        if (col is DataGridBoundColumn bc && bc.ElementStyle is { } es) return StyleIsRight(es);
        if (col is DataGridTemplateColumn && g.Items.Count > 0)
        {
            // Look at the first real cell (loading the template on its own would break its bindings).
            if (col.GetCellContent(g.Items[0]) is not ContentPresenter cp || VisualTreeHelper.GetChildrenCount(cp) == 0) return false;
            return VisualTreeHelper.GetChild(cp, 0) switch
            {
                TextBlock tb => tb.TextAlignment == TextAlignment.Right || tb.HorizontalAlignment == HorizontalAlignment.Right,
                FrameworkElement fe => fe.HorizontalAlignment == HorizontalAlignment.Right,
                _ => false
            };
        }
        return false;
    }

    private static bool StyleIsRight(Style? s)
    {
        for (; s != null; s = s.BasedOn)
            foreach (var setter in s.Setters.OfType<Setter>())
                if (setter.Property == TextBlock.TextAlignmentProperty) return setter.Value is TextAlignment.Right;
        return false;
    }

    public static double HeaderWidth(DataGrid g, string text) =>
        TextWidth(g, text, 12, FontWeights.SemiBold);

    public static double TextWidth(Visual v, string text, double size, FontWeight weight, FontFamily? family = null)
    {
        family ??= (Application.Current.TryFindResource("Font.UI") as FontFamily) ?? new FontFamily("Segoe UI");
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), size, Brushes.Black,
            VisualTreeHelper.GetDpi(v).PixelsPerDip);
        return ft.WidthIncludingTrailingWhitespace;
    }
}
