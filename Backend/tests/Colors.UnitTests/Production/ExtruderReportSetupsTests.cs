using ClosedXML.Excel;
using Colors.Application.Features.Reports;
using Colors.Application.Features.ShiftReports;
using Colors.Infrastructure.Reports;

namespace Colors.UnitTests.Production;

/// <summary>How the machine was set, in the extruder report's Excel file (specification section 19.80).</summary>
public class ExtruderReportSetupsTests
{
    private static List<string> TextOf(ExtruderSettingsDto? settings, IReadOnlyList<ExtruderReportSetupDto> setups)
    {
        var report = new ExtruderShiftReportDto(
            1, new DateOnly(2027, 1, 2), "A", "Open", "Extruder", null, null, null, null, null, null,
            [], [], null, [], [], 0, 0, 0, 0, 0, 0m, 0m, [], [], settings, setups);
        using var book = new XLWorkbook(new MemoryStream(
            new ExtruderShiftReportExcel().Build(report, TimeSpan.FromHours(2))));
        return book.Worksheet(1).CellsUsed().Select(cell => cell.GetString()).ToList();
    }

    [Fact]
    public void Each_setting_is_listed_with_the_rolls_made_under_it()
    {
        var at = new DateTimeOffset(2027, 1, 2, 6, 30, 0, TimeSpan.Zero);
        var text = TextOf(null,
        [
            new ExtruderReportSetupDto(at, 1, "Normal", "Standard", 120m, 185.5m, 42m, 18m, [1, 2]),
            new ExtruderReportSetupDto(at.AddHours(2), 2, "Absorbent", "Slow", 95m, 178m, 30m, 14.25m, []),
        ]);

        Assert.Contains("1 Normal · Standard", text);
        Assert.Contains("08:30", text);
        Assert.Contains("01, 02", text);
        Assert.Contains("2 Absorbent · Slow", text);
        Assert.Contains("14.25", text);
        // The row at the top is for a shift with one set of figures only.
        Assert.DoesNotContain("Pressure · الضغط", text);
    }

    [Fact]
    public void A_shift_worked_before_presets_shows_its_one_set_of_figures()
    {
        var text = TextOf(new ExtruderSettingsDto(120m, 185.5m, 42m, 18m), []);

        Assert.Contains("Pressure · الضغط", text);
        Assert.Contains("185.5", text);
        Assert.DoesNotContain("Machine settings · إعدادات الماكينة", text);
    }
}
