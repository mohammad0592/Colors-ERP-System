using System.Globalization;
using ClosedXML.Excel;
using Colors.Application.Features.Reports;

namespace Colors.Infrastructure.Reports;

/// <summary>The recycler's shift report as an Excel file (specification section 19.68).</summary>
public class RecycleShiftReportExcel : IRecycleShiftReportExcel
{
    public byte[] Build(RecycleShiftReportDto report, TimeSpan utcOffset)
    {
        using var workbook = new XLWorkbook();
        var sheet = ReportSheet.Start(
            workbook, "Recycle", "Recycle shift report · تقرير إعادة التدوير للوردية", 22, 16, 13, 14, 18, 22, 36);

        var row = 3;
        ReportSheet.Pair(sheet, row++, "Date · التاريخ", ReportSheet.Day(report.ProductionDate));
        ReportSheet.Pair(sheet, row++, "Shift · الوردية", $"{report.ShiftName} ({report.Status})");
        ReportSheet.Pair(sheet, row++, "Line · الخط", report.LineName);
        ReportSheet.Pair(sheet, row++, "Operator · المشغّل", report.OperatorName is null
            ? "—"
            : report.OperatorEmployeeNumber is null
                ? report.OperatorName
                : $"{report.OperatorName} ({report.OperatorEmployeeNumber})");
        ReportSheet.Pair(sheet, row++, "Hours · ساعات العمل",
            $"{report.ProductionStartTime ?? "—"} – {report.ProductionEndTime ?? "—"}"
            + (report.DowntimeHours is null ? "" : $", {Number(report.DowntimeHours.Value)} h down")
            + (report.ActualProductionHours is null ? "" : $", {Number(report.ActualProductionHours.Value)} h producing"));
        ReportSheet.Pair(sheet, row++, "Staff & workers · الموظفون والعمال", Names(report.Workers));
        ReportSheet.Pair(sheet, row++, "Trainees · المتدربون", Names(report.Trainees));
        row++;

        row = ReportSheet.Table(
            sheet,
            row,
            "Containers filled · الحاويات المعبأة",
            ["Container\nالحاوية", "Colour\nاللون", "Weight (kg)\nالوزن", "Left in it now\nالمتبقي الآن",
                "Filled at\nوقت التعبئة", "Recorded by\nسجّله", "Notes\nملاحظات"],
            report.Containers
                .Select(c => new XLCellValue[]
                {
                    c.Code.Length == 0 ? "—" : c.Code,
                    c.ColorName ?? "—",
                    c.Weight,
                    c.RemainingWeight is { } left ? left : "—",
                    ReportSheet.Clock(c.RecordedAt, utcOffset),
                    c.RecordedByName,
                    c.Notes ?? string.Empty,
                })
                .ToList(),
            [3],
            "Nothing was recycled on this shift. · لم يُعَد تدوير أي شيء في هذه الوردية.");

        row = ReportSheet.Table(
            sheet,
            row,
            "By colour · حسب اللون",
            ["Colour\nاللون", "Containers\nالحاويات", "Weight (kg)\nالوزن"],
            report.Colours
                .Select(c => new XLCellValue[] { c.ColorName ?? "—", c.Containers, c.Weight })
                .ToList(),
            [2, 3],
            "—");

        if (!string.IsNullOrWhiteSpace(report.Notes))
        {
            sheet.Cell(row, 1).Value = "Shift Report · تقرير الوردية";
            sheet.Cell(row, 1).Style.Font.Bold = true;
            sheet.Cell(row + 1, 1).Value = report.Notes;
            var box = sheet.Range(row + 1, 1, row + 1, 7).Merge();
            box.Style.Alignment.WrapText = true;
            box.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            // Tall enough for all of it: the end of a report cut off is the part nobody reads.
            var lines = report.Notes.Split('\n').Sum(p => Math.Max(1, (int)Math.Ceiling(p.Length / 120d)));
            sheet.Row(row + 1).Height = Math.Min(400, lines * 15);
        }

        return ReportSheet.Save(workbook);
    }

    private static string Names(IReadOnlyList<string> names) => names.Count == 0 ? "—" : string.Join(", ", names);

    private static string Number(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
