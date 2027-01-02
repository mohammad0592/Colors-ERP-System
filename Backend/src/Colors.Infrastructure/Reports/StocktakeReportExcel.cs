using System.Globalization;
using ClosedXML.Excel;
using Colors.Application.Features.Reports;

namespace Colors.Infrastructure.Reports;

/// <summary>
/// The stocktake report as an Excel file (specification section 19.84): the figures, the
/// rolls by kind, and then the rolls themselves, as the screen shows them. The filters are
/// written at the top, so a file of one colour cannot be read later as the whole count.
/// </summary>
public class StocktakeReportExcel : IStocktakeReportExcel
{
    public byte[] Build(StocktakeReportDto report, TimeSpan utcOffset)
    {
        using var workbook = new XLWorkbook();
        var sheet = ReportSheet.Start(
            workbook, "Stocktake", "Stocktake report — rolls · تقرير الجرد — الرولات",
            26, 14, 14, 14, 14, 12, 12, 12, 12, 12, 12, 20, 18, 20, 18, 16, 30);

        string Chosen(int? id, IReadOnlyList<MonthlyReportOptionDto> options) =>
            id is null ? "All · الكل" : options.FirstOrDefault(o => o.Id == id)?.Name ?? "—";

        ReportSheet.Pair(sheet, 3, "Stocktake · الجرد", report.Number);
        ReportSheet.Pair(sheet, 4, "Opened · فُتح",
            $"{ReportSheet.Clock(report.OpenedAt, utcOffset)} — {report.OpenedByName}");
        ReportSheet.Pair(sheet, 5, "Applied · طُبّق",
            $"{ReportSheet.Clock(report.AppliedAt, utcOffset)} — {report.AppliedByName}");
        ReportSheet.Pair(sheet, 6, "Show · عرض", report.Filter.Part is { } part ? Heading(part) : "All · الكل");
        ReportSheet.Pair(sheet, 7, "Type · الصنف", Chosen(report.Filter.TypeId, report.Types));
        ReportSheet.Pair(sheet, 8, "Colour · اللون", Chosen(report.Filter.ColorId, report.Colours));

        static XLCellValue[] Figures(string name, StocktakeReportAmountDto amount) =>
            [name, amount.Rolls, amount.Weight, amount.Length, amount.Unweighed];

        var row = ReportSheet.Table(
            sheet, 10, "The inventory · المخزون",
            ["", "Rolls\nالرولات", "Weight (kg)\nالوزن", "Length\nالطول", "Not weighed yet\nلم توزن بعد"],
            [
                Figures("Before · قبل الجرد", report.Before),
                Figures("Taken out · أُخرج", report.TakenOut),
                Figures("Put back · أُعيد", report.PutBack),
                Figures("Stayed · بقي", report.Stayed),
            ],
            // Not a column to add up: the last line is already the sum of the others.
            [],
            string.Empty);

        row = ReportSheet.Table(
            sheet, row, "By kind · حسب النوع",
            [
                "General code\nالرمز العام", "Type\nالصنف", "Colour\nاللون",
                "Before\nقبل الجرد", "kg\nكغم", "Taken out\nأُخرج", "kg\nكغم",
                "Put back\nأُعيد", "kg\nكغم", "Stayed\nبقي", "kg\nكغم",
            ],
            report.Kinds
                .Select(k => new XLCellValue[]
                {
                    k.Code ?? "No code · بلا رمز", k.TypeName, k.ColorName,
                    k.Before.Rolls, k.Before.Weight, k.TakenOut.Rolls, k.TakenOut.Weight,
                    k.PutBack.Rolls, k.PutBack.Weight, k.Stayed.Rolls, k.Stayed.Weight,
                })
                .ToList(),
            [4, 5, 6, 7, 8, 9, 10, 11],
            "No rolls. · لا رولات.");

        foreach (var section in report.Sections)
        {
            row = ReportSheet.Table(
                sheet, row, $"{Heading(section.Part)} ({section.Rolls.Count.ToString(CultureInfo.InvariantCulture)})",
                [
                    "Roll code\nرمز الرول", "General code\nالرمز العام", "Recipe\nالوصفة", "Type\nالصنف", "Colour\nاللون",
                    "Made on\nتاريخ الإنتاج", "Shift\nالوردية", "Weight (kg)\nالوزن", "Length\nالطول",
                    "Plate weight\nوزن الصحن", "Avg thickness\nمتوسط السماكة", "Absorbency %\nالامتصاص",
                    "Result\nالنتيجة", "Counted by\nعدّه", "Counted at\nوقت العد", "Status now\nالحالة الآن", "Notes\nملاحظات",
                ],
                section.Rolls
                    .Select(r => new XLCellValue[]
                    {
                        r.RollCode, r.GeneralCode ?? "—", r.RecipeNumber, r.TypeName, r.ColorName,
                        ReportSheet.Day(r.ProductionDate), r.ShiftName,
                        Number(r.Weight), Number(r.Length), Number(r.PlateWeight), Number(r.AverageThickness),
                        Number(r.AbsorbencyPercentage),
                        Outcome(r), r.CountedByName ?? "—",
                        r.CountedAt is { } at ? ReportSheet.Clock(at, utcOffset) : "—",
                        Status(r.StatusNow), r.Notes ?? string.Empty,
                    })
                    .ToList(),
                [8, 9],
                "No rolls. · لا رولات.");
        }

        return ReportSheet.Save(workbook);
    }

    private static XLCellValue Number(decimal? value) => value is { } number ? number : Blank.Value;

    private static string Heading(StocktakeReportPart part) => part switch
    {
        StocktakeReportPart.TakenOut => "Taken out of the inventory · أُخرجت من المخزون",
        StocktakeReportPart.Stayed => "Stayed in the inventory · بقيت في المخزون",
        _ => "Scanned, not in the inventory · مُسحت وليست في المخزون",
    };

    private static string Outcome(StocktakeReportRollDto roll)
    {
        var outcome = roll.Result switch
        {
            "Counted" => "Counted · تم عدّه",
            "PutBack" => "Put back · أُعيد",
            "NotCounted" => "Not counted · لم يُعدّ",
            "TakenOut" => "Written off · شُطب",
            _ => "Not changed · لم يتغير",
        };
        return roll.Was switch
        {
            "InStock" => outcome,
            "PartUsed" => $"{outcome} — part used",
            // The word the screens have for a roll that has been formed.
            "Formed" => $"{outcome} — was Processed",
            _ => $"{outcome} — was {Words(roll.Was)}",
        };
    }

    private static string Status(string status) => status switch
    {
        "Processed" => "Processed · مُستهلك",
        "Available" => "Available · متاح",
        _ => Words(status),
    };

    /// <summary>"WrittenOff" as somebody would write it.</summary>
    private static string Words(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? $" {char.ToLowerInvariant(c)}" : $"{c}"));
}
