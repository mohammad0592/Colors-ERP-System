using Colors.Application.Common.Models;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Persistence;

/// <summary>
/// Reads one page of an ordered list (specification section 19.41).
///
/// One row more than the page is read and dropped: if it was there, another page follows,
/// and the cursor is the last row kept. That costs one extra row rather than a second
/// query, and it never reports a next page that turns out to be empty.
/// </summary>
internal static class PageReader
{
    /// <param name="ordered">
    /// Already filtered to the rows after the cursor, and ordered on a key that ends in a
    /// unique column.
    /// </param>
    /// <param name="page">How many rows a page holds.</param>
    /// <param name="cursorOf">The cursor of a row: its own sort key.</param>
    /// <param name="cancellationToken">Stops the read if the request is abandoned.</param>
    public static async Task<(List<T> Rows, string? Next)> ReadAsync<T>(
        IQueryable<T> ordered,
        PageRequest page,
        Func<T, string> cursorOf,
        CancellationToken cancellationToken)
    {
        var rows = await ordered.Take(page.Take + 1).ToListAsync(cancellationToken);
        if (rows.Count <= page.Take)
        {
            return (rows, null);
        }

        rows.RemoveAt(rows.Count - 1);
        return (rows, cursorOf(rows[^1]));
    }
}
