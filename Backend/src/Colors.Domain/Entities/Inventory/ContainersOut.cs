using Colors.Domain.Entities.Production;

namespace Colors.Domain.Entities.Inventory;

/// <summary>What is left in a container a ticket took: the kilograms on the scale, zero when it is empty.</summary>
public sealed record ContainerLeft(int ContainerId, decimal Weight);

/// <summary>Why what was said of a ticket's containers cannot be taken.</summary>
public enum ContainerLeftProblem
{
    /// <summary>The container is not one this ticket took.</summary>
    NotOnTicket,

    /// <summary>It has been weighed back in already: its leftover has a label of its own.</summary>
    AlreadyBack,

    /// <summary>A container was named twice.</summary>
    Twice,

    BelowNothing,

    /// <summary>More left in it than went out in it.</summary>
    MoreThanWentOut,

    /// <summary>The ticket is being closed and nobody has said what is left in this one.</summary>
    NotSaid,
}

/// <summary>
/// The rules for recycled material's containers while a ticket has them (specification
/// section 19.82). A container is issued whole, and comes back once: empty, or with something
/// left in it, which then gets a label of its own.
///
/// Kept apart from the database, so the arithmetic of who has what can be tried without one.
/// </summary>
public static class ContainersOut
{
    /// <summary>The containers of a line nobody has said anything about yet: still at the extruder.</summary>
    public static IEnumerable<RecycledContainerDraw> StillOut(this MaterialIssueTicketLine line) =>
        line.Draws.Where(d => d.ReturnedWeight is null).OrderBy(d => d.Id);

    /// <summary>
    /// The first thing wrong with what was said, and the container it is about, or null when it
    /// can be taken. <paramref name="all"/> when the ticket is being closed: then every
    /// container still out has to be answered for. One forgotten would be written down as used
    /// to the last kilogram while it stands on the floor with something in it.
    /// </summary>
    public static (ContainerLeftProblem Problem, int ContainerId)? WhatIsWrong(
        IReadOnlyCollection<RecycledContainerDraw> draws,
        IReadOnlyCollection<ContainerLeft> said,
        bool all)
    {
        var seen = new HashSet<int>();
        foreach (var left in said)
        {
            var draw = draws.FirstOrDefault(d => d.ContainerId == left.ContainerId);
            ContainerLeftProblem? problem =
                draw is null ? ContainerLeftProblem.NotOnTicket
                : !seen.Add(left.ContainerId) ? ContainerLeftProblem.Twice
                : draw.ReturnedWeight is not null ? ContainerLeftProblem.AlreadyBack
                : left.Weight < 0 ? ContainerLeftProblem.BelowNothing
                : left.Weight > draw.Weight ? ContainerLeftProblem.MoreThanWentOut
                : null;
            if (problem is not null)
            {
                return (problem.Value, left.ContainerId);
            }
        }

        var forgotten = all
            ? draws.FirstOrDefault(d => d.ReturnedWeight is null && !seen.Contains(d.ContainerId))
            : null;
        return forgotten is null ? null : (ContainerLeftProblem.NotSaid, forgotten.ContainerId);
    }

    /// <summary>
    /// Where a cancelled ticket's recycled material goes back to, and how much to each
    /// (section 19.27): the last container scanned first, never more than is still out. One
    /// weighed back in and given a new label is filled up under that label — the old one is
    /// finished with, and material put back behind it could never be issued again.
    /// </summary>
    public static IReadOnlyList<(RecycledContainerDraw Draw, RecycledContainer Into, decimal Weight)> PutBack(
        this MaterialIssueTicketLine line)
    {
        var remaining = line.NetUsed;
        var back = new List<(RecycledContainerDraw, RecycledContainer, decimal)>();
        foreach (var draw in line.Draws.OrderByDescending(d => d.Id))
        {
            var weight = Math.Min(draw.Weight - (draw.ReturnedWeight ?? 0m), remaining);
            if (weight <= 0)
            {
                continue;
            }

            back.Add((draw, draw.LeftoverContainer ?? draw.Container, weight));
            remaining -= weight;
        }

        return back;
    }
}
