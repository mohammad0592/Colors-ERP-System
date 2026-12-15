using System.Globalization;
using ClosedXML.Excel;
using Colors.Application.Features.Quality;

namespace Colors.Infrastructure.Reports;

/// <summary>
/// The Quality Control report as an Excel file (specification section 19.67): the totals,
/// the same by product, and every sample taken on the shift.
/// </summary>
public class QualityShiftReportExcel : IQualityShiftReportExcel
{
    // The sample's own words, as the screen says them rather than as the code does.
    private static readonly Dictionary<string, string> Words = new(StringComparer.Ordinal)
    {
        ["Bad"] = "Bad · سيئ",
        ["Acceptable"] = "Acceptable · مقبول",
        ["Good"] = "Good · جيد",
        ["PureColor"] = "Pure colour · لون نقي",
        ["MixColor"] = "Mixed colour · لون مخلوط",
        ["weight"] = "weight out of range",
        ["cut"] = "bad cut",
        ["solid"] = "not solid",
        ["colour"] = "mixed colour",
    };

    public byte[] Build(QualityShiftReportDto report, TimeSpan utcOffset)
    {
        using var workbook = new XLWorkbook();
        var sheet = ReportSheet.Start(
            workbook, "Quality", "Quality Control report · تقرير مراقبة الجودة",
            26, 22, 14, 10, 18, 12, 14, 20, 20, 24, 30, 20, 30);

        ReportSheet.Pair(sheet, 3, "Date · التاريخ", ReportSheet.Day(report.ProductionDate));
        ReportSheet.Pair(sheet, 4, "Shift · الوردية", $"{report.ShiftName} ({report.Status})");
        ReportSheet.Pair(sheet, 5, "Samples · العينات",
            $"{report.Totals.Samples} — {report.Totals.Passed} passed, {report.Totals.Failed} failed");
        ReportSheet.Pair(sheet, 6, "Pass rate · نسبة النجاح", Rate(report.Totals));

        var row = ReportSheet.Table(
            sheet,
            8,
            "By product · حسب المنتج",
            ["Product\nالمنتج", "Samples\nالعينات", "Passed\nناجحة", "Failed\nراسبة", "Pass rate\nنسبة النجاح"],
            report.Products
                .Select(p => new XLCellValue[] { p.ProductName ?? "—", p.Samples, p.Passed, p.Failed, Rate(p) })
                .ToList(),
            [2, 3, 4],
            "No sample was taken on this shift. · لم تُؤخذ أي عينة في هذه الوردية.");

        if (report.Totals.Samples > 0)
        {
            ReportSheet.Table(
                sheet,
                row,
                "Every sample · كل العينات",
                ["Roll\nالرول", "Product\nالمنتج", "Colour\nاللون", "Sample\nالعينة", "Taken at\nالوقت",
                    "Weight (g)\nالوزن", "Range (g)\nالمدى", "Cut\nالقص", "Solid\nالصلابة", "Colour judged\nحكم اللون",
                    "Result\nالنتيجة", "Taken by\nأخذها", "Note\nملاحظة"],
                report.Rolls
                    .SelectMany(roll => roll.Samples.Select(s => new XLCellValue[]
                    {
                        roll.RollCode,
                        roll.ProductName ?? "—",
                        roll.ColorName,
                        s.SampleNumber,
                        ReportSheet.Clock(s.TakenAt, utcOffset),
                        s.PieceWeight,
                        $"{Number(s.MinPieceWeight)}–{Number(s.MaxPieceWeight)}",
                        Words.GetValueOrDefault(s.Cut, s.Cut),
                        Words.GetValueOrDefault(s.Solid, s.Solid),
                        Words.GetValueOrDefault(s.Colour, s.Colour),
                        s.Passed
                            ? "Passed"
                            : $"Failed: {string.Join(", ", s.Failures.Select(f => Words.GetValueOrDefault(f, f)))}",
                        s.TakenByName,
                        s.Notes ?? string.Empty,
                    }))
                    .ToList(),
                [],
                "—");
        }

        return ReportSheet.Save(workbook);
    }

    private static string Rate(QualityTotalsDto totals) =>
        totals.PassRate is { } rate ? $"{Number(rate)}%" : "—";

    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
