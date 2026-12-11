using Microsoft.EntityFrameworkCore;
using SpaceflightsStagingSchema.Data._02_Intermediate.Schemas;

namespace SpaceflightsStagingSchema.Data;

/// <summary>
/// EF Core context for the <c>staging</c> schema: where the staged
/// production items (<see cref="ProductionCatalog.Companies"/>,
/// <see cref="ProductionCatalog.Shuttles"/>, <see cref="ProductionCatalog.Reviews"/>)
/// are written and audited before Flowthru publishes them into
/// <c>public</c>.
/// </summary>
/// <remarks>
/// The tables mirror production's, without its foreign keys: the audit
/// reads the rows here, and publishing into <c>public</c> is where the keys
/// are enforced. A run creates the schema when it is missing and records
/// that it did, so <c>flowthru clean</c> may drop it later.
/// </remarks>
public class StagingDbContext : DbContext
{
  /// <summary>The schema this context's tables live in.</summary>
  public const string SchemaName = "staging";

  public StagingDbContext(DbContextOptions<StagingDbContext> options)
    : base(options) { }

  public DbSet<PreprocessedCompanySchema> Companies => Set<PreprocessedCompanySchema>();
  public DbSet<PreprocessedShuttleSchema> Shuttles => Set<PreprocessedShuttleSchema>();
  public DbSet<PreprocessedReviewSchema> Reviews => Set<PreprocessedReviewSchema>();

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    base.OnModelCreating(modelBuilder);
    modelBuilder.HasDefaultSchema(SchemaName);
    PreprocessedTables.Configure(modelBuilder);
  }
}
