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
    /// <summary>Cells holding a document number that can be opened (invoice, return, purchase, payment slip).</summary>
    public bool[] Links { get; init; } = Array.Empty<bool>();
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

    /// <summary>Grids of the current report; their height follows the window so the heading row stays in view.</summary>
    private readonly List<DataGrid> _grids = new();
    private const double CellFont = 14;

    private void Render()
    {
        var r = Report;
        if (r == null)
        {
            Content = null;
            return;
        }

        _grids.Clear();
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

        var page = new ScrollViewer
        {
            Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly
        };
        // A long table scrolls inside itself with its heading row fixed; it is never taller than the window.
        void FitGrids()
        {
            var h = page.ViewportHeight > 0 ? page.ViewportHeight : page.ActualHeight;
            if (h <= 0) return;
            foreach (var g in _grids) g.MaxHeight = Math.Max(240, h - 60);
        }
        page.SizeChanged += (_, _) => FitGrids();
        page.Loaded += (_, _) => FitGrids();
        Content = page;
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
            rows.Add(new ReportRowView { Cells = Format(s, s.Rows[i]), Links = LinksOf(s, s.Rows[i]), Style = s.Styles[i] });
        if (s.HasTotals) rows.Add(new ReportRowView { Cells = Format(s, s.TotalsRow()), Links = new bool[s.Columns.Count], Style = RowStyle.Bold });
        var linkCols = Enumerable.Range(0, s.Columns.Count).Where(c => rows.Any(r => r.Links[c])).ToHashSet();

        if (rows.Count == 0)
        {
            panel.Children.Add(new TextBlock { Text = Loc.T("No records for this period."), Style = (Style)FindResource("Text.Muted"), Margin = new Thickness(0, 0, 0, 8) });
            return panel;
        }

        var grid = new DataGrid
        {
            ItemsSource = rows, IsReadOnly = true, AutoGenerateColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            CanUserSortColumns = false, MaxHeight = 620, Margin = new Thickness(0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        _grids.Add(grid);
        // Each report table remembers its own column choices (shown / hidden, widths).
        Infrastructure.GridBehavior.SetLayoutKey(grid, "report/" + string.Join("|", s.Columns.Select(c => c.Header)));
        grid.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        grid.PreviewMouseWheel += (sender, e) =>
        {
            // Let the outer page scroll when the grid has nothing more to scroll.
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0) return;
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

        if (linkCols.Count > 0)
        {
            // Document numbers are links: click one to open the invoice / slip. Double-click a row opens its first one.
            grid.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
            {
                if (e.OriginalSource is Button { Tag: string no } && DocumentOpener.CanOpen(no)) { e.Handled = true; DocumentOpener.Open(no); }
            }));
            grid.MouseDoubleClick += (_, e) =>
            {
                if (grid.SelectedItem is ReportRowView rv)
                {
                    var c = Array.IndexOf(rv.Links, true);
                    if (c >= 0) DocumentOpener.Open(rv.Cells[c]);
                }
            };
        }

        // Every column is as wide as its heading and its longest value, so nothing is cut off and every
        // value sits exactly under its heading. One wide text column takes the spare room; when the columns
        // do not fit, the table scrolls sideways.
        var widths = ColumnWidths(s, rows, linkCols);
        int starCol = -1;
        double bestWeight = 0;
        for (int c = 0; c < s.Columns.Count; c++)
            if (s.Columns[c].Kind == ColKind.Text && !linkCols.Contains(c) && s.Columns[c].Width > bestWeight) { bestWeight = s.Columns[c].Width; starCol = c; }

        for (int c = 0; c < s.Columns.Count; c++)
        {
            var col = s.Columns[c];
            bool num = PrintService.IsNumeric(col.Kind);
            var header = Loc.T(col.Header).ToUpperInvariant();
            var width = c == starCol ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(widths[c]);
            DataGridColumn column;
            if (linkCols.Contains(c))
                column = new DataGridTemplateColumn { Header = header, CellTemplate = LinkTemplate(c) };
            else
                column = new DataGridTextColumn
                {
                    Header = header,
                    Binding = new Binding($"Cells[{c}]"),
                    ElementStyle = num ? (col.Kind == ColKind.Money ? MoneyStyle(c) : (Style)FindResource("Cell.Right")) : TextStyle(c)
                };
            column.Width = width;
            column.MinWidth = widths[c];
            if (num) column.HeaderStyle = RightHeader();
            grid.Columns.Add(column);
        }
        panel.Children.Add(new Border { Style = (Style)FindResource("Card"), Padding = new Thickness(0), Child = grid, ClipToBounds = true });
        return panel;
    }

    private Style? _rightHeader;

    /// <summary>Heading of a number column: right-aligned, ending exactly where the numbers end.</summary>
    private Style RightHeader()
    {
        if (_rightHeader != null) return _rightHeader;
        var st = new Style(typeof(DataGridColumnHeader), (Style)FindResource("GridHeader"));
        st.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Right));
        st.Setters.Add(new Setter(Control.PaddingProperty, Infrastructure.GridBehavior.RightHeaderPadding));
        return _rightHeader = st;
    }

    /// <summary>Text cell: cut with "…" only when longer than the widest allowed column, and then shown in full on hover.</summary>
    private Style TextStyle(int column)
    {
        var st = new Style(typeof(TextBlock), (Style)FindResource("Cell.Left"));
        st.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding($"Cells[{column}]")));
        return st;
    }

    /// <summary>Width of each column: its heading or its longest value, whichever is wider.</summary>
    private double[] ColumnWidths(ReportSection s, List<ReportRowView> rows, HashSet<int> linkCols)
    {
        var w = new double[s.Columns.Count];
        for (int c = 0; c < w.Length; c++)
        {
            var col = s.Columns[c];
            bool num = PrintService.IsNumeric(col.Kind);
            var header = Loc.T(col.Header).ToUpperInvariant();
            double need = Infrastructure.GridBehavior.TextWidth(this, header, 12, FontWeights.SemiBold) + Infrastructure.GridBehavior.HeaderPadding;
            // Measure only the longest few values (by length) so big reports stay fast.
            foreach (var text in rows.Select(r => r.Cells[c] ?? "").Where(t => t.Length > 0).OrderByDescending(t => t.Length).Distinct().Take(4))
            {
                var tw = Infrastructure.GridBehavior.TextWidth(this, text, CellFont, FontWeights.Bold);
                need = Math.Max(need, tw + 20 + (num ? 6 : 2) + (linkCols.Contains(c) ? 36 : 0));
            }
            // Long text (names, notes) is capped; the full text shows on hover.
            if (!num) need = Math.Min(need, col.Width >= 2 ? 420 : 320);
            w[c] = Math.Ceiling(Math.Max(need, num ? 70 : 60));
        }
        return w;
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

    private static bool[] LinksOf(ReportSection s, object?[] row)
    {
        var links = new bool[s.Columns.Count];
        for (int c = 0; c < links.Length; c++)
            links[c] = s.Columns[c].Kind == ColKind.Text && row[c] is string str && DocumentOpener.CanOpen(str);
        return links;
    }

    private static readonly Dictionary<int, DataTemplate> LinkTemplates = new();

    /// <summary>A cell that shows a document number as a link (or plain text when the cell has no document).</summary>
    private static DataTemplate LinkTemplate(int c)
    {
        if (LinkTemplates.TryGetValue(c, out var t)) return t;
        var xaml = """
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Grid>
                <Grid.Resources><BooleanToVisibilityConverter x:Key="b2v" /></Grid.Resources>
                <TextBlock Text="{Binding Cells[@C@]}" Margin="10,0" VerticalAlignment="Center">
                  <TextBlock.Style>
                    <Style TargetType="TextBlock">
                      <Style.Triggers><DataTrigger Binding="{Binding Links[@C@]}" Value="True"><Setter Property="Visibility" Value="Collapsed" /></DataTrigger></Style.Triggers>
                    </Style>
                  </TextBlock.Style>
                </TextBlock>
                <Button Tag="{Binding Cells[@C@]}" Visibility="{Binding Links[@C@], Converter={StaticResource b2v}}" Cursor="Hand"
                        HorizontalAlignment="Left" VerticalAlignment="Center" Margin="6,0" ToolTip="Open" Focusable="False">
                  <Button.Template>
                    <ControlTemplate TargetType="Button">
                      <Border x:Name="bd" Background="Transparent" CornerRadius="6" Padding="5,2">
                        <StackPanel Orientation="Horizontal">
                          <TextBlock Text="{Binding Cells[@C@]}" Foreground="{DynamicResource Brush.Info}" FontWeight="SemiBold" TextDecorations="Underline" />
                          <TextBlock Text="&#xE8A7;" FontFamily="Segoe MDL2 Assets" FontSize="10" Margin="6,1,0,0" Foreground="{DynamicResource Brush.Info}" VerticalAlignment="Center" />
                        </StackPanel>
                      </Border>
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="bd" Property="Background" Value="{DynamicResource Brush.AccentSoft}" /></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Button.Template>
                </Button>
              </Grid>
            </DataTemplate>
            """.Replace("@C@", c.ToString());
        t = (DataTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        LinkTemplates[c] = t;
        return t;
    }

    private static string[] Format(ReportSection s, object?[] row)
    {
        var cells = new string[s.Columns.Count];
        for (int c = 0; c < cells.Length; c++)
            cells[c] = row[c] is string str ? Loc.T(str) : PrintService.FormatValue(row[c], s.Columns[c].Kind);
        return cells;
    }
}
