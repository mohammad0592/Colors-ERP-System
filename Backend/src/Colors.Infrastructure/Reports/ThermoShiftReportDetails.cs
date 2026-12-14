using System.Globalization;
using ClosedXML.Excel;
using Colors.Application.Features.Reports;

namespace Colors.Infrastructure.Reports;

/// <summary>
/// The second sheet of the thermoforming export: everything the report shows on the
/// website, section by section, that the factory's paper form has no box for (specification
/// section 19.58).
///
/// The form on the first sheet is the paper the factory prints and files, and it stays as
/// it is. But it was drawn before the system knew why a roll was left unfinished, which
/// shift a pallet was carried to, who closed a pallet short, or what packing came back —
/// so a manager who opened the file found less than the screen had told him. This sheet
/// is the screen, in rows: the same sections, the same columns, in English and Arabic.
/// </summary>
internal static class ThermoShiftReportDetails
{
    private const string SheetName = "Details · التفاصيل";

    // The screen's own colours, near enough: headings in the brand blue, totals on grey.
    private static readonly XLColor HeadFill = XLColor.FromHtml("#E8EEF8");
    private static readonly XLColor TotalFill = XLColor.FromHtml("#F3F4F6");
    private static readonly XLColor Title = XLColor.FromHtml("#1E3A8A");

    public static void Add(XLWorkbook workbook, ThermoShiftReportDto report, TimeSpan utcOffset)
    {
        var sheet = workbook.Worksheets.Add(SheetName);
        var row = 1;

        sheet.Cell(row, 1).Value =
            $"{report.LineName} · Shift {report.ShiftName} · {report.ProductionDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
        sheet.Cell(row, 1).Style.Font.Bold = true;
        sheet.Cell(row, 1).Style.Font.FontSize = 14;
        sheet.Cell(row, 1).Style.Font.FontColor = Title;
        row++;
        sheet.Cell(row, 1).Value = report.Status;
        row += 2;

        row = Figures(sheet, report, row);
        row = CarriedAcross(sheet, report, row);
        row = Rolls(sheet, report, row);
        row = Yield(sheet, report, row);
        row = Pallets(sheet, report, row);
        row = ClosedNotFull(sheet, report, row, utcOffset);
        row = Packaging(sheet, report, row);
        Notes(sheet, report, row);

        sheet.Columns().AdjustToContents(1, 1000, 8, 60);
        // The notes and the long lines of the "unfinished" list wrap in the first column
        // rather than stretching it across the page.
        sheet.Column(1).Width = Math.Min(sheet.Column(1).Width, 34);
    }

    /// <summary>The four figures at the top of the screen, and the people on the line.</summary>
    private static int Figures(IXLWorksheet sheet, ThermoShiftReportDto report, int row)
    {
        row = Section(sheet, row, "Shift", "الوردية");

        Pair(sheet, row++, "Operator · المشغّل",
            report.OperatorName is null
                ? "—"
                : $"{report.OperatorName} ({report.OperatorEmployeeNumber ?? "not set"})");
        Pair(sheet, row++, "Production hours · ساعات الإنتاج",
            $"{report.ProductionStartTime ?? "—"} – {report.ProductionEndTime ?? "—"}");
        Pair(sheet, row++, "Down (h) · توقف", Number(report.DowntimeHours));
        Pair(sheet, row++, "Actually producing (h) · إنتاج فعلي", Number(report.ActualProductionHours));
        Pair(sheet, row++, "Electricity used (kWh) · الكهرباء", Number(report.ElectricityUsed));
        Pair(sheet, row++, "Meter at start · العداد في البداية", Number(report.ElectricityStartMeter));
        Pair(sheet, row++, "Meter at end · العداد في النهاية", Number(report.ElectricityEndMeter));
        Pair(sheet, row++, "Speed · السرعة", report.MachineSpeed is null ? "—" : report.MachineSpeed.Value);
        Pair(sheet, row++, "Feed (mm) · التغذية", report.FeedDistanceMm is null ? "—" : report.FeedDistanceMm.Value);
        Pair(sheet, row++, "Cycle (s) · الدورة", Number(report.CycleTimeSeconds));
        Pair(sheet, row++, "Staff & workers · الموظفون والعمال",
            report.Workers.Count == 0 ? "—" : string.Join(", ", report.Workers));
        Pair(sheet, row++, "Trainees · المتدربون",
            report.Trainees.Count == 0 ? "—" : string.Join(", ", report.Trainees));

        return row + 1;
    }

    /// <summary>What the shift left unfinished, or took on from the one before (19.51).</summary>
    private static int CarriedAcross(IXLWorksheet sheet, ThermoShiftReportDto report, int row)
    {
        var lines = new List<string>();
        foreach (var roll in report.Rolls.Where(r => r.CarriedToShift is not null || r.StillForming))
        {
            var what = roll.CarriedToShift is not null
                ? $"was still forming at the end of the shift — carried to shift {roll.CarriedToShift}"
                : "is still in the thermo";
            var bags = roll.BagCount is null ? "" : $" · {roll.BagCount} bags counted on this shift";
            lines.Add($"Roll {roll.RollCode} {what}{bags}");
        }

        foreach (var roll in report.Rolls.Where(r => r.CarriedFromShift is not null))
        {
            lines.Add($"Roll {roll.RollCode} was carried in, still forming, from shift {roll.CarriedFromShift}");
        }

        foreach (var pallet in report.Pallets.Where(p => p.CarriedToShift is not null || p.StillBeingBuilt))
        {
            var what = pallet.CarriedToShift is not null
                ? $"was still being built at the end of the shift — carried to shift {pallet.CarriedToShift}"
                : "was still being built when the shift ended";
            lines.Add($"Pallet {pallet.Barcode} {what} · {pallet.BagsThisShift} bags put on it this shift");
        }

        foreach (var pallet in report.Pallets.Where(p => p.CarriedFromShift is not null))
        {
            lines.Add($"Pallet {pallet.Barcode} was started on shift {pallet.CarriedFromShift}");
        }

        if (lines.Count == 0)
        {
            return row;
        }

        row = Section(sheet, row, "Unfinished at the change of shift", "غير منتهٍ عند تبديل الوردية");
        foreach (var line in lines)
        {
            sheet.Cell(row++, 1).Value = line;
        }

        var note = sheet.Cell(row++, 1);
        note.Value = "Each shift shows only its own part: the bags counted and put on pallets during it. "
            + "A roll is weighed, and its scrap worked out, on the shift it finishes on.";
        note.Style.Font.Italic = true;
        note.Style.Font.FontColor = XLColor.Gray;

        return row + 1;
    }

    private static int Rolls(IXLWorksheet sheet, ThermoShiftReportDto report, int row)
    {
        row = Section(sheet, row, "Rolls formed", "الرولات المشكّلة");
        if (report.Rolls.Count == 0)
        {
            sheet.Cell(row, 1).Value = "No roll was formed on this shift. · لم يُشكَّل أي رول في هذه الوردية.";
            return row + 2;
        }

        row = Head(sheet, row,
            "Roll · الرول", "Colour · اللون", "Marks · ملاحظات", "Bags from the whole roll · أكياس الرول كله",
            "Weight (kg) · الوزن", "Length · الطول", "Thickness · السماكة", "Time (min) · الزمن",
            "Product · المنتج", "Bags · الأكياس", "Plates · الصحون", "Plate (g) · الصحن",
            "Absorbency % · الامتصاص", "Bag (kg) · الكيس", "Recycled % · المعاد تدويره",
            "Made on shift · وردية الصنع", "Scrap (kg) · الفاقد");

        foreach (var roll in report.Rolls)
        {
            sheet.Cell(row, 1).Value = roll.RollCode;
            sheet.Cell(row, 2).Value = roll.ColorName;
            sheet.Cell(row, 3).Value = RollMarks(roll);
            sheet.Cell(row, 4).Value = roll.RunBagCount is null ? Blank.Value : roll.RunBagCount.Value;
            sheet.Cell(row, 5).Value = Number(roll.RollWeight);
            sheet.Cell(row, 6).Value = Number(roll.RollLength);
            sheet.Cell(row, 7).Value = Number(roll.AverageThickness);
            sheet.Cell(row, 8).Value = roll.TotalTimeMinutes is null ? "—" : roll.TotalTimeMinutes.Value;
            sheet.Cell(row, 9).Value = roll.ProductName ?? "—";

            if (roll.BagCount is null)
            {
                // As on the screen: one cell across the counted figures, not a run of zeros.
                sheet.Cell(row, 10).Value = "not counted yet · لم يُعدّ بعد";
                sheet.Range(row, 10, row, 15).Merge().Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }
            else
            {
                sheet.Cell(row, 10).Value = roll.BagCount.Value;
                sheet.Cell(row, 11).Value = roll.PieceCount is null ? "—" : roll.PieceCount.Value;
                sheet.Cell(row, 12).Value = Number(roll.PieceWeight);
                sheet.Cell(row, 13).Value = roll.IsAbsorbent ? Number(roll.AbsorbentPercentage) : "—";
                sheet.Cell(row, 14).Value = Number(roll.BagWeight);
                sheet.Cell(row, 15).Value = Number(roll.RecycledPercentage);
            }

            sheet.Cell(row, 16).Value = roll.RollShiftName;
            sheet.Cell(row, 17).Value = Number(roll.ScrapWeight);
            Lines(sheet, row, 17);
            row++;
        }

        var counted = report.Rolls.Where(r => r.BagCount is not null).ToList();
        sheet.Cell(row, 1).Value = "Total · المجموع";
        sheet.Cell(row, 5).Value = report.TotalRollWeight;
        sheet.Cell(row, 10).Value = report.TotalBagCount;
        sheet.Cell(row, 11).Value = report.TotalPieceCount;
        sheet.Cell(row, 17).Value = counted.Count == 0
            ? "—"
            : Math.Round(counted.Sum(r => r.ScrapWeight ?? 0), 3);
        Totals(sheet, row, 17);

        return row + 2;
    }

    /// <summary>The badges beside a roll on the screen, in words.</summary>
    private static string RollMarks(ThermoReportRollDto roll)
    {
        var marks = new List<string>();
        if (roll.LeftUnfinished)
        {
            marks.Add(roll.UnfinishedReason is null
                ? "Not finished · لم يكتمل"
                : $"Not finished · لم يكتمل: {roll.UnfinishedReason}");
        }

        if (roll.WorkedBefore)
        {
            marks.Add("Worked twice · شُغّل مرتين");
        }

        if (roll.CarriedToShift is not null)
        {
            marks.Add($"Carried to · نُقل إلى {roll.CarriedToShift}");
        }
        else if (roll.StillForming)
        {
            marks.Add("Still forming · لا يزال يُشكَّل");
        }

        if (roll.CarriedFromShift is not null)
        {
            marks.Add($"Carried from · نُقل من {roll.CarriedFromShift}");
        }

        return string.Join("; ", marks);
    }

    private static int Yield(IXLWorksheet sheet, ThermoShiftReportDto report, int row)
    {
        if (report.Products.Count == 0)
        {
            return row;
        }

        row = Section(sheet, row, "Yield by product", "المردود حسب المنتج");
        row = Head(sheet, row,
            "Product · المنتج", "Code · الرمز", "Rolls used (kg) · الرولات المستخدمة", "Plates · الصحون",
            "Product (kg) · المنتج", "Scrap (kg) · الفاقد", "Loss % · نسبة الفاقد");

        foreach (var product in report.Products)
        {
            sheet.Cell(row, 1).Value = product.ProductName;
            sheet.Cell(row, 2).Value = product.ProductCode;
            sheet.Cell(row, 3).Value = product.RollWeight;
            sheet.Cell(row, 4).Value = product.PieceCount;
            sheet.Cell(row, 5).Value = product.ProductWeight;
            sheet.Cell(row, 6).Value = product.ScrapWeight;
            if (product.ScrapPercentage is null)
            {
                sheet.Cell(row, 7).Value = "—";
            }
            else
            {
                sheet.Cell(row, 7).Value = product.ScrapPercentage.Value / 100m;
                sheet.Cell(row, 7).Style.NumberFormat.Format = "0.##%";
            }

            Lines(sheet, row, 7);
            row++;
        }

        return row + 1;
    }

    private static int Pallets(IXLWorksheet sheet, ThermoShiftReportDto report, int row)
    {
        row = Section(sheet, row, "Pallets built", "المشاتيح المنتجة");
        if (report.Pallets.Count == 0)
        {
            sheet.Cell(row, 1).Value = "No pallet was built on this shift. · لم يُبنَ أي مشتاح في هذه الوردية.";
            return row + 2;
        }

        row = Head(sheet, row,
            "Pallet · المشتاح", "Marks · ملاحظات", "Product · المنتج", "Colour · اللون",
            "Bags this shift · أكياس هذه الوردية", "Plates · الصحون", "On the pallet · على المشتاح",
            "Status · الحالة", "From rolls · من الرولات");

        foreach (var pallet in report.Pallets)
        {
            var marks = new List<string>();
            if (pallet.CarriedFromShift is not null)
            {
                marks.Add($"Carried from · نُقل من {pallet.CarriedFromShift}");
            }

            if (pallet.CarriedToShift is not null)
            {
                marks.Add($"Carried to · نُقل إلى {pallet.CarriedToShift}");
            }
            else if (pallet.StillBeingBuilt)
            {
                marks.Add("Still being built · لا يزال يُبنى");
            }

            if (pallet.ClosedNotFull)
            {
                marks.Add("Closed not full · أُغلق غير ممتلئ");
            }

            sheet.Cell(row, 1).Value = pallet.Barcode;
            sheet.Cell(row, 2).Value = string.Join("; ", marks);
            sheet.Cell(row, 3).Value = pallet.ProductName ?? "—";
            sheet.Cell(row, 4).Value = pallet.ColorName ?? "—";
            sheet.Cell(row, 5).Value = pallet.BagsThisShift;
            sheet.Cell(row, 6).Value = pallet.PiecesThisShift is null ? "—" : pallet.PiecesThisShift.Value;
            sheet.Cell(row, 7).Value = pallet.BagCount;
            sheet.Cell(row, 8).Value = pallet.Status;
            sheet.Cell(row, 9).Value = pallet.RollCodes.Count == 0 ? "—" : string.Join(", ", pallet.RollCodes);
            Lines(sheet, row, 9);
            row++;
        }

        sheet.Cell(row, 1).Value = report.Pallets.Count;
        sheet.Cell(row, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        sheet.Cell(row, 5).Value = report.Pallets.Sum(p => p.BagsThisShift);
        sheet.Cell(row, 6).Value = report.Pallets.Sum(p => p.PiecesThisShift ?? 0);
        Totals(sheet, row, 9);

        return row + 2;
    }

    /// <summary>Closed short of full (section 19.21): which, how full, who and when.</summary>
    private static int ClosedNotFull(IXLWorksheet sheet, ThermoShiftReportDto report, int row, TimeSpan utcOffset)
    {
        var closed = report.Pallets.Where(p => p.ClosedNotFull).ToList();
        if (closed.Count == 0)
        {
            return row;
        }

        row = Section(sheet, row, "Pallets closed not full", "مشاتيح أُغلقت غير ممتلئة");
        row = Head(sheet, row,
            "Pallet · المشتاح", "Product · المنتج", "On the pallet · على المشتاح",
            "Closed by · أغلقه", "Closed at · وقت الإغلاق");

        foreach (var pallet in closed)
        {
            sheet.Cell(row, 1).Value = pallet.Barcode;
            sheet.Cell(row, 2).Value = $"{pallet.ProductName ?? "—"} {pallet.ColorName ?? ""}".Trim();
            sheet.Cell(row, 3).Value = pallet.BagCount;
            sheet.Cell(row, 4).Value = pallet.ClosedByName ?? "—";
            // The factory's clock, as the browser that asked for the file keeps it.
            sheet.Cell(row, 5).Value = pallet.ClosedAt is null
                ? "—"
                : pallet.ClosedAt.Value.ToOffset(utcOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            Lines(sheet, row, 5);
            row++;
        }

        return row + 1;
    }

    /// <summary>
    /// What Inventory Manager - P issued the line this shift (19.38): every material, with
    /// what came back — the form has room for six, and only for what was used.
    /// </summary>
    private static int Packaging(IXLWorksheet sheet, ThermoShiftReportDto report, int row)
    {
        row = Section(sheet, row, "Packing issued", "مواد التغليف المصروفة");
        if (!report.PackingIssued)
        {
            sheet.Cell(row, 1).Value =
                "No packing was issued to this line this shift. · لم تُصرف مواد تغليف لهذا الخط في هذه الوردية.";
            return row + 2;
        }

        row = Head(sheet, row, "Material · المادة", "Out · الصادر", "Back · المرتجع", "Used · المستهلك");

        foreach (var line in report.Packaging)
        {
            // Bags are kept in kilograms and count in pieces; the rest count in their own
            // unit. A ticket from before both were kept shows its plain quantity (19.39).
            var pieces = line.UnitSymbol == "kg" ? "pcs" : line.UnitSymbol;
            string Shown(decimal? count, decimal? weight, decimal quantity)
            {
                if (count is null && weight is null)
                {
                    return $"{Plain(quantity)} {line.UnitSymbol}";
                }

                var parts = new List<string>();
                if (count is not null)
                {
                    parts.Add($"{Plain(count.Value)} {pieces}");
                }

                if (weight is not null)
                {
                    parts.Add($"{Plain(weight.Value)} kg");
                }

                return string.Join(" · ", parts);
            }

            sheet.Cell(row, 1).Value = line.MaterialName;
            sheet.Cell(row, 2).Value = Shown(line.IssuedCount, line.IssuedWeight, line.Issued);
            sheet.Cell(row, 3).Value = Shown(line.ReturnedCount, line.ReturnedWeight, line.Returned);
            sheet.Cell(row, 4).Value = Shown(line.UsedCount, line.UsedWeight, line.Used);
            sheet.Range(row, 2, row, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            Lines(sheet, row, 4);
            row++;
        }

        return row + 1;
    }

    /// <summary>The line's shift report, written on its shift configuration (19.36).</summary>
    private static void Notes(IXLWorksheet sheet, ThermoShiftReportDto report, int row)
    {
        if (report.Notes is null)
        {
            return;
        }

        row = Section(sheet, row, "Shift Report", "تقرير الوردية");
        var cell = sheet.Cell(row, 1);
        cell.Value = report.Notes;
        var box = sheet.Range(row, 1, row, 9).Merge();
        box.Style.Alignment.WrapText = true;
        box.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        var lines = report.Notes.Split('\n').Sum(p => Math.Max(1, (int)Math.Ceiling(p.Length / 110d)));
        sheet.Row(row).Height = Math.Max(15, lines * 15);
    }

    // ---------- the look of it ----------

    private static int Section(IXLWorksheet sheet, int row, string english, string arabic)
    {
        var cell = sheet.Cell(row, 1);
        cell.Value = $"{english} · {arabic}";
        cell.Style.Font.Bold = true;
        cell.Style.Font.FontSize = 12;
        cell.Style.Font.FontColor = Title;
        return row + 1;
    }

    private static int Head(IXLWorksheet sheet, int row, params string[] labels)
    {
        for (var i = 0; i < labels.Length; i++)
        {
            sheet.Cell(row, i + 1).Value = labels[i];
        }

        var range = sheet.Range(row, 1, row, labels.Length);
        range.Style.Font.Bold = true;
        range.Style.Fill.BackgroundColor = HeadFill;
        range.Style.Alignment.WrapText = true;
        range.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        sheet.Row(row).Height = 32;
        return row + 1;
    }

    private static void Lines(IXLWorksheet sheet, int row, int lastColumn)
    {
        var range = sheet.Range(row, 1, row, lastColumn);
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
    }

    private static void Totals(IXLWorksheet sheet, int row, int lastColumn)
    {
        var range = sheet.Range(row, 1, row, lastColumn);
        range.Style.Font.Bold = true;
        range.Style.Fill.BackgroundColor = TotalFill;
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
    }

    private static void Pair(IXLWorksheet sheet, int row, string label, XLCellValue value)
    {
        sheet.Cell(row, 1).Value = label;
        sheet.Cell(row, 1).Style.Font.FontColor = XLColor.Gray;
        sheet.Cell(row, 2).Value = value;
        sheet.Cell(row, 2).Style.Font.Bold = true;
        sheet.Cell(row, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
    }

    /// <summary>A figure, or the screen's dash where there is none.</summary>
    private static XLCellValue Number(decimal? value) =>
        value is null ? "—" : value.Value;

    private static string Plain(decimal value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);
}
