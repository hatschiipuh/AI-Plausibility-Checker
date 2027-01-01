using BusinessService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BusinessService.Infrastructure.EntityConfigurations;

public sealed class ValidationStepConfiguration : IEntityTypeConfiguration<ValidationStep>
{
    public void Configure(EntityTypeBuilder<ValidationStep> builder)
    {
        builder.HasOne(s => s.Validation)
            .WithMany(v => v.Steps)
            .HasForeignKey(s => s.ValidationId);

        // A validation has exactly one step per position.
        builder.HasIndex(s => new { s.ValidationId, s.Sequence })
            .IsUnique();
    }
}
