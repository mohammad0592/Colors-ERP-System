using Colors.Domain.Entities.Recipes;
using Colors.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Colors.Infrastructure.Persistence.Seed;

/// <summary>
/// The factory's roll formulas, as it gave them (specification section 19.52), written as
/// version 1 of each main recipe in each colour.
///
/// Normal and Lunch Box rolls share one set of formulas; each main recipe gets its own copy,
/// so either can be changed later without the other. "All colours" is written once for each
/// colour that has a colourant of its own — Green, Blue and Yellow — since the colourant is
/// the colour's. A colour with none (Orange, Pink…) has no formula until one is written.
///
/// Only into an empty table, like the other seeders: a formula changed or retired on the
/// screen is never put back. Recipes, colours and materials are found by their codes and
/// names; a formula whose any part is missing is skipped and logged rather than half-written.
/// </summary>
public static class RollFormulaSeeder
{
    private sealed record Part(string MaterialCode, decimal Percentage, bool OnTop = false, bool Resin = false);

    private const string Gpps = "GPPS0001";
    private const string Talc = "ADTALC";
    private const string Absorbent = "ADMK901";
    private const string Antistatic = "ADAN001";
    private const string Nucleating = "ADNU1811";

    // The colourant of each colour, for the formulas written per colour.
    private static readonly (string Colour, string Colourant)[] OtherColours =
    [
        ("Green", "ADC003"),
        ("Blue", "ADC006"),
        ("Yellow", "ADC005"),
    ];

    /// <summary>Absorbent rolls: talc 0.5 kg on every 100 kg of mixture.</summary>
    private static IEnumerable<(string Colour, Part[] Parts)> AbsorbentFormulas()
    {
        Part[] Common(params Part[] rest) =>
            [new(Absorbent, 5m), new(Antistatic, 2m), .. rest, new(Talc, 0.5m, OnTop: true)];

        yield return ("White", Common(new Part(Gpps, 93m, Resin: true)));
        yield return ("Black", Common(new Part("ADC001", 2.5m), new Part(Gpps, 90.5m, Resin: true)));
        yield return ("Red", Common(new Part("ADC004", 1.7m), new Part(Gpps, 91.3m, Resin: true)));

        foreach (var (colour, colourant) in OtherColours)
        {
            yield return (colour, Common(new Part(colourant, 2m), new Part(Gpps, 91m, Resin: true)));
        }
    }

    /// <summary>
    /// Normal and Lunch Box rolls: talc 0.4 kg on every 100 kg. White and black take part of
    /// their GPPS as recycled material of their own colour — 25% and 30% of it.
    /// </summary>
    private static IEnumerable<(string Colour, Part[] Parts)> NormalFormulas()
    {
        Part[] Common(params Part[] rest) =>
            [new(Nucleating, 1.5m), .. rest, new(Talc, 0.4m, OnTop: true)];

        yield return ("White", Common(
            new Part(Gpps, 73.875m, Resin: true),
            new Part(RawMaterialNames.RecycledWhiteCode, 24.625m, Resin: true)));
        yield return ("Black", Common(
            new Part("ADC001", 2.5m),
            new Part(Gpps, 67.2m, Resin: true),
            new Part(RawMaterialNames.RecycledBlackCode, 28.8m, Resin: true)));
        yield return ("Red", Common(new Part("ADC004", 1.7m), new Part(Gpps, 96.8m, Resin: true)));

        foreach (var (colour, colourant) in OtherColours)
        {
            yield return (colour, Common(new Part(colourant, 2m), new Part(Gpps, 96.5m, Resin: true)));
        }
    }

    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ColorsDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(RollFormulaSeeder));

        if (await db.RollFormulas.AnyAsync(cancellationToken))
        {
            return;
        }

        var author = await db.Set<ApplicationUser>().OrderBy(u => u.Id).FirstOrDefaultAsync(cancellationToken);
        if (author is null)
        {
            logger.LogWarning("No users exist yet, so the roll formulas were not seeded.");
            return;
        }

        var families = await db.RecipeFamilies.Where(f => f.IsActive).ToDictionaryAsync(f => f.Code, f => f.Id, cancellationToken);
        var colours = await db.Colors.ToDictionaryAsync(c => c.Name, c => c.Id, cancellationToken);
        var materials = await db.Materials.ToDictionaryAsync(m => m.Code, m => m.Id, cancellationToken);

        var plan = new List<(string FamilyCode, string Colour, Part[] Parts)>();
        plan.AddRange(AbsorbentFormulas().Select(f => ("Abs", f.Colour, f.Parts)));
        plan.AddRange(NormalFormulas().Select(f => ("N", f.Colour, f.Parts)));
        plan.AddRange(NormalFormulas().Select(f => ("LN", f.Colour, f.Parts)));

        var written = 0;
        foreach (var (familyCode, colour, parts) in plan)
        {
            var missing = parts.Select(p => p.MaterialCode).Where(code => !materials.ContainsKey(code)).ToList();
            if (!families.TryGetValue(familyCode, out var familyId) || !colours.TryGetValue(colour, out var colorId) || missing.Count > 0)
            {
                logger.LogWarning(
                    "Skipped the {Family} {Colour} roll formula: its recipe, colour or material(s) {Missing} are missing.",
                    familyCode,
                    colour,
                    string.Join(", ", missing));
                continue;
            }

            db.RollFormulas.Add(new RollFormula
            {
                RecipeFamilyId = familyId,
                ColorId = colorId,
                VersionNumber = 1,
                IsCurrent = true,
                CreatedByUserId = author.Id,
                CreatedAt = DateTimeOffset.UtcNow,
                Notes = "The formula as the factory gave it.",
                Ingredients = parts
                    .Select(p => new RollFormulaIngredient
                    {
                        MaterialId = materials[p.MaterialCode],
                        Percentage = p.Percentage,
                        AddedOnTop = p.OnTop,
                        IsResin = p.Resin,
                    })
                    .ToList(),
            });
            written++;
        }

        await db.SaveChangesAsync(cancellationToken);

        if (written > 0)
        {
            logger.LogInformation("Seeded {Count} roll formulas.", written);
        }
    }
}
