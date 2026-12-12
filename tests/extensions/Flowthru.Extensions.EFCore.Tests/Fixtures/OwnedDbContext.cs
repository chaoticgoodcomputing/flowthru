using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests.Fixtures;

/// <summary>A nested record stored in its owner's table (<c>OwnsOne</c>).</summary>
public sealed record Measurements
{
  public required double Mass { get; init; }
  public required string Unit { get; init; }
  public required Calibration Calibration { get; init; }
}

/// <summary>A record owned by an owned record, stored in the same table.</summary>
public sealed record Calibration
{
  public required int Year { get; init; }
}

/// <summary>An owned record that may be null, with only nullable properties.</summary>
public sealed record Annotation
{
  public string? Text { get; init; }
}

/// <summary>A row with an owned record, as the Spaceflights examples' feature rows have.</summary>
public sealed record Sample
{
  public required int Id { get; init; }
  public required string Label { get; init; }
  public required Measurements Measurements { get; init; }
  public Annotation? Note { get; init; }
}

/// <summary>
/// A row whose owned record may be null and has an <c>int</c>: a bulk copy
/// would write a null one as zeros.
/// </summary>
public sealed record Reading
{
  public required int Id { get; init; }
  public Calibration? Calibration { get; init; }
}

/// <summary>A row with an owned collection, which a bulk copy can't write.</summary>
public sealed class Batch
{
  public int Id { get; init; }
  public List<Measurements> Readings { get; init; } = [];
}

/// <summary>
/// A context whose <see cref="Sample"/> owns <see cref="Measurements"/> (and
/// it a <see cref="Calibration"/>) in the same table, and whose
/// <see cref="Batch"/> owns a collection.
/// </summary>
public sealed class OwnedDbContext(DbContextOptions<OwnedDbContext> options) : DbContext(options)
{
  public DbSet<Sample> Samples => Set<Sample>();
  public DbSet<Batch> Batches => Set<Batch>();
  public DbSet<Reading> Readings => Set<Reading>();

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<Sample>(entity =>
    {
      entity.Property(e => e.Id).ValueGeneratedNever();
      entity.OwnsOne(e => e.Measurements, m => m.OwnsOne(x => x.Calibration));
      entity.OwnsOne(e => e.Note);
    });
    modelBuilder.Entity<Reading>(entity =>
    {
      entity.Property(e => e.Id).ValueGeneratedNever();
      entity.OwnsOne(e => e.Calibration);
    });
    modelBuilder.Entity<Batch>(entity =>
      entity.OwnsMany(e => e.Readings, r => r.OwnsOne(x => x.Calibration))
    );
  }
}

/// <summary>Minimal factory over fixed options.</summary>
public sealed class OwnedDbContextFactory(DbContextOptions<OwnedDbContext> options)
  : IDbContextFactory<OwnedDbContext>
{
  public OwnedDbContext CreateDbContext() => new(options);
}
