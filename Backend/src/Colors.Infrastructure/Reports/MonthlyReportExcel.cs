using System.Globalization;
using ClosedXML.Excel;
using Colors.Application.Features.Reports;

namespace Colors.Infrastructure.Reports;

/// <summary>
/// The monthly report as an Excel file (specification section 19.69): the rolls, the bags
/// and the pallets, one table each, as the screen shows them. The filters are written at the
/// top, so a file of one colour cannot be read later as the whole month's.
/// </summary>
public class MonthlyReportExcel : IMonthlyReportExcel
{
    public byte[] Build(MonthlyReportDto report)
    {
        using var workbook = new XLWorkbook();
        var sheet = ReportSheet.Start(workbook, "Month", "Monthly report · التقرير الشهري", 18, 26, 18, 20, 12, 16, 14);

        string Chosen(int? id, IReadOnlyList<MonthlyReportOptionDto> options) =>
            id is null ? "All · الكل" : options.FirstOrDefault(o => o.Id == id)?.Name ?? "—";

        ReportSheet.Pair(sheet, 3, "Month · الشهر", report.Month.ToString("MM/yyyy", CultureInfo.InvariantCulture));
        ReportSheet.Pair(sheet, 4, "Category · الفئة",
            report.Filter.Kind is { } kind ? Heading(kind) : "All · الكل");
        ReportSheet.Pair(sheet, 5, "Type · الصنف", Chosen(report.Filter.TypeId, report.Types));
        ReportSheet.Pair(sheet, 6, "Colour · اللون", Chosen(report.Filter.ColorId, report.Colours));

        var row = 8;
        foreach (var section in report.Sections)
        {
            // Only rolls can wait to be weighed, so only they have the last column.
            var rolls = section.Kind == MonthlyKind.Roll;
            List<string> captions =
            [
                "General code\nالرمز العام", "Product\nالمنتج", "Type\nالصنف", "Colour\nاللون",
                "Count\nالعدد", "Weight (kg)\nالوزن",
            ];
            if (rolls)
            {
                captions.Add("Not weighed yet\nلم توزن بعد");
            }

            row = ReportSheet.Table(
                sheet,
                row,
                Heading(section.Kind),
                captions,
                section.Rows
                    .Select(r =>
                    {
                        List<XLCellValue> cells =
                            [r.Code ?? "No code · بلا رمز", r.ProductName ?? "—", r.TypeName, r.ColorName, r.Count, r.Weight];
                        if (rolls)
                        {
                            cells.Add(r.Unweighed);
                        }

                        return cells.ToArray();
                    })
                    .ToList(),
                rolls ? [5, 6, 7] : [5, 6],
                "Nothing was made this month. · لم يُصنع شيء هذا الشهر.");
        }

        return ReportSheet.Save(workbook);
    }

    private static string Heading(MonthlyKind kind) => kind switch
    {
        MonthlyKind.Roll => "Rolls · الرولات",
        MonthlyKind.Bag => "Bags · الأكياس",
        _ => "Pallets · المشاتيح",
    };
}
