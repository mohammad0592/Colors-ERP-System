using System.Globalization;
using System.Text;

namespace Colors.Application.Common.Models;

/// <summary>
/// Which page of a list to send (specification section 19.41).
///
/// Lists that keep growing — tickets, pallets, movements, the audit log — are sent a page
/// at a time and the screen asks for the next as it is scrolled to. <see cref="After"/> is
/// the cursor the previous page ended with: "the rows after this one", rather than a page
/// number. A page number counts rows from the top, so a row added while someone scrolls
/// pushes everything down one and the next page repeats a row; a cursor names the last
/// row seen, and new rows above it change nothing below.
/// </summary>
public sealed record PageRequest(string? After = null, int Size = PageRequest.DefaultSize)
{
    /// <summary>Fills a tablet or laptop screen with a little to spare.</summary>
    public const int DefaultSize = 30;

    /// <summary>So no request can ask for the whole table at once.</summary>
    public const int MaxSize = 100;

    /// <summary>The size asked for, kept within what the server will send.</summary>
    public int Take => Size <= 0 ? DefaultSize : Math.Min(Size, MaxSize);
}

/// <summary>
/// One page of a list. <see cref="Next"/> is the cursor to ask for the page after it, or
/// null when this page ends the list. <see cref="Total"/> counts every row the filters
/// match, not just this page — so a screen can say "30 of 812" and its counts never
/// depend on how far somebody has scrolled.
/// </summary>
public sealed record Page<T>(IReadOnlyList<T> Items, string? Next, int Total);

/// <summary>
/// Turns the sort key of a page's last row into an opaque cursor and back.
///
/// The cursor carries the row's own sort values — a date and an id, a number — so the
/// next page starts strictly after it. Every list sorts on a key ending in a unique
/// column for exactly this reason: two rows with the same date would otherwise be split
/// across a page boundary, and one of them skipped or shown twice.
///
/// Only the server reads it. A cursor that is missing, altered or from another list
/// reads as "from the start" rather than failing the request.
/// </summary>
public static class Cursor
{
    private const char Separator = '|';

    public static string Encode(params long[] values) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(
                string.Join(Separator, values.Select(v => v.ToString(CultureInfo.InvariantCulture)))))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    /// <summary>The values, or null when there is no usable cursor of that length.</summary>
    public static long[]? Decode(string? cursor, int count)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            var base64 = cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(base64)).Split(Separator);
            if (parts.Length != count)
            {
                return null;
            }

            var values = new long[count];
            for (var i = 0; i < count; i++)
            {
                if (!long.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]))
                {
                    return null;
                }
            }

            return values;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>A moment as a cursor value: its exact instant, to the tick.</summary>
    public static long Of(DateTimeOffset moment) => moment.UtcTicks;

    /// <summary>A cursor value back into the moment it was made from.</summary>
    public static DateTimeOffset Moment(long ticks) => new(ticks, TimeSpan.Zero);
}
