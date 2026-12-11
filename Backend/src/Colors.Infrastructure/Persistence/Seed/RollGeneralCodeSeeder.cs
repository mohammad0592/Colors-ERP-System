using Colors.Domain.Entities.Recipes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Colors.Infrastructure.Persistence.Seed;

/// <summary>
/// The factory's general codes for kinds of roll (specification section 19.55), found by the
/// main recipe's code and the colour's name. Only into an empty table: a code changed or
/// removed on the screen is never put back. A database that already had the list was given
/// it by its migration.
/// </summary>
public static class RollGeneralCodeSeeder
{
    private static readonly (string FamilyCode, string Colour, string Code, string ArabicName)[] Codes =
    [
        ("N", "Yellow", "SHN03Y", "رول عادي لون اصفر غامق"),
        ("N", "White", "SHN03W", "رول عادي لون ابيض"),
        ("N", "Mixed", "SHN03LY", "رول عادي لون محير"),
        ("N", "Orange", "SHN03OR", "رول عادي لون برتقالي"),
        ("N", "Pink", "SHN03LP", "رول عادي لون زهري"),
        ("N", "Green", "SHN03G", "رول عادي لون اخضر"),
        ("N", "Black", "SHN03B", "رول عادي لون اسود"),
        ("N", "Blue", "SHN03BLUE", "رول عادي لون ازرق"),
        ("LN", "Yellow", "SHN02Y", "رول لنش بوكس لون اصفر"),
        ("LN", "White", "SHN02W", "رول لنش بوكس لون ابيض"),
        ("LN", "Black", "SHN02B", "رول لنش بوكس لون اسود"),
        ("Abs", "White", "SHAB04W", "رول امتصاص لون ابيض"),
        ("Abs", "Yellow", "SHAB04Y", "رول امتصاص لون اصفر عزيزه"),
        ("Abs", "Red", "SHAB04R", "رول امتصاص لون احمر"),
        ("Abs", "Green", "SHAB04G", "رول امتصاص لون اخضر"),
        ("Abs", "Mixed", "SHAB04C", "رول امتصاص لون محير"),
        ("Abs", "Blue", "SHAB04BLUE", "رول امتصاص لون ازرق"),
        ("Abs", "Black", "SHAB04B", "رول امتصاص لون اسود"),
    ];

    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ColorsDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(RollGeneralCodeSeeder));

        if (await db.RollGeneralCodes.AnyAsync(cancellationToken))
        {
            return;
        }

        var families = await db.RecipeFamilies.Where(f => f.IsActive).ToDictionaryAsync(f => f.Code, f => f.Id, cancellationToken);
        var colours = await db.Colors.ToDictionaryAsync(c => c.Name, c => c.Id, cancellationToken);

        var written = 0;
        foreach (var (familyCode, colour, code, arabicName) in Codes)
        {
            if (!families.TryGetValue(familyCode, out var familyId) || !colours.TryGetValue(colour, out var colorId))
            {
                logger.LogWarning("Skipped roll code {Code}: main recipe {Family} or colour {Colour} is missing.", code, familyCode, colour);
                continue;
            }

            db.RollGeneralCodes.Add(new RollGeneralCode
            {
                RecipeFamilyId = familyId,
                ColorId = colorId,
                Code = code,
                ArabicName = arabicName,
            });
            written++;
        }

        await db.SaveChangesAsync(cancellationToken);
        if (written > 0)
        {
            logger.LogInformation("Seeded {Count} roll general codes.", written);
        }
    }
}
