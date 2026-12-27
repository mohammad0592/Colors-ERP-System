using System.Globalization;

namespace Colors.Domain.Common;

/// <summary>
/// A recycled container's own code, which is also its barcode (specification section 19.48):
/// <c>C030712261430</c> — C, the container's number that day, then the date and the 24-hour
/// time it was recorded. Made the same way as a pallet's (<see cref="PalletCode"/>), so the
/// floor reads all three kinds of code alike: B a bag, P a pallet, C a container.
/// </summary>
public static class ContainerCode
{
    /// <param name="containerNumber">From the day's count of containers — 01, 03, 17.</param>
    /// <param name="recordedAt">When it was recorded, in the factory's local time.</param>
    public static string For(int containerNumber, DateTimeOffset recordedAt)
    {
        // Past 99 it simply grows a digit.
        var number = containerNumber.ToString("D2", CultureInfo.InvariantCulture);
        return $"C{number}{recordedAt.ToString("ddMMyyHHmm", CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// The factory's day the container was recorded on, read back from its code. The server
    /// keeps UTC, which is still yesterday for the first hours of the factory's day.
    /// </summary>
    public static DateOnly? DayOf(string? code) =>
        code is { Length: > 10 }
        && DateTime.TryParseExact(
            code[^10..], "ddMMyyHHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? DateOnly.FromDateTime(at)
            : null;
}
