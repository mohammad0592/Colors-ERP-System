using System.Globalization;
using ClosedXML.Excel;

namespace Colors.Infrastructure.Reports;

/// <summary>
/// The look the system's own report files share: a title, captions with their values, and
/// headed tables, in English and Arabic. The thermo form is the factory's and the extruder's
/// file came first; the recycle, monthly and Quality Control files are laid out with this
/// (sections 19.67 to 19.69).
/// </summary>
internal static class ReportSheet
{
    private static readonly XLColor HeaderFill = XLColor.FromHtml("#E8EEF7");
    private static readonly XLColor TotalFill = XLColor.FromHtml("#F3F4F6");
    private static readonly XLColor Rule = XLColor.FromHtml("#D1D5DB");

    public static IXLWorksheet Start(XLWorkbook workbook, string name, string title, params double[] widths)
    {
        var sheet = workbook.Worksheets.Add(name);
        sheet.Style.Font.FontName = "Calibri";
        sheet.Style.Font.FontSize = 10;
        for (var i = 0; i < widths.Length; i++)
        {
            sheet.Column(i + 1).Width = widths[i];
        }

        sheet.Cell("A1").Value = "COLORS — PAPER & PLASTIC";
        sheet.Cell("A1").Style.Font.FontSize = 9;
        sheet.Cell("A1").Style.Font.FontColor = XLColor.Gray;
        sheet.Cell("A2").Value = title;
        sheet.Cell("A2").Style.Font.Bold = true;
        sheet.Cell("A2").Style.Font.FontSize = 15;

        sheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
        sheet.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        sheet.PageSetup.FitToPages(1, 0);
        return sheet;
    }

    /// <summary>A caption in grey and its value in bold two cells along.</summary>
    public static void Pair(IXLWorksheet sheet, int row, string caption, XLCellValue value)
    {
        sheet.Cell(row, 1).Value = caption;
        sheet.Cell(row, 1).Style.Font.FontColor = XLColor.Gray;
        sheet.Cell(row, 3).Value = value;
        sheet.Cell(row, 3).Style.Font.Bold = true;
        sheet.Cell(row, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
    }

    /// <summary>
    /// A heading, a table under it, and a total row summing the columns named — as formulas,
    /// so a figure corrected in Excel carries through. Returns the next free row, one left
    /// blank.
    /// </summary>
    public static int Table(
        IXLWorksheet sheet,
        int row,
        string heading,
        IReadOnlyList<string> captions,
        IReadOnlyList<XLCellValue[]> rows,
        IReadOnlyList<int> summed,
        string empty)
    {
        sheet.Cell(row, 1).Value = heading;
        sheet.Cell(row, 1).Style.Font.Bold = true;
        sheet.Cell(row, 1).Style.Font.FontSize = 12;
        row++;

        if (rows.Count == 0)
        {
            sheet.Cell(row, 1).Value = empty;
            sheet.Cell(row, 1).Style.Font.FontColor = XLColor.Gray;
            return row + 2;
        }

        var head = row;
        for (var i = 0; i < captions.Count; i++)
        {
            sheet.Cell(head, i + 1).Value = captions[i];
        }

        var headRange = sheet.Range(head, 1, head, captions.Count);
        headRange.Style.Font.Bold = true;
        headRange.Style.Fill.BackgroundColor = HeaderFill;
        headRange.Style.Alignment.WrapText = true;
        headRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        headRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(head).Height = 32;

        var first = head + 1;
        foreach (var values in rows)
        {
            row++;
            for (var i = 0; i < values.Length; i++)
            {
                sheet.Cell(row, i + 1).Value = values[i];
            }
        }

        var last = row;
        if (summed.Count > 0)
        {
            row++;
            sheet.Cell(row, 1).Value = "Total · المجموع";
            foreach (var column in summed)
            {
                var letter = sheet.Column(column).ColumnLetter();
                sheet.Cell(row, column).FormulaA1 = $"SUM({letter}{first}:{letter}{last})";
                sheet.Range(first, column, row, column).Style.NumberFormat.Format = "#,##0.###";
            }

            var total = sheet.Range(row, 1, row, captions.Count);
            total.Style.Font.Bold = true;
            total.Style.Fill.BackgroundColor = TotalFill;
        }

        var table = sheet.Range(head, 1, row, captions.Count);
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.InsideBorderColor = Rule;
        return row + 2;
    }

    /// <summary>
    /// The totals' results are saved beside their formulas. Excel works a formula out as it
    /// opens the file, but a phone's preview does not, and would show the totals empty.
    /// </summary>
    public static byte[] Save(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream, new SaveOptions { EvaluateFormulasBeforeSaving = true });
        return stream.ToArray();
    }

    public static string Day(DateOnly day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>A moment on the factory's clock, as the browser that asked keeps it.</summary>
    public static string Clock(DateTimeOffset at, TimeSpan utcOffset) =>
        at.ToOffset(utcOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
}
