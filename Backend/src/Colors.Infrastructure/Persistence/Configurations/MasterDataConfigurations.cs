using Colors.Domain.Entities.MasterData;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Colors.Infrastructure.Persistence.Configurations;

/// <summary>
/// Table shapes for the master data, specification section 4.
///
/// Every name is unique within its table, enforced by the database — application
/// checks alone lose the race when two administrators save at once. Deletes are
/// restricted everywhere: master data is deactivated, never removed, so history
/// keeps resolving.
/// </summary>
public class ProductionLineConfiguration : IEntityTypeConfiguration<ProductionLine>
{
    public void Configure(EntityTypeBuilder<ProductionLine> builder)
    {
        builder.ToTable("ProductionLines");
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.HasIndex(e => e.Name).IsUnique().HasDatabaseName("ux_production_lines_name");
    }
}

public class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> builder)
    {
        builder.ToTable("Shifts");
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.HasIndex(e => e.Name).IsUnique().HasDatabaseName("ux_shifts_name");
    }
}

public class UnitConfiguration : IEntityTypeConfiguration<Unit>
{
    public void Configure(EntityTypeBuilder<Unit> builder)
    {
        builder.ToTable("Units");
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.Property(e => e.Symbol).IsRequired().HasMaxLength(10);
        builder.HasIndex(e => e.Name).IsUnique().HasDatabaseName("ux_units_name");
    }
}

public class MaterialCategoryConfiguration : IEntityTypeConfiguration<MaterialCategory>
{
    public void Configure(EntityTypeBuilder<MaterialCategory> builder)
    {
        builder.ToTable("MaterialCategories");
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.HasIndex(e => e.Name).IsUnique().HasDatabaseName("ux_material_categories_name");
    }
}

public class ColorConfiguration : IEntityTypeConfiguration<Color>
{
    public void Configure(EntityTypeBuilder<Color> builder)
    {
        builder.ToTable("Colors");
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        // One capital letter for the roll code: W, G, Y, B.
        builder.Property(e => e.Code).IsRequired().HasMaxLength(1);
        builder.HasIndex(e => e.Name).IsUnique().HasDatabaseName("ux_colors_name");
        builder.HasIndex(e => e.Code).IsUnique().HasDatabaseName("ux_colors_code");
    }
}

public class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("Products", t =>
        {
            // A thickness is more than nothing, and a range cannot end before it starts.
            // Either end may be missing on its own: "more than 3 mm" has no top.
            t.HasCheckConstraint(
                "ck_products_thickness_range",
                "(\"MinThickness\" IS NULL OR \"MinThickness\" > 0) "
                + "AND (\"MaxThickness\" IS NULL OR \"MaxThickness\" > 0) "
                + "AND (\"MinThickness\" IS NULL OR \"MaxThickness\" IS NULL "
                + "OR \"MinThickness\" <= \"MaxThickness\")");

            // A piece's weight range for quality samples (section 19.46): both ends or
            // neither, each more than nothing, and the bottom not above the top.
            t.HasCheckConstraint(
                "ck_products_piece_weight_range",
                "(\"MinPieceWeight\" IS NULL AND \"MaxPieceWeight\" IS NULL) "
                + "OR (\"MinPieceWeight\" > 0 AND \"MaxPieceWeight\" >= \"MinPieceWeight\")");
        });
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.Property(e => e.ArabicName).HasMaxLength(100);

        // The same precision as the readings it is compared with.
        builder.Property(e => e.MinThickness).HasPrecision(9, 3);
        builder.Property(e => e.MaxThickness).HasPrecision(9, 3);
        builder.Property(e => e.MinPieceWeight).HasPrecision(9, 3);
        builder.Property(e => e.MaxPieceWeight).HasPrecision(9, 3);
        builder.HasIndex(e => e.Name).IsUnique().HasDatabaseName("ux_products_name");



        builder.HasOne(e => e.ProductType)
            .WithMany()
            .HasForeignKey(e => e.ProductTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        // Restrict, so a main recipe that products are made from cannot be deleted from
        // under them — it is retired instead.
        builder.HasOne(e => e.RecipeFamily)
            .WithMany()
            .HasForeignKey(e => e.RecipeFamilyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ProductColourCodeConfiguration : IEntityTypeConfiguration<ProductColourCode>
{
    public void Configure(EntityTypeBuilder<ProductColourCode> builder)
    {
        builder.ToTable("ProductColourCodes");
        builder.Property(e => e.Code).IsRequired().HasMaxLength(20);

        // One code names one kind of bag, so a code is never on two rows.
        builder.HasIndex(e => e.Code).IsUnique().HasDatabaseName("ux_product_colour_codes_code");

        // One code for each product in each colour, and one for "every colour". Nulls are
        // not distinct here, or a product could be given two every-colour codes.
        builder.HasIndex(e => new { e.ProductId, e.ColorId })
            .IsUnique()
            .AreNullsDistinct(false)
            .HasDatabaseName("ux_product_colour_codes_product_colour");

        // Gone with the product or the colour only if those could be deleted, which they
        // cannot once used — restrict, like the rest of the master data.
        builder.HasOne(e => e.Product)
            .WithMany()
            .HasForeignKey(e => e.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Color)
            .WithMany()
            .HasForeignKey(e => e.ColorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ProductTypeConfiguration : IEntityTypeConfiguration<ProductType>
{
    public void Configure(EntityTypeBuilder<ProductType> builder)
    {
        builder.ToTable("ProductTypes");
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.HasIndex(e => e.Name).IsUnique().HasDatabaseName("ux_product_types_name");
    }
}

public class MaterialConfiguration : IEntityTypeConfiguration<Material>
{
    public void Configure(EntityTypeBuilder<Material> builder)
    {
        // A colour only means something on a material the recycler makes.
        builder.ToTable("Materials", t => t.HasCheckConstraint(
            "ck_materials_recycled_colour",
            "\"RecycledColorId\" IS NULL OR \"IsRecycledOutput\""));

        builder.Property(e => e.Code).IsRequired().HasMaxLength(20);
        builder.Property(e => e.Name).IsRequired().HasMaxLength(100);
        builder.Property(e => e.ArabicName).HasMaxLength(150);
        builder.Property(e => e.Notes).HasMaxLength(500);

        // Four decimals: a small bag weighs 0.0475 kg, and three would round it wrong.
        builder.Property(e => e.MinQuantity).HasPrecision(18, 4);
        builder.Property(e => e.UnitWeight).HasPrecision(18, 4);

        builder.Property(e => e.CountedAs).HasConversion<string>().HasMaxLength(20);

        // The code is the identity the system relies on, never the name.
        builder.HasIndex(e => e.Code).IsUnique().HasDatabaseName("ux_materials_code");

        // Only one material can be "the large bag". Two rows claiming it would make the
        // count ambiguous, and the system would silently pick whichever came first.
        builder.HasIndex(e => e.CountedAs)
            .IsUnique()
            .HasFilter("\"CountedAs\" <> 'None'")
            .HasDatabaseName("ux_materials_counted_as");

        // And a recycled container goes into exactly one pile (specification section 19.72):
        // one material for each colour that has its own, and one for all the others.
        builder.HasIndex(e => e.IsRecycledOutput)
            .IsUnique()
            .HasFilter("\"IsRecycledOutput\" AND \"RecycledColorId\" IS NULL")
            .HasDatabaseName("ux_materials_recycled_output");

        builder.HasIndex(e => e.RecycledColorId)
            .IsUnique()
            .HasDatabaseName("ux_materials_recycled_colour");

        builder.HasOne(e => e.RecycledColor)
            .WithMany()
            .HasForeignKey(e => e.RecycledColorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.Category)
            .WithMany()
            .HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(e => e.BaseUnit)
            .WithMany()
            .HasForeignKey(e => e.BaseUnitId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class MaterialPackagingConfiguration : IEntityTypeConfiguration<MaterialPackaging>
{
    public void Configure(EntityTypeBuilder<MaterialPackaging> builder)
    {
        builder.ToTable("MaterialPackagings");

        builder.Property(e => e.QuantityInBaseUnit).HasPrecision(18, 4);

        // One row per pack unit per material — "bag of GPPS" cannot be defined twice.
        builder.HasIndex(e => new { e.MaterialId, e.UnitId })
            .IsUnique()
            .HasDatabaseName("ux_material_packagings_material_unit");

        // Pack sizes belong to their material and die with it. Materials themselves
        // are never deleted, so this cascade exists only for completeness.
        builder.HasOne<Material>()
            .WithMany(m => m.Packagings)
            .HasForeignKey(e => e.MaterialId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(e => e.Unit)
            .WithMany()
            .HasForeignKey(e => e.UnitId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
