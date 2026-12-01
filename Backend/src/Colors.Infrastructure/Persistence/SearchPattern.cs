namespace Colors.Infrastructure.Persistence;

/// <summary>
/// A search box's text as a pattern for <c>ILIKE</c> (specification section 19.41).
///
/// The text is matched as typed, anywhere in the value, upper or lower case alike. The
/// three characters <c>ILIKE</c> treats specially are escaped first, so a code with an
/// underscore in it matches that code rather than any character in that place.
/// </summary>
internal static class SearchPattern
{
    /// <summary>The pattern, or null when there is nothing to search for.</summary>
    public static string? Contains(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        var escaped = trimmed
            .Replace(@"\", @"\\")
            .Replace("%", @"\%")
            .Replace("_", @"\_");

        return $"%{escaped}%";
    }
}
