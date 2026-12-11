using Flowthru.Data.Schema;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;

/// <summary>A row with an <c>UpdatedAt</c> timestamp, for fingerprints and transient items.</summary>
[FlowthruSchema]
public partial record StampedRecord
{
  public required int Id { get; init; }
  public required string Name { get; init; }
  public required DateTime UpdatedAt { get; init; }

  /// <summary>A row stamped <paramref name="minute"/> minutes into 2026 (UTC).</summary>
  public static StampedRecord At(int id, string name, int minute) =>
    new()
    {
      Id = id,
      Name = name,
      UpdatedAt = new DateTime(2026, 1, 1, 0, minute, 0, DateTimeKind.Utc),
    };
}

/// <summary>One table of <see cref="StampedRecord"/>s, and a single-row table of them.</summary>
public sealed class StampedDbContext(DbContextOptions<StampedDbContext> options)
  : DbContext(options)
{
  public DbSet<StampedRecord> Records => Set<StampedRecord>();

  protected override void OnModelCreating(ModelBuilder modelBuilder) =>
    modelBuilder.Entity<StampedRecord>(e =>
    {
      e.HasKey(r => r.Id);
      e.ToTable("stamped_records");
    });
}
