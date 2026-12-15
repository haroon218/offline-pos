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
public static class GridBehavior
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
        g.Loaded += (_, _) => Schedule(g);
        g.Columns.CollectionChanged += (_, _) => Schedule(g);
    }

    private static void Schedule(DataGrid g) =>
        // After the language pass has translated the headings.
        g.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Tidy(g));

    public static void Tidy(DataGrid g)
    {
        foreach (var col in g.Columns)
        {
            if (col.Visibility != Visibility.Visible) continue;
            if (IsRightAligned(col) && col.HeaderStyle == null)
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
    }

    /// <summary>True when the column shows its values on the right (numbers, amounts).</summary>
    public static bool IsRightAligned(DataGridColumn col)
    {
        if (col is DataGridBoundColumn bc && bc.ElementStyle is { } es) return StyleIsRight(es);
        if (col is DataGridTemplateColumn tc && tc.CellTemplate != null)
        {
            try
            {
                var root = tc.CellTemplate.LoadContent();
                return root switch
                {
                    TextBlock tb => tb.TextAlignment == TextAlignment.Right || tb.HorizontalAlignment == HorizontalAlignment.Right,
                    FrameworkElement fe => fe.HorizontalAlignment == HorizontalAlignment.Right,
                    _ => false
                };
            }
            catch { return false; }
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
