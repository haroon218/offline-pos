using ClosedXML.Excel;

namespace OfflinePos.Core.Reports;

public static class ExcelExporter
{
    public static void Export(ReportResult report, string shopName, string filePath)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(SafeSheetName(report.Title));
        int row = 1;
        ws.Cell(row, 1).Value = shopName;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 14;
        row++;
        ws.Cell(row, 1).Value = report.Title;
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 12;
        row++;
        ws.Cell(row, 1).Value = report.Period;
        row++;
        ws.Cell(row, 1).Value = $"Generated {report.GeneratedAt:dd MMM yyyy HH:mm}";
        ws.Cell(row, 1).Style.Font.FontColor = XLColor.Gray;
        row += 2;

        if (report.Kpis.Count > 0)
        {
            foreach (var k in report.Kpis)
            {
                ws.Cell(row, 1).Value = k.Label;
                SetValue(ws.Cell(row, 2), k.Value, k.Kind);
                ws.Cell(row, 2).Style.Font.Bold = true;
                row++;
            }
            row++;
        }

        int maxCols = 1;
        foreach (var s in report.Sections)
        {
            maxCols = Math.Max(maxCols, s.Columns.Count);
            ws.Cell(row, 1).Value = s.Title;
            ws.Cell(row, 1).Style.Font.Bold = true;
            ws.Cell(row, 1).Style.Font.FontSize = 12;
            row++;
            for (int c = 0; c < s.Columns.Count; c++)
            {
                var cell = ws.Cell(row, c + 1);
                cell.Value = s.Columns[c].Header;
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EBF0");
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                if (IsNumeric(s.Columns[c].Kind)) cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            }
            row++;
            for (int r = 0; r < s.Rows.Count; r++)
            {
                for (int c = 0; c < s.Columns.Count; c++)
                    SetValue(ws.Cell(row, c + 1), s.Rows[r][c], s.Columns[c].Kind);
                var style = s.Styles[r];
                if (style is RowStyle.Bold or RowStyle.Heading or RowStyle.Positive or RowStyle.Negative)
                    ws.Range(row, 1, row, s.Columns.Count).Style.Font.Bold = true;
                if (style == RowStyle.Warning)
                    ws.Range(row, 1, row, s.Columns.Count).Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF4D6");
                if (style == RowStyle.Negative)
                    ws.Range(row, 1, row, s.Columns.Count).Style.Font.FontColor = XLColor.FromHtml("#B42318");
                row++;
            }
            if (s.HasTotals)
            {
                var t = s.TotalsRow();
                for (int c = 0; c < s.Columns.Count; c++)
                    SetValue(ws.Cell(row, c + 1), t[c], s.Columns[c].Kind);
                var range = ws.Range(row, 1, row, s.Columns.Count);
                range.Style.Font.Bold = true;
                range.Style.Border.TopBorder = XLBorderStyleValues.Thin;
                row++;
            }
            row++;
        }
        foreach (var n in report.Notes)
        {
            ws.Cell(row, 1).Value = n;
            ws.Cell(row, 1).Style.Font.Italic = true;
            row++;
        }
        ws.Columns(1, maxCols).AdjustToContents(8, 60);
        wb.SaveAs(filePath);
    }

    private static bool IsNumeric(ColKind k) => k is ColKind.Money or ColKind.Qty or ColKind.Percent or ColKind.Integer;

    private static void SetValue(IXLCell cell, object? v, ColKind kind)
    {
        switch (v)
        {
            case null:
                return;
            case decimal d:
                cell.Value = d;
                cell.Style.NumberFormat.Format = kind switch
                {
                    ColKind.Money => "#,##0.00;-#,##0.00",
                    ColKind.Qty => "#,##0.###",
                    ColKind.Percent => "0.00\"%\"",
                    ColKind.Integer => "#,##0",
                    _ => "General"
                };
                break;
            case int i:
                cell.Value = i;
                break;
            case DateTime dt:
                cell.Value = dt;
                cell.Style.DateFormat.Format = kind == ColKind.Date ? "dd-mmm-yyyy" : "dd-mmm-yyyy hh:mm";
                break;
            default:
                cell.Value = v.ToString();
                break;
        }
    }

    private static string SafeSheetName(string name)
    {
        foreach (var ch in new[] { ':', '\\', '/', '?', '*', '[', ']' }) name = name.Replace(ch, ' ');
        return name.Length > 31 ? name[..31] : name;
    }
}
