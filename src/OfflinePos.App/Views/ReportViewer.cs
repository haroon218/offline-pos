using OfflinePos.App.Infrastructure;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using OfflinePos.App.Printing;
using OfflinePos.Core.Reports;

namespace OfflinePos.App.Views;

/// <summary>One display row of a report section: preformatted cells plus a style.</summary>
public sealed class ReportRowView
{
    public required string[] Cells { get; init; }
    public RowStyle Style { get; init; }
}

/// <summary>Renders a <see cref="ReportResult"/> on screen: KPI cards, then each section as a grid with totals.</summary>
public sealed class ReportViewer : ContentControl
{
    public static readonly DependencyProperty ReportProperty = DependencyProperty.Register(
        nameof(Report), typeof(ReportResult), typeof(ReportViewer), new PropertyMetadata(null, (d, _) => ((ReportViewer)d).Render()));

    public ReportResult? Report
    {
        get => (ReportResult?)GetValue(ReportProperty);
        set => SetValue(ReportProperty, value);
    }

    private Brush B(string key) => (Brush)FindResource(key);

    private void Render()
    {
        var r = Report;
        if (r == null)
        {
            Content = null;
            return;
        }

        var root = new StackPanel { Margin = new Thickness(0, 0, 8, 24) };
        root.Children.Add(new TextBlock { Text = r.Title, Style = (Style)FindResource("Text.H2") });
        root.Children.Add(new TextBlock
        {
            Text = $"{r.Period}   ·   generated {r.GeneratedAt:dd MMM yyyy hh:mm tt}",
            Style = (Style)FindResource("Text.Muted"), Margin = new Thickness(0, 4, 0, 16)
        });

        if (r.Kpis.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var k in r.Kpis) wrap.Children.Add(Kpi(k));
            root.Children.Add(wrap);
        }

        foreach (var s in r.Sections) root.Children.Add(Section(s));

        foreach (var n in r.Notes)
            root.Children.Add(new TextBlock { Text = "• " + n, Style = (Style)FindResource("Text.Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });

        Content = new ScrollViewer
        {
            Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly
        };
    }

    private FrameworkElement Kpi(ReportKpi k)
    {
        var fg = k.Tone switch
        {
            Tone.Positive => B("Brush.Success"),
            Tone.Negative => B("Brush.Danger"),
            Tone.Accent => B("Brush.Accent"),
            _ => B("Brush.Text")
        };
        if (k.Tone == Tone.Neutral && k.Kind == ColKind.Money && k.Value < 0) fg = B("Brush.Danger");
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = Loc.T(k.Label).ToUpperInvariant(), Style = (Style)FindResource("Text.Overline") });
        sp.Children.Add(new TextBlock
        {
            Text = PrintService.FormatValue(k.Value, k.Kind), Style = (Style)FindResource("Text.Kpi"), Foreground = fg,
            FontSize = 22, Margin = new Thickness(0, 6, 0, 0)
        });
        return new Border
        {
            Style = (Style)FindResource("Card"), MinWidth = 180, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(16, 12, 16, 12),
            BorderThickness = new Thickness(3, 1, 1, 1), BorderBrush = k.Tone == Tone.Neutral ? B("Brush.Border") : fg, Child = sp
        };
    }

    private FrameworkElement Section(ReportSection s)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 6) };
        if (!string.IsNullOrWhiteSpace(s.Title))
            panel.Children.Add(new TextBlock { Text = s.Title, Style = (Style)FindResource("Text.H3"), Margin = new Thickness(0, 0, 0, 8) });

        var rows = new List<ReportRowView>(s.Rows.Count + 1);
        for (int i = 0; i < s.Rows.Count; i++)
            rows.Add(new ReportRowView { Cells = Format(s, s.Rows[i]), Style = s.Styles[i] });
        if (s.HasTotals) rows.Add(new ReportRowView { Cells = Format(s, s.TotalsRow()), Style = RowStyle.Bold });

        if (rows.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = "No records for this period.", Style = (Style)FindResource("Text.Muted"), Margin = new Thickness(0, 0, 0, 8) });
            return panel;
        }

        var grid = new DataGrid
        {
            ItemsSource = rows, IsReadOnly = true, AutoGenerateColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            CanUserSortColumns = false, MaxHeight = 620, Margin = new Thickness(0)
        };
        grid.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        grid.PreviewMouseWheel += (sender, e) =>
        {
            // Let the outer page scroll when the grid has nothing more to scroll.
            var sv = Infrastructure.Ui.FindChild<ScrollViewer>((DataGrid)sender);
            if (sv == null) return;
            bool atTop = sv.VerticalOffset <= 0 && e.Delta > 0;
            bool atBottom = sv.VerticalOffset >= sv.ScrollableHeight && e.Delta < 0;
            if (!atTop && !atBottom) return;
            e.Handled = true;
            var parent = (UIElement)((FrameworkElement)sender).Parent;
            parent.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
        };

        var rowStyle = new Style(typeof(DataGridRow), (Style)FindResource("GridRow"));
        void Trigger(RowStyle st, DependencyProperty prop, object value)
        {
            var t = new DataTrigger { Binding = new Binding(nameof(ReportRowView.Style)), Value = st };
            t.Setters.Add(new Setter(prop, value));
            rowStyle.Triggers.Add(t);
        }
        Trigger(RowStyle.Bold, Control.FontWeightProperty, FontWeights.Bold);
        Trigger(RowStyle.Bold, Control.BackgroundProperty, B("Brush.SurfaceAlt"));
        Trigger(RowStyle.Heading, Control.FontWeightProperty, FontWeights.Bold);
        Trigger(RowStyle.Heading, Control.BackgroundProperty, B("Brush.AccentSoft"));
        Trigger(RowStyle.Warning, Control.ForegroundProperty, B("Brush.Warning"));
        Trigger(RowStyle.Positive, Control.ForegroundProperty, B("Brush.Success"));
        Trigger(RowStyle.Negative, Control.ForegroundProperty, B("Brush.Danger"));
        grid.RowStyle = rowStyle;

        for (int c = 0; c < s.Columns.Count; c++)
        {
            var col = s.Columns[c];
            bool num = PrintService.IsNumeric(col.Kind);
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = col.Header.ToUpperInvariant(),
                Binding = new Binding($"Cells[{c}]"),
                Width = col.Kind == ColKind.Text ? new DataGridLength(Math.Max(col.Width, 1), DataGridLengthUnitType.Star) : new DataGridLength(1, DataGridLengthUnitType.Auto),
                MinWidth = num ? 90 : 70,
                ElementStyle = (Style)FindResource(num ? "Cell.Right" : "Cell.Left")
            });
        }
        panel.Children.Add(new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(0), Child = grid, ClipToBounds = true });
        return panel;
    }

    private static string[] Format(ReportSection s, object?[] row)
    {
        var cells = new string[s.Columns.Count];
        for (int c = 0; c < cells.Length; c++)
            cells[c] = row[c] is string str ? Loc.T(str) : PrintService.FormatValue(row[c], s.Columns[c].Kind);
        return cells;
    }
}
