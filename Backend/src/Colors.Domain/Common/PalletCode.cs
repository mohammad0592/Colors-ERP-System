using System.Globalization;

namespace Colors.Domain.Common;

/// <summary>
/// A pallet's own code, which is also its barcode and its name on every screen
/// (specification sections 19.26 and 19.42): <c>P030111261758</c> — P, the pallet's number
/// that day, then the date and the 24-hour time it was started. Pallets finished before
/// 19.42 carry the time they were finished instead, and keep it: it is on their labels.
///
/// Made the same way as a bag's code (<see cref="BagCode"/>), with two digits for the
/// number rather than three: the factory finishes a few dozen pallets a day, not hundreds.
/// </summary>
public static class PalletCode
{
    /// <param name="palletNumber">From the day's count of pallets started — 01, 03, 17.</param>
    /// <param name="startedAt">When it was started, in the factory's local time, so 17:58
    /// means the 17:58 on the clock on the wall.</param>
    public static string For(int palletNumber, DateTimeOffset startedAt)
    {
        // Past 99 it simply grows a digit.
        var number = palletNumber.ToString("D2", CultureInfo.InvariantCulture);
        return $"P{number}{startedAt.ToString("ddMMyyHHmm", CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// The pallet's general code: P in front of the code of the bags on it —
    /// <c>PAB500B</c>, <c>PBB</c>. Like the bags' own, it says what kind of pallet it is,
    /// not which one.
    /// </summary>
    public static string General(string bagProductCode) => $"P{bagProductCode}";
}
