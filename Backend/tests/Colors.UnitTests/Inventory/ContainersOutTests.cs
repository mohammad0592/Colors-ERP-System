using Colors.Domain.Entities.Inventory;
using Colors.Domain.Entities.Production;

namespace Colors.UnitTests.Inventory;

/// <summary>
/// What may be said of the containers a ticket took, and where their material goes when the
/// ticket is cancelled (specification section 19.82).
/// </summary>
public class ContainersOutTests
{
    /// <summary>One container that went out whole: its number, what was in it, and what came back.</summary>
    private static RecycledContainerDraw Draw(int id, decimal weight, decimal? back = null) => new()
    {
        Id = id,
        ContainerId = id,
        Container = new RecycledContainer { Id = id, Weight = weight },
        Weight = weight,
        ReturnedWeight = back,
        LeftoverContainerId = back > 0 ? id + 100 : null,
        LeftoverContainer = back > 0 ? new RecycledContainer { Id = id + 100, Weight = back.Value } : null,
    };

    [Fact]
    public void Every_container_still_out_is_answered_for_before_the_ticket_closes()
    {
        List<RecycledContainerDraw> draws = [Draw(1, 30m), Draw(2, 20m), Draw(3, 10m, back: 4m)];

        Assert.Equal(
            (ContainerLeftProblem.NotSaid, 2),
            ContainersOut.WhatIsWrong(draws, [new ContainerLeft(1, 0m)], all: true));
        // Coming back one at a time, the others may still be out.
        Assert.Null(ContainersOut.WhatIsWrong(draws, [new ContainerLeft(1, 0m)], all: false));
        // Empty is an answer, and so is all of it. The third was answered for before.
        Assert.Null(ContainersOut.WhatIsWrong(
            draws, [new ContainerLeft(1, 0m), new ContainerLeft(2, 20m)], all: true));
    }

    [Theory]
    [InlineData(9, 1, ContainerLeftProblem.NotOnTicket)]
    [InlineData(3, 1, ContainerLeftProblem.AlreadyBack)]
    [InlineData(1, -1, ContainerLeftProblem.BelowNothing)]
    [InlineData(1, 30.001, ContainerLeftProblem.MoreThanWentOut)]
    public void A_wrong_answer_names_the_container(int container, decimal weight, ContainerLeftProblem problem)
    {
        List<RecycledContainerDraw> draws = [Draw(1, 30m), Draw(3, 10m, back: 4m)];

        Assert.Equal(
            (problem, container),
            ContainersOut.WhatIsWrong(draws, [new ContainerLeft(container, weight)], all: false));
    }

    [Fact]
    public void A_container_is_weighed_back_once()
    {
        Assert.Equal(
            (ContainerLeftProblem.Twice, 1),
            ContainersOut.WhatIsWrong([Draw(1, 30m)], [new ContainerLeft(1, 4m), new ContainerLeft(1, 5m)], all: false));
    }

    [Fact]
    public void A_cancelled_ticket_fills_each_container_up_under_the_label_it_has_now()
    {
        // One still out, one back empty, one back with 4 kg under a new label.
        var line = new MaterialIssueTicketLine
        {
            IssuedQuantity = 60m,
            ReturnedQuantity = 4m,
            Draws = [Draw(1, 30m), Draw(2, 20m, back: 0m), Draw(3, 10m, back: 4m)],
        };

        var back = line.PutBack();

        Assert.Equal([(103, 6m), (2, 20m), (1, 30m)], back.Select(b => (b.Into.Id, b.Weight)));
        Assert.Equal(line.NetUsed, back.Sum(b => b.Weight));
    }

    [Fact]
    public void No_more_is_put_back_than_the_ticket_still_has()
    {
        // From before containers were issued whole: 5 kg came back into a container of its own,
        // tied to neither of these.
        var line = new MaterialIssueTicketLine
        {
            IssuedQuantity = 20m,
            ReturnedQuantity = 5m,
            Draws = [Draw(1, 12m), Draw(2, 8m)],
        };

        Assert.Equal([(2, 8m), (1, 7m)], line.PutBack().Select(b => (b.Into.Id, b.Weight)));
    }
}
