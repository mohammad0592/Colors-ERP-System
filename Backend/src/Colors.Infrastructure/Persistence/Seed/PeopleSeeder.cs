using Colors.Domain.Constants;
using Colors.Domain.Entities.Shifts;
using Colors.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Colors.Infrastructure.Persistence.Seed;

/// <summary>
/// The factory's own people (specification section 19.71): the staff who sign in and the
/// workers who do not, as the live Users screen listed them in December 2026, so that a new
/// database starts with them.
///
/// Runs everywhere, on every start. Each person is added <b>once</b>: somebody already there
/// is left exactly as they are, and somebody deleted afterwards is not brought back.
///
/// <b>No password is in here.</b> Accounts start on <c>Seed:PeoplePassword</c>, and while
/// that is not set none is created — three of these people are administrators, and a password
/// anybody could read in the source would open the whole system. The first administrator
/// (ADMIN001) is not in the list: <see cref="IdentitySeeder"/> makes that account, with its
/// own password.
/// </summary>
public static class PeopleSeeder
{
    private static readonly (string Number, string FullName, string[] Roles)[] Users =
    [
        ("ADMIN002", "ENG.YAHYA", [RoleNames.Administrator]),
        ("EMP000", "Mohammad Zeyad", [RoleNames.Administrator, RoleNames.ExtruderOperator]),
        ("EMP00002", "Eng.Hamza Nemer", [RoleNames.Administrator, RoleNames.ExtruderOperator]),
        ("EMP00005", "Eng.Ayman Abukahder", [RoleNames.Supervisor]),
        ("EMP000050", "Quality Control", [RoleNames.ExtruderOperator, RoleNames.QualityController]),
        ("EMP00006", "Eng.Ali Hamdan", [RoleNames.ThermoOperator]),
        ("EMP00007", "Mohammad Hamdan", [RoleNames.InventoryManagerP]),
        ("EMP00026", "ENG.Ameer", [RoleNames.ExtruderOperator, RoleNames.ThermoOperator]),
        ("EMP007", "Eng.Yahya Mohammad", [RoleNames.ThermoOperator]),
        ("EMP100", "Label Printer", [RoleNames.LabelPrinter]),
    ];

    // No numbers: the factory has not given them any.
    private static readonly string[] Workers =
        ["Ali yaghi", "Husam", "Mohammad Sameer", "Raed", "Sadam Njoom"];

    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var provider = scope.ServiceProvider;

        await SeedAsync(
            provider.GetRequiredService<ColorsDbContext>(),
            provider.GetRequiredService<UserManager<ApplicationUser>>(),
            provider.GetRequiredService<IConfiguration>()["Seed:PeoplePassword"],
            provider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(PeopleSeeder)),
            cancellationToken);
    }

    public static async Task SeedAsync(
        ColorsDbContext db,
        UserManager<ApplicationUser> userManager,
        string? startingPassword,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        var done = (await db.SeededPeople.Select(p => p.Key).ToListAsync(cancellationToken)).ToHashSet();

        await SeedUsersAsync(db, userManager, startingPassword, done, logger, cancellationToken);
        await SeedWorkersAsync(db, done, logger, cancellationToken);
    }

    private static async Task SeedUsersAsync(
        ColorsDbContext db,
        UserManager<ApplicationUser> userManager,
        string? startingPassword,
        HashSet<string> done,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var waiting = new List<string>();
        var created = 0;

        foreach (var (number, fullName, roles) in Users)
        {
            var key = $"user:{number}";
            if (done.Contains(key))
            {
                continue;
            }

            if (await userManager.FindByNameAsync(number) is not null)
            {
                Remember(db, key);
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            if (string.IsNullOrWhiteSpace(startingPassword))
            {
                waiting.Add(number);
                continue;
            }

            // All or nothing. An account left behind without its roles would be taken for
            // finished on the next start, and stay that way.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var user = new ApplicationUser
            {
                UserName = number,
                EmployeeNumber = number,
                FullName = fullName,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            };

            var result = await userManager.CreateAsync(user, startingPassword);
            if (result.Succeeded)
            {
                result = await userManager.AddToRolesAsync(user, roles);
            }

            if (!result.Succeeded)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                logger.LogError(
                    "Could not create {EmployeeNumber}: {Errors}",
                    number,
                    string.Join("; ", result.Errors.Select(e => e.Description)));
                continue;
            }

            Remember(db, key);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            created++;
        }

        if (created > 0)
        {
            logger.LogWarning(
                "Created {Count} of the factory's accounts, all on the one starting password in "
                + "Seed:PeoplePassword. Give each person their own from the Users screen.",
                created);
        }

        if (waiting.Count > 0)
        {
            logger.LogWarning(
                "Seed:PeoplePassword is not set, so these accounts were not created: {Numbers}. "
                + "Set it and start again, or add them on the Users screen.",
                string.Join(", ", waiting));
        }
    }

    private static async Task SeedWorkersAsync(
        ColorsDbContext db,
        HashSet<string> done,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var missing = Workers.Where(name => !done.Contains($"worker:{name}")).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        // A worker's record names who added him, so this waits for an administrator to exist.
        var addedBy = await db.UserRoles
            .Where(ur => db.Roles.Any(r => r.Id == ur.RoleId && r.Name == RoleNames.Administrator))
            .OrderBy(ur => ur.UserId)
            .Select(ur => (int?)ur.UserId)
            .FirstOrDefaultAsync(cancellationToken);
        if (addedBy is null)
        {
            logger.LogWarning("The factory's workers were not added: there is no administrator yet.");
            return;
        }

        // By name, the only thing known of them — typed by hand on the live site, so the
        // capitals may differ. One put away by Delete still counts as there.
        var names = (await db.StaffMembers.Select(s => s.FullName).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var name in missing)
        {
            if (!names.Contains(name))
            {
                db.StaffMembers.Add(new StaffMember
                {
                    FullName = name,
                    IsActive = true,
                    CreatedByUserId = addedBy.Value,
                    CreatedAt = DateTimeOffset.UtcNow,
                });
            }

            Remember(db, $"worker:{name}");
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static void Remember(ColorsDbContext db, string key) =>
        db.SeededPeople.Add(new SeededPerson { Key = key, SeededAt = DateTimeOffset.UtcNow });
}
