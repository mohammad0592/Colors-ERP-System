using System.Globalization;
using Colors.Application.Features.MaterialIssue;

namespace Colors.Infrastructure.Services.MaterialIssue;

/// <summary>
/// The containers typed on a draft ticket's recycled-material line (sections 19.48 and
/// 19.53), kept as "id:weight;id:weight". Only a note of what was typed: nothing is taken
/// out of them, and they are checked again, until the ticket is issued.
/// </summary>
internal static class DraftContainers
{
    public static string? Write(IReadOnlyList<ContainerDrawRequest>? containers) =>
        containers is null || containers.Count == 0
            ? null
            : string.Join(';', containers.Select(c =>
                $"{c.ContainerId.ToString(CultureInfo.InvariantCulture)}:{c.Weight.ToString(CultureInfo.InvariantCulture)}"));

    public static IReadOnlyList<ContainerDrawRequest> Read(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return [];
        }

        return stored
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split(':'))
            .Where(parts => parts.Length == 2)
            .Select(parts => new ContainerDrawRequest(
                int.Parse(parts[0], CultureInfo.InvariantCulture),
                decimal.Parse(parts[1], CultureInfo.InvariantCulture)))
            .ToList();
    }
}
