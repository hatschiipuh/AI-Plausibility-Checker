using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ClaimMemoryService.Infrastructure;

// SQLite stores a DateTime without its kind, so a value read back is "unspecified" and JSON
// serializes it without the UTC marker. All timestamps are UTC, and this converter restores that.
public sealed class UtcDateTimeConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeConverter()
        : base(
            value => value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value,
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
    }
}
