using Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.OutputAdapters.DataAccess.Configurations;

public class ReleaseAnnouncementEntityConfiguration : IEntityTypeConfiguration<ReleaseAnnouncement>
{
    public void Configure(EntityTypeBuilder<ReleaseAnnouncement> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .ValueGeneratedOnAdd();

        builder.Property(x => x.FromVersion).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ToVersion).HasMaxLength(64).IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.WrittenBy).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Text).HasMaxLength(4096);
        builder.Property(x => x.Model).HasMaxLength(256);
        builder.PrimitiveCollection(x => x.FailedModels).IsRequired();
        builder.Property(x => x.LastError).HasMaxLength(1024);
        builder.Property(x => x.ReplacedByVersion).HasMaxLength(64);
        builder.Property(x => x.CreatedAt).IsRequired();

        builder.UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(x => x.DomainEvents);
        builder.Ignore(x => x.IsOpen);
        builder.Ignore(x => x.IsSettled);

        builder.HasIndex(x => x.ToVersion);
    }
}
