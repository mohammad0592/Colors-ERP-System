using Colors.Application.Common.Models;

namespace Colors.IntegrationTests.Common;

/// <summary>
/// Every page of a paged list, followed cursor to cursor (specification section 19.41).
///
/// The tests share one database, so a list of all pallets or all packing movements holds
/// every other test's rows too. A test asking "is mine on the list" reads all of it rather
/// than the first page, which would pass or fail on how many other tests ran first.
/// </summary>
public static class Pages
{
    public static async Task<List<T>> AllAsync<T>(Func<PageRequest, Task<Page<T>>> read)
    {
        var all = new List<T>();
        string? after = null;
        do
        {
            var page = await read(new PageRequest(after, PageRequest.MaxSize));
            all.AddRange(page.Items);
            after = page.Next;
        }
        while (after is not null);

        return all;
    }
}
