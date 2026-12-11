using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;

namespace SpaceflightsStagingSchema.Data;

/// <summary>
/// Catalog of the preprocessed tables DataProcessing lands in PostgreSQL's
/// <c>landing</c> schema (<see cref="LandingDbContext"/>).
/// </summary>
/// <remarks>
/// <para>
/// Every item in the database uses <see cref="DbScope.Explicit(string)"/>
/// with <see cref="SharedScope"/>. One scope across <c>landing</c>,
/// <c>staging</c> and <c>public</c> lets a step that returns a query over one
/// table write another server-side, and lets Flowthru publish a staged item
/// with a single <c>INSERT … SELECT</c>: no rows pass through .NET.
/// </para>
/// </remarks>
public partial class LandingCatalog : CatalogAbstract
{
  /// <summary>
  /// The <see cref="DbScope"/> name every item in the spaceflights database
  /// shares.
  /// </summary>
  public const string SharedScope = "spaceflights";
}
