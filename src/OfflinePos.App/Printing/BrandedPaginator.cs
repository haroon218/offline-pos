using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using OfflinePos.App.Infrastructure;

namespace OfflinePos.App.Printing;

/// <summary>
/// Wraps a document's pages: from page 2 on, a slim running header (shop · report title), and on every page
/// a footer with the print time and "Page x of y".
/// </summary>
public sealed class BrandedPaginator : DocumentPaginator
{
    private readonly DocumentPaginator _inner;
    private readonly string _shop, _title, _printed;

    public BrandedPaginator(DocumentPaginator inner, string shop, string title, string printed)
    {
        _inner = inner;
        _shop = shop;
        _title = title;
        _printed = printed;
    }

    public override DocumentPage GetPage(int pageNumber)
    {
        var page = _inner.GetPage(pageNumber);
        if (!_inner.IsPageCountValid) _inner.ComputePageCount();
        var size = page.Size;
        var root = new ContainerVisual();
        root.Children.Add(page.Visual);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            const double m = 40;
            var muted = new SolidColorBrush(Color.FromRgb(0x66, 0x70, 0x85));
            var line = new Pen(new SolidColorBrush(Color.FromRgb(0xE4, 0xE7, 0xEC)), 0.75);
            if (pageNumber > 0)
            {
                var head = Text($"{_shop.ToUpperInvariant()}  ·  {_title}", 8.5, muted, true);
                dc.DrawText(head, new Point(m, m - 4 - head.Height));
                dc.DrawLine(line, new Point(m, m), new Point(size.Width - m, m));
            }
            var y = size.Height - m + 4;
            dc.DrawLine(line, new Point(m, y), new Point(size.Width - m, y));
            var left = Text(_printed, 8, muted, false);
            var right = Text($"{Loc.T("Page")} {pageNumber + 1} {Loc.T("of")} {Math.Max(1, _inner.PageCount)}", 8, muted, true);
            dc.DrawText(left, new Point(m, y + 5));
            dc.DrawText(right, new Point(size.Width - m - right.Width, y + 5));
        }
        root.Children.Add(dv);
        return new DocumentPage(root, size, page.BleedBox, page.ContentBox);
    }

    private static FormattedText Text(string s, double size, Brush b, bool bold) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, b, 1.0);

    public override bool IsPageCountValid => _inner.IsPageCountValid;
    public override int PageCount => _inner.PageCount;
    public override Size PageSize { get => _inner.PageSize; set => _inner.PageSize = value; }
    public override IDocumentPaginatorSource Source => _inner.Source;
    public override void ComputePageCount() => _inner.ComputePageCount();
}
