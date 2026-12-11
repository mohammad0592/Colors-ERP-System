using Colors.Domain.Entities.Recipes;
using Colors.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Colors.Infrastructure.Persistence.Configurations;

public class RecipeFamilyConfiguration : IEntityTypeConfiguration<RecipeFamily>
{
    public void Configure(EntityTypeBuilder<RecipeFamily> builder)
    {
        builder.ToTable("RecipeFamilies");

        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        // Not unique in the database: the retired Black families still carry N and Abs,
        // the same as Normal and Absorbent, because the rolls made with them say so. The
        // service keeps the codes of the families in use apart.
        builder.Property(e => e.Code).IsRequired().HasMaxLength(10);
        builder.Property(e => e.Description).HasMaxLength(500);

        builder.HasIndex(e => e.Name).IsUnique().HasDatabaseName("ux_recipe_families_name");
    }
}

public class RecipeVersionConfiguration : IEntityTypeConfiguration<RecipeVersion>
{
    public void Configure(EntityTypeBuilder<RecipeVersion> builder)
    {
        builder.ToTable("RecipeVersions");

        builder.Property(e => e.Notes).HasMaxLength(1000);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);

        // The number the factory says out loud. Unique across every family and never
        // reused, so "recipe 8" always means the same formula.
        builder.HasIndex(e => e.RecipeNumber)
            .IsUnique()
            .HasDatabaseName("ux_recipe_versions_number");

        builder.HasIndex(e => new { e.RecipeFamilyId, e.VersionNumber })
            .IsUnique()
            .HasDatabaseName("ux_recipe_versions_family_version");

        // Exactly one Current version per family (specification section 5). A partial
        // index enforces it in the database, so two administrators promoting at the
        // same moment cannot both succeed.
        builder.HasIndex(e => e.RecipeFamilyId)
            .IsUnique()
            .HasFilter("\"Status\" = 'Current'")
            .HasDatabaseName("ux_recipe_versions_one_current_per_family");

        builder.HasOne(e => e.Family)
            .WithMany(f => f.Versions)
            .HasForeignKey(e => e.RecipeFamilyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class RecipeIngredientConfiguration : IEntityTypeConfiguration<RecipeIngredient>
{
    public void Configure(EntityTypeBuilder<RecipeIngredient> builder)
    {
        builder.ToTable("RecipeIngredients");

        // Percentages carry two decimals — the factory writes 1.5, 2.25, never finer.
        builder.Property(e => e.TargetPercentage).HasPrecision(9, 2);

        // A material may appear once per version — two GPPS rows would be ambiguous.
        builder.HasIndex(e => new { e.RecipeVersionId, e.MaterialId })
            .IsUnique()
            .HasDatabaseName("ux_recipe_ingredients_version_material");

        // Ingredients belong to their version and have no meaning without it. Only
        // drafts are ever deleted, so this cascade never touches production history.
        builder.HasOne<RecipeVersion>()
            .WithMany(v => v.Ingredients)
            .HasForeignKey(e => e.RecipeVersionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.Material)
            .WithMany()
            .HasForeignKey(e => e.MaterialId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class RollFormulaConfiguration : IEntityTypeConfiguration<RollFormula>
{
    public void Configure(EntityTypeBuilder<RollFormula> builder)
    {
        builder.ToTable("RollFormulas", t =>
            t.HasCheckConstraint("ck_roll_formulas_version_positive", "\"VersionNumber\" > 0"));

        builder.Property(e => e.Notes).HasMaxLength(500);

        // One current formula for a main recipe in a colour (section 19.52). Two would leave
        // the screen to guess which one the factory means.
        builder.HasIndex(e => new { e.RecipeFamilyId, e.ColorId })
            .IsUnique()
            .HasFilter("\"IsCurrent\"")
            .HasDatabaseName("ux_roll_formulas_current");

        builder.HasIndex(e => new { e.RecipeFamilyId, e.ColorId, e.VersionNumber })
            .IsUnique()
            .HasDatabaseName("ux_roll_formulas_version");

        builder.HasOne(e => e.Family)
            .WithMany()
            .HasForeignKey(e => e.RecipeFamilyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Color)
            .WithMany()
            .HasForeignKey(e => e.ColorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(e => e.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(e => e.Ingredients)
            .WithOne()
            .HasForeignKey(i => i.RollFormulaId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class RollFormulaIngredientConfiguration : IEntityTypeConfiguration<RollFormulaIngredient>
{
    public void Configure(EntityTypeBuilder<RollFormulaIngredient> builder)
    {
        builder.ToTable("RollFormulaIngredients", t =>
            t.HasCheckConstraint("ck_roll_formula_ingredients_positive", "\"Percentage\" > 0"));

        builder.Property(e => e.Percentage).HasPrecision(9, 4);

        builder.HasIndex(e => new { e.RollFormulaId, e.MaterialId })
            .IsUnique()
            .HasDatabaseName("ux_roll_formula_ingredients_material");

        builder.HasOne(e => e.Material)
            .WithMany()
            .HasForeignKey(e => e.MaterialId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class RollGeneralCodeConfiguration : IEntityTypeConfiguration<RollGeneralCode>
{
    public void Configure(EntityTypeBuilder<RollGeneralCode> builder)
    {
        builder.ToTable("RollGeneralCodes");

        builder.Property(e => e.Code).IsRequired().HasMaxLength(20);
        builder.Property(e => e.ArabicName).HasMaxLength(150);

        // One code names one kind of roll, and one kind of roll has one code (section 19.55).
        builder.HasIndex(e => e.Code).IsUnique().HasDatabaseName("ux_roll_general_codes_code");
        builder.HasIndex(e => new { e.RecipeFamilyId, e.ColorId })
            .IsUnique()
            .HasDatabaseName("ux_roll_general_codes_kind");

        builder.HasOne(e => e.Family)
            .WithMany()
            .HasForeignKey(e => e.RecipeFamilyId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Color)
            .WithMany()
            .HasForeignKey(e => e.ColorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
