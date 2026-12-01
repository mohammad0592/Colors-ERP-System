using Colors.Application.Common.Models;

namespace Colors.UnitTests.Application;

/// <summary>
/// The cursor a paged list hands back and is given again (specification section 19.41).
/// </summary>
public class CursorTests
{
    [Fact]
    public void A_cursor_gives_back_the_values_it_was_made_from()
    {
        var moment = new DateTimeOffset(2026, 12, 1, 7, 30, 15, TimeSpan.Zero).AddTicks(1234);

        var cursor = Cursor.Encode(Cursor.Of(moment), 2, 4711);
        var values = Cursor.Decode(cursor, 3);

        Assert.NotNull(values);
        Assert.Equal(moment, Cursor.Moment(values[0]));
        Assert.Equal(2, values[1]);
        Assert.Equal(4711, values[2]);
    }

    [Fact]
    public void A_cursor_travels_in_a_web_address_as_it_is()
    {
        // Base64 can hold +, / and =, which a query string would mangle.
        var cursor = Cursor.Encode(long.MaxValue, -1, 0);

        Assert.DoesNotContain('+', cursor);
        Assert.DoesNotContain('/', cursor);
        Assert.DoesNotContain('=', cursor);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a cursor!")]
    [InlineData("MTIz")] // one value, where three are expected
    public void A_missing_or_altered_cursor_reads_as_the_start(string? cursor)
    {
        Assert.Null(Cursor.Decode(cursor, 3));
    }

    [Theory]
    [InlineData(0, PageRequest.DefaultSize)]
    [InlineData(-5, PageRequest.DefaultSize)]
    [InlineData(10, 10)]
    [InlineData(100_000, PageRequest.MaxSize)]
    public void No_page_asks_for_more_than_the_server_sends(int asked, int sent)
    {
        Assert.Equal(sent, new PageRequest(null, asked).Take);
    }
}
