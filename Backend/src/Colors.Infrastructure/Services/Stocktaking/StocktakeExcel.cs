using ClosedXML.Excel;
using Colors.Application.Features.Stocktaking;
using Colors.Domain.Entities.Stocktaking;

namespace Colors.Infrastructure.Services.Stocktaking;

/// <summary>
/// A stocktake's differences as a spreadsheet (section 19.66): the review while it is being
/// counted, its changes once applied. One row a roll, bag or pallet, grouped as the screen
/// groups them, so the warehouse can be walked again with the list in hand.
/// </summary>
internal static class StocktakeExcel
{
    public static byte[] Build(Stocktake stocktake, IReadOnlyList<StocktakeReviewLineDto> lines)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add($"Stocktake {stocktake.Number}");

        sheet.Cell(1, 1).Value = $"Stocktake {stocktake.Number} · {stocktake.Status} · opened {stocktake.OpenedAt:dd/MM/yyyy HH:mm} UTC";
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 13;

        // Read away from the screen: a list with no rolls in it must not say every roll was there.
        var counted = new List<string>();
        if (stocktake.CountsRolls)
        {
            counted.Add("Rolls · الرولات");
        }

        if (stocktake.CountsBagsAndPallets)
        {
            counted.Add("Bags and pallets · الأكياس والمشاتيح");
        }

        if (stocktake.CountsRecycle)
        {
            counted.Add("Recycle · المعاد تدويره");
        }

        sheet.Cell(2, 1).Value = $"Counted: {string.Join(", ", counted)}";

        string[] head = ["Group · المجموعة", "Kind · النوع", "Code · الرمز", "What it is · الوصف", "Was · كان", "Now · أصبح", "Applies · يُطبّق"];
        for (var i = 0; i < head.Length; i++)
        {
            sheet.Cell(3, i + 1).Value = head[i];
        }

        var header = sheet.Range(3, 1, 3, head.Length);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF8");

        var row = 4;
        foreach (var line in lines)
        {
            sheet.Cell(row, 1).Value = line.Group;
            sheet.Cell(row, 2).Value = line.Kind;
            sheet.Cell(row, 3).Value = line.Code;
            sheet.Cell(row, 4).Value = line.Description;
            sheet.Cell(row, 5).Value = line.Was;
            sheet.Cell(row, 6).Value = line.Now;
            sheet.Cell(row, 7).Value = line.CanApply ? "Yes" : "No";
            row++;
        }

        if (lines.Count == 0)
        {
            sheet.Cell(row, 1).Value = "No differences — what was counted matches the system.";
        }

        var table = sheet.Range(3, 1, Math.Max(row - 1, 3), head.Length);
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        sheet.SheetView.FreezeRows(3);
        sheet.Columns().AdjustToContents(3, Math.Max(row, 4), 8, 60);

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }
}
