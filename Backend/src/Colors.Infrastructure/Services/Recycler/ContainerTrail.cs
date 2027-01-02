using System.Globalization;
using Colors.Domain.Entities.Production;
using Colors.Domain.Enums;
using Colors.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Colors.Infrastructure.Services.Recycler;

/// <summary>
/// Where a container has been (specification section 19.82). Each is null where it does not apply.
/// </summary>
/// <param name="OutOnTicket">The open ticket it is out on, not yet weighed back in.</param>
/// <param name="RelabelledAs">The code its leftover was given: its own label is finished with.</param>
/// <param name="CameFrom">The code of the container this one is the leftover of.</param>
/// <param name="Issued">A ticket that was not cancelled has taken from it.</param>
public sealed record Whereabouts(int? OutOnTicket, string? RelabelledAs, string? CameFrom, bool Issued)
{
    public static readonly Whereabouts Nowhere = new(null, null, null, false);
}

/// <summary>
/// Follows containers through the tickets that took them. Without it a container at the
/// extruder, one used up and one standing in the store under a new label all read as "empty",
/// and only the second of them is.
/// </summary>
public static class ContainerTrail
{
    /// <summary>
    /// Why a container with nothing in it in the store cannot be used, when it is because it is
    /// somewhere else: under a new label, or still at the extruder. Null when it is simply empty.
    /// Said this way because "empty", of a container standing full in front of a man, sends him
    /// looking for a fault that is not there.
    /// </summary>
    public static (string Message, string Code, string[] Args)? WhyNotHere(this Whereabouts where, string code) => where switch
    {
        { RelabelledAs: { } now } => (
            $"Container {code} has a new label, {now}. Use that one.", "recycler.relabelled", [code, now]),
        { OutOnTicket: { } ticket } => (
            $"Container {code} is out on ticket {ticket}. Weigh it back in there first.",
            "recycler.outOnTicket",
            [code, ticket.ToString(CultureInfo.InvariantCulture)]),
        _ => null,
    };

    /// <summary>
    /// Holds a container until the transaction ends, so that it cannot be issued, or put right,
    /// between reading what is in it and changing it.
    /// </summary>
    public static Task LockAsync(ColorsDbContext db, int id, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM "RecycledContainers" WHERE "Id" = {id} FOR UPDATE""",
            cancellationToken);

    /// <summary>
    /// What is in each of these containers now, following it through its new labels: 30 kg
    /// filled, 22 used and 8 under another code is 8 kg, not an empty container.
    /// </summary>
    public static async Task<Dictionary<int, decimal>> StillInAsync(
        ColorsDbContext db,
        IReadOnlyCollection<RecycledContainer> containers,
        CancellationToken cancellationToken)
    {
        var still = containers.ToDictionary(c => c.Id, c => c.RemainingWeight);

        // Which of them each container reached is the rest of; one relabelled twice is
        // reached by the second time round.
        var origin = containers.ToDictionary(c => c.Id, c => c.Id);
        var from = origin.Keys.ToList();
        while (from.Count > 0)
        {
            var leftovers = await db.RecycledContainerDraws
                .Where(d => d.LeftoverContainerId != null && from.Contains(d.ContainerId))
                .Select(d => new { d.ContainerId, Into = d.LeftoverContainerId!.Value, d.LeftoverContainer!.RemainingWeight })
                .ToListAsync(cancellationToken);
            from = [];
            foreach (var leftover in leftovers.Where(l => origin.TryAdd(l.Into, origin[l.ContainerId])))
            {
                still[origin[leftover.Into]] += leftover.RemainingWeight;
                from.Add(leftover.Into);
            }
        }

        return still;
    }

    public static async Task<Dictionary<int, Whereabouts>> ReadAsync(
        ColorsDbContext db,
        IEnumerable<int> ids,
        CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        var draws = await db.RecycledContainerDraws
            .Where(d => wanted.Contains(d.ContainerId)
                        || (d.LeftoverContainerId != null && wanted.Contains(d.LeftoverContainerId.Value)))
            .OrderBy(d => d.Id)
            .Select(d => new
            {
                d.ContainerId,
                d.LeftoverContainerId,
                d.ReturnedWeight,
                d.TicketLine.Ticket.Status,
                d.TicketLine.Ticket.TicketNumber,
            })
            .ToListAsync(cancellationToken);
        if (draws.Count == 0)
        {
            return [];
        }

        var codes = await ContainerLabels.CodesAsync(
            db,
            draws.SelectMany(d => new[] { d.ContainerId, d.LeftoverContainerId ?? d.ContainerId }),
            cancellationToken);

        return wanted.ToDictionary(id => id, id =>
        {
            var taken = draws.Where(d => d.ContainerId == id).ToList();
            var outOn = taken.LastOrDefault(d => d.Status == IssueTicketStatus.Open && d.ReturnedWeight is null);
            var leftover = taken.LastOrDefault(d => d.LeftoverContainerId is not null);
            var source = draws.LastOrDefault(d => d.LeftoverContainerId == id);

            return new Whereabouts(
                outOn?.TicketNumber,
                leftover is null ? null : codes.GetValueOrDefault(leftover.LeftoverContainerId!.Value),
                source is null ? null : codes.GetValueOrDefault(source.ContainerId),
                taken.Any(d => d.Status != IssueTicketStatus.Cancelled));
        });
    }
}
