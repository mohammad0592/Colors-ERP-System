using Colors.Domain.Constants;
using Colors.Infrastructure.Identity;
using Colors.Infrastructure.Persistence;
using Colors.Infrastructure.Persistence.Seed;
using Colors.IntegrationTests.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colors.IntegrationTests.Features;

/// <summary>
/// The factory's own people, seeded (specification section 19.71). A database of its own:
/// it starts empty, which the shared one never is.
/// </summary>
public class PeopleSeederTests(DatabaseFixture fixture) : IClassFixture<DatabaseFixture>
{
    private const string StartingPassword = "example123";

    private async Task SeedAsync(string? password)
    {
        await using var db = fixture.CreateContext();
        var services = new ServiceCollection().AddLogging().AddSingleton(db);
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<ColorsDbContext>();
        await using var provider = services.BuildServiceProvider();

        var roles = provider.GetRequiredService<RoleManager<ApplicationRole>>();
        foreach (var name in RoleNames.All)
        {
            if (!await roles.RoleExistsAsync(name))
            {
                await roles.CreateAsync(new ApplicationRole { Name = name });
            }
        }

        await PeopleSeeder.SeedAsync(
            db, provider.GetRequiredService<UserManager<ApplicationUser>>(), password, NullLogger.Instance);
    }

    [Fact]
    public async Task Each_person_is_added_once_and_never_put_back()
    {
        await using var db = fixture.CreateContext();

        // No starting password: no account, rather than one anybody could guess — and no
        // administrator to have added the workers yet.
        await SeedAsync(password: null);
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.StaffMembers.ToListAsync());

        // A password Identity refuses creates nobody, and is not remembered as done.
        await SeedAsync("short");
        Assert.Empty(await db.Users.ToListAsync());

        await SeedAsync(StartingPassword);
        Assert.Equal(10, await db.Users.CountAsync());
        Assert.Equal(5, await db.StaffMembers.CountAsync());
        var both = await db.Users.SingleAsync(u => u.EmployeeNumber == "EMP00026");
        Assert.Equal(2, await db.UserRoles.CountAsync(r => r.UserId == both.Id));

        // Changed and deleted on the Users screen, then the system restarts.
        await db.Users.Where(u => u.EmployeeNumber == "EMP00026")
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.FullName, "Renamed"));
        await db.Users.Where(u => u.EmployeeNumber == "EMP100").ExecuteDeleteAsync();
        await db.StaffMembers.Where(s => s.FullName == "Raed").ExecuteDeleteAsync();
        await SeedAsync(StartingPassword);

        Assert.Equal("Renamed", await db.Users.Where(u => u.EmployeeNumber == "EMP00026").Select(u => u.FullName).SingleAsync());
        Assert.False(await db.Users.AnyAsync(u => u.EmployeeNumber == "EMP100"));
        Assert.False(await db.StaffMembers.AnyAsync(s => s.FullName == "Raed"));
        Assert.Equal(4, await db.StaffMembers.CountAsync());
    }
}
