using Colors.Domain.Entities.Inventory;

namespace Colors.UnitTests.Inventory;

/// <summary>
/// What putting an issued ticket right gives back to the store (specification section 19.81).
/// </summary>
public class TicketCorrectionTests
{
    private static MaterialIssueTicketLine Line() => new() { IssuedQuantity = 100m, ReturnedQuantity = 10m };

    [Theory]
    // Less went out than was written: the rest is still in the store.
    [InlineData(80, 10, 20)]
    // More went out.
    [InlineData(130, 10, -30)]
    // Less came back than was written.
    [InlineData(100, 4, -6)]
    // Both by the same: the same was used, and the store does not move.
    [InlineData(120, 30, 0)]
    public void The_store_moves_by_what_was_used_more_or_less(decimal goneOut, decimal back, decimal toStore)
    {
        var line = Line();

        Assert.Equal(toStore, line.Correct(new TicketFigures(goneOut), new TicketFigures(back)));
        Assert.Equal(goneOut - back, line.NetUsed);
    }

    [Fact]
    public void Packing_keeps_its_count_and_its_weight()
    {
        var line = new MaterialIssueTicketLine { IssuedQuantity = 7m, IssuedCount = 7m, IssuedWeight = 2m };

        Assert.Equal(1m, line.Correct(new TicketFigures(6m, 6m, 1.8m), new TicketFigures(0m)));
        Assert.Equal((6m, 1.8m), (line.IssuedCount, line.IssuedWeight));
        Assert.Null(line.ReturnedCount);
    }
}
