using ClaimMemoryService.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ClaimMemoryService.Infrastructure.EntityConfigurations;

public sealed class ClaimConfiguration : IEntityTypeConfiguration<Claim>
{
    public void Configure(EntityTypeBuilder<Claim> builder)
    {
        builder.HasKey(claim => claim.Id);
        builder.Property(claim => claim.Category).HasConversion<string>();
        builder.Property(claim => claim.Subject).HasConversion<string>();
        builder.Property(claim => claim.Status).HasConversion<string>();
        builder.Property(claim => claim.PreviousStatus).HasConversion<string>();
        builder.Property(claim => claim.Text).IsRequired();
        builder.Property(claim => claim.Embedding).IsRequired();
        builder.Property(claim => claim.EmbeddingModel).IsRequired();
        builder.HasIndex(claim => new { claim.UserId, claim.Status });
        builder.HasIndex(claim => new { claim.UserId, claim.SupersedesClaimId });
        builder.HasIndex(claim => new { claim.UserId, claim.CreatedInValidationId });
    }
}
