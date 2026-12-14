using Colors.Domain.Constants;
using Colors.Infrastructure.Persistence.Seed;

namespace Colors.UnitTests.Seeding;

/// <summary>
/// Every role is seeded with a description. The Stocktaker role (section 19.66) was first
/// added without one, and the API stopped at startup looking for it — on every machine, the
/// factory server included, before a single screen was served.
/// </summary>
public class RoleDescriptionTests
{
    [Fact]
    public void Every_role_has_a_description_to_be_seeded_with()
    {
        foreach (var role in RoleNames.All)
        {
            Assert.True(
                IdentitySeeder.RoleDescriptions.TryGetValue(role, out var description)
                && !string.IsNullOrWhiteSpace(description),
                $"Role {role} has no description, and the seeder would stop the API at startup.");
        }
    }
}
