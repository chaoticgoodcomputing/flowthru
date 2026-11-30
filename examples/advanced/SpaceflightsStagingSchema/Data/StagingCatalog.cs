using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;

namespace SpaceflightsStagingSchema.Data;

/// <summary>
/// Catalog of intermediate tables in the ephemeral PostgreSQL <c>staging</c>
/// schema. The host provisions the schema before each run and drops it after
/// (<c>UseEphemeralSchema&lt;StagingDbContext&gt;</c> in <c>Program.cs</c>), so
/// the catalog itself takes no constructor arguments.
/// </summary>
/// <remarks>
/// <para>
/// Items use <see cref="DbScope.Explicit(string)"/> with the
/// <see cref="SharedScope"/> name shared across <see cref="ProductionCatalog"/>.
/// Identical scope on both sides of the staging→production boundary unlocks
/// the framework's fused <c>INSERT-FROM-SELECT</c> path during promotion: no
/// rows materialize in C#; the database performs the JOIN and the INSERT in a
/// single server-side statement.
/// </para>
/// </remarks>
public partial class StagingCatalog : CatalogAbstract
{
  /// <summary>
  /// Shared <see cref="DbScope"/> name for staging and production items.
  /// </summary>
  public const string SharedScope = "spaceflights";
}
