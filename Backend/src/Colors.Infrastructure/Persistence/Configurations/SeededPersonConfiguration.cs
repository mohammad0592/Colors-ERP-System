using Colors.Infrastructure.Persistence.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Colors.Infrastructure.Persistence.Configurations;

public class SeededPersonConfiguration : IEntityTypeConfiguration<SeededPerson>
{
    public void Configure(EntityTypeBuilder<SeededPerson> builder)
    {
        builder.ToTable("SeededPeople");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Key).IsRequired().HasMaxLength(120);
        builder.HasIndex(p => p.Key).IsUnique();
    }
}
