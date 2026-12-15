using OfflinePos.App.Infrastructure;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

        // Title block: report name, period chip and when it was made.
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        var logo = AppHost.Session.Logo;
        if (logo != null)
        {
            var img = new Image { Source = logo, Width = 44, Height = 44, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(img, Dock.Left);
            head.Children.Add(img);
        }
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = AppHost.Session.ShopName.ToUpperInvariant(), Style = (Style)FindResource("Text.Overline"), Margin = new Thickness(0, 0, 0, 2) });
        titles.Children.Add(new TextBlock { Text = Loc.T(r.Title), Style = (Style)FindResource("Text.H1"), FontSize = 24 });
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        meta.Children.Add(new Border
        {
            Background = B("Brush.AccentSoft"), CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 3, 10, 3),
            Child = new TextBlock { Text = r.Period, FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = B("Brush.AccentPressed") }
        });
        meta.Children.Add(new TextBlock
        {
            Text = $"{Loc.T("generated")} {r.GeneratedAt:dd MMM yyyy, hh:mm tt}", Style = (Style)FindResource("Text.Muted"), FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0)
        });
        titles.Children.Add(meta);
        head.Children.Add(titles);
        root.Children.Add(head);

        if (r.Kpis.Count > 0)
        {
            var grid = new UniformGrid { Columns = Math.Min(r.Kpis.Count, 4), Margin = new Thickness(-6, 0, -6, 10) };
            foreach (var k in r.Kpis) grid.Children.Add(Kpi(k));
            root.Children.Add(grid);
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
        var (fg, soft) = k.Tone switch
        {
            Tone.Positive => (B("Brush.Success"), B("Brush.SuccessSoft")),
            Tone.Negative => (B("Brush.Danger"), B("Brush.DangerSoft")),
            Tone.Accent => (B("Brush.AccentPressed"), B("Brush.AccentSoft")),
            _ => (B("Brush.Text"), B("Brush.Bg"))
        };
        if (k.Tone == Tone.Neutral && k.Kind == ColKind.Money && k.Value is decimal v && v < 0) (fg, soft) = (B("Brush.Danger"), B("Brush.DangerSoft"));
        var head = new DockPanel();
        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = k.Tone == Tone.Neutral ? B("Brush.TextFaint") : fg, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(dot, Dock.Left);
        head.Children.Add(dot);
        head.Children.Add(new TextBlock { Text = Loc.T(k.Label).ToUpperInvariant(), Style = (Style)FindResource("Text.Overline"), TextTrimming = TextTrimming.CharacterEllipsis });
        var sp = new StackPanel();
        sp.Children.Add(head);
        sp.Children.Add(new TextBlock
        {
            Text = PrintService.FormatValue(k.Value, k.Kind), Style = (Style)FindResource("Text.Kpi"), Foreground = fg,
            FontSize = 24, Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
        });
        return new Border
        {
            Style = (Style)FindResource("Card"), Margin = new Thickness(6, 0, 6, 12), Padding = new Thickness(18, 14, 18, 16),
            Background = k.Tone == Tone.Neutral ? B("Brush.Surface") : soft,
            BorderBrush = k.Tone == Tone.Neutral ? B("Brush.Border") : soft, Child = sp
        };
    }

    private FrameworkElement Section(ReportSection s)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 6) };
        if (!string.IsNullOrWhiteSpace(s.Title))
        {
            var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            title.Children.Add(new Border { Width = 4, Height = 18, CornerRadius = new CornerRadius(2), Background = B("Brush.Accent"), Margin = new Thickness(0, 0, 10, 0) });
            title.Children.Add(new TextBlock { Text = Loc.T(s.Title), Style = (Style)FindResource("Text.H3"), VerticalAlignment = VerticalAlignment.Center });
            if (s.Rows.Count > 0)
                title.Children.Add(new Border
                {
                    Background = B("Brush.Bg"), CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = $"{s.Rows.Count} {Loc.T("rows")}", FontSize = 11, Foreground = B("Brush.TextMuted") }
                });
            panel.Children.Add(title);
        }

        var rows = new List<ReportRowView>(s.Rows.Count + 1);
        for (int i = 0; i < s.Rows.Count; i++)
            rows.Add(new ReportRowView { Cells = Format(s, s.Rows[i]), Style = s.Styles[i] });
        if (s.HasTotals) rows.Add(new ReportRowView { Cells = Format(s, s.TotalsRow()), Style = RowStyle.Bold });

        if (rows.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = Loc.T("No records for this period."), Style = (Style)FindResource("Text.Muted"), Margin = new Thickness(0, 0, 0, 8) });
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
        Trigger(RowStyle.Bold, Control.BackgroundProperty, B("Brush.Bg"));
        Trigger(RowStyle.Heading, Control.FontWeightProperty, FontWeights.Bold);
        Trigger(RowStyle.Heading, Control.BackgroundProperty, B("Brush.AccentSoft"));
        Trigger(RowStyle.Warning, Control.ForegroundProperty, B("Brush.Warning"));
        Trigger(RowStyle.Positive, Control.ForegroundProperty, B("Brush.Success"));
        Trigger(RowStyle.Negative, Control.ForegroundProperty, B("Brush.Danger"));
        Trigger(RowStyle.Positive, Control.FontWeightProperty, FontWeights.Bold);
        Trigger(RowStyle.Negative, Control.FontWeightProperty, FontWeights.Bold);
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
                ElementStyle = num && col.Kind == ColKind.Money ? MoneyStyle(c) : (Style)FindResource(num ? "Cell.Right" : "Cell.Left")
            });
        }
        panel.Children.Add(new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(0), Child = grid, ClipToBounds = true });
        return panel;
    }

    /// <summary>Right-aligned amount that turns red when negative.</summary>
    private Style MoneyStyle(int column)
    {
        var st = new Style(typeof(TextBlock), (Style)FindResource("Cell.Right"));
        var t = new DataTrigger { Binding = new Binding($"Cells[{column}]") { Converter = NegativeRed.Instance }, Value = true };
        t.Setters.Add(new Setter(TextBlock.ForegroundProperty, B("Brush.Danger")));
        st.Triggers.Add(t);
        return st;
    }

    private sealed class NegativeRed : IValueConverter
    {
        public static readonly NegativeRed Instance = new();
        public object Convert(object value, Type t, object p, System.Globalization.CultureInfo c) =>
            value is string s && (s.StartsWith('-') || s.StartsWith('−'));
        public object ConvertBack(object value, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
    }

    private static string[] Format(ReportSection s, object?[] row)
    {
        var cells = new string[s.Columns.Count];
        for (int c = 0; c < cells.Length; c++)
            cells[c] = row[c] is string str ? Loc.T(str) : PrintService.FormatValue(row[c], s.Columns[c].Kind);
        return cells;
    }
}
