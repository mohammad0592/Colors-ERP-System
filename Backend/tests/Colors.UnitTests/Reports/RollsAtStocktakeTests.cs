using Colors.Domain.Entities.Stocktaking;

namespace Colors.UnitTests.Reports;

/// <summary>
/// Which rolls were in stock at a stocktake, worked out afterwards from what happened to each
/// (specification section 19.84).
/// </summary>
public class RollsAtStocktakeTests
{
    private const int This = 3;
    private static readonly DateTimeOffset Applied = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);

    private static StocktakeRollResult? ResultOf(bool scanned, params RollEvent[] events)
    {
        var (before, after) = RollsAtStocktake.At(events, This, Applied);
        return RollsAtStocktake.Result(before, after, scanned);
    }

    private static RollEvent Days(int days, RollWas then, int? stocktake = null) =>
        new(Applied.AddDays(days), then, stocktake);

    [Fact]
    public void A_roll_nothing_has_happened_to_is_in_stock_scanned_or_not()
    {
        Assert.Equal(StocktakeRollResult.Counted, ResultOf(true));
        // Left unticked in the review: still in stock, and the report must not lose it.
        Assert.Equal(StocktakeRollResult.NotCounted, ResultOf(false));
    }

    [Fact]
    public void A_roll_this_stocktake_changed_is_taken_out_or_put_back()
    {
        Assert.Equal(StocktakeRollResult.TakenOut, ResultOf(false, Days(0, RollWas.WrittenOff, This)));
        Assert.Equal(
            StocktakeRollResult.PutBack,
            ResultOf(true, Days(0, RollWas.InStock, This), Days(-1, RollWas.Formed), Days(-1, RollWas.InThermo)));
    }

    [Fact]
    public void What_happened_to_it_since_does_not_change_the_report()
    {
        Assert.Equal(
            StocktakeRollResult.Counted,
            ResultOf(true, Days(1, RollWas.InThermo), Days(1, RollWas.Formed)));
        Assert.Equal(StocktakeRollResult.Counted, ResultOf(true, Days(2, RollWas.Scrapped)));
        // Written off here, found at the next one: it was still taken out by this one.
        Assert.Equal(
            StocktakeRollResult.TakenOut,
            ResultOf(false, Days(0, RollWas.WrittenOff, This), Days(7, RollWas.InStock, 4)));
    }

    [Fact]
    public void A_roll_gone_before_is_only_in_the_report_if_somebody_scanned_it()
    {
        foreach (var gone in new[] { RollWas.Formed, RollWas.InThermo, RollWas.Scrapped, RollWas.Cancelled })
        {
            Assert.Null(ResultOf(false, Days(-1, gone)));
            Assert.Equal(StocktakeRollResult.NotInStock, ResultOf(true, Days(-1, gone)));
        }

        Assert.Null(ResultOf(false, Days(-7, RollWas.WrittenOff, 2)));
    }

    [Fact]
    public void A_roll_an_earlier_stocktake_put_back_is_in_stock_at_this_one()
    {
        Assert.Equal(
            StocktakeRollResult.Counted,
            ResultOf(true, Days(-9, RollWas.Formed), Days(-7, RollWas.InStock, 2)));
    }

    [Fact]
    public void A_roll_out_of_the_thermo_unfinished_is_in_stock_and_said_to_be_part_used()
    {
        RollEvent[] events = [Days(-1, RollWas.InThermo), Days(-1, RollWas.PartUsed)];

        Assert.Equal(StocktakeRollResult.Counted, ResultOf(true, events));
        Assert.Equal(RollWas.PartUsed, RollsAtStocktake.At(events, This, Applied).Before);
    }
}
