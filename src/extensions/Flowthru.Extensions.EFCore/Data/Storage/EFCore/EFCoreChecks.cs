using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Storage.EFCore;

/// <summary>
/// The checks EF Core bindings contribute (ADR 0012): resource checks on the
/// <see cref="DbContext"/> every item bound through it shares, and the
/// built-in checks with facet-only column-type drift reported as a warning.
/// </summary>
public static class EFCoreChecks
{
  /// <summary>The resource check that opens a connection to the context's database.</summary>
  public const string DatabaseShouldBeReachable = "database should be reachable";

  /// <summary>
  /// The resource check that builds the context's model and finds a usable
  /// key on every entity (no keyless entity, no array-typed key property).
  /// </summary>
  public const string EveryEntityShouldHaveAUsableKey = "every entity should have a usable key";

  /// <summary>
  /// The warning beside <see cref="BuiltinChecks.WriteTargetShouldBeReachable"/>:
  /// the table's column types match what the model maps, facets included.
  /// Only facet drift on the same base type (<c>numeric(18,6)</c> against
  /// <c>numeric</c>, <c>varchar(20)</c> against <c>varchar</c>) lands here,
  /// because writes still succeed against it. A different base type (a
  /// native enum against <c>integer</c>) fails at INSERT, so it fails
  /// <see cref="BuiltinChecks.WriteTargetShouldBeReachable"/> instead.
  /// </summary>
  public const string WriteTargetColumnTypesShouldMatchTheModel =
    "write target column types should match the model";

  /// <summary>
  /// The warning beside <see cref="BuiltinChecks.ShouldConformToSchema"/>:
  /// the stored table's column types match what the model maps, facets
  /// included. Only facet drift on the same base type (<c>numeric(18,6)</c>
  /// against <c>numeric</c>) lands here, because rows still read through it
  /// (issue #153). A different base type fails
  /// <see cref="BuiltinChecks.ShouldConformToSchema"/> instead.
  /// </summary>
  public const string ColumnTypesShouldMatchTheModel = "column types should match the model";

  /// <summary>
  /// The resource checks on <typeparamref name="TContext"/>'s database,
  /// keyed by the context factory every EF Core binding over it names. Run
  /// once per pre-flight however many items bind through the context.
  /// </summary>
  public static IReadOnlyList<ResourceCheck> For<TContext>()
    where TContext : DbContext => ResourceChecksOf<TContext>.Checks;

  /// <summary>
  /// The built-in checks of an EF Core item: <see cref="StructuralChecks{T}.Standard"/>,
  /// with facet-only column-type drift moved into a warning: on the write
  /// target <see cref="WriteTargetColumnTypesShouldMatchTheModel"/>, on the
  /// stored table <see cref="ColumnTypesShouldMatchTheModel"/>. Declared EF
  /// Core items get them from their binding, <c>ItemFactory</c>-built ones
  /// from their constructor.
  /// </summary>
  public static StructuralChecks<T> Structural<T>() => StructuralOf<T>.Checks;

  private static class StructuralOf<T>
  {
    internal static readonly StructuralChecks<T> Checks = StructuralChecks<T>
      .Standard.WithWriteTargetWarning(WriteTargetColumnTypesShouldMatchTheModel, IsFacetDrift)
      .WithReadWarning(ColumnTypesShouldMatchTheModel, IsFacetDrift);

    // The shape validator reports only facet-only column-type drift as
    // TypeMismatch.
    private static bool IsFacetDrift(ValidationError error) =>
      error.ErrorType == ValidationErrorType.TypeMismatch;
  }

  private static class ResourceChecksOf<TContext>
    where TContext : DbContext
  {
    internal static readonly IReadOnlyList<ResourceCheck> Checks = Resource
      .Of(ServiceDependency.Of<IDbContextFactory<TContext>>())
      .Using<IDbContextFactory<TContext>>()
      .Check(condition: CanConnect, label: DatabaseShouldBeReachable)
      .Check(condition: HasUsableKeys, label: EveryEntityShouldHaveAUsableKey);

    private static async Task<bool> CanConnect(
      IDbContextFactory<TContext> factory,
      CancellationToken ct
    )
    {
      await using var context = await factory.CreateDbContextAsync(ct).ConfigureAwait(false);
      // CanConnectAsync is the lightest probe EF Core exposes: open a
      // connection, run a trivial query, close.
      return await context.Database.CanConnectAsync(ct).ConfigureAwait(false)
        ? true
        : throw new InvalidOperationException(
          $"{typeof(TContext).Name} could not connect to {Describe(context)}"
        );
    }

    private static async Task<bool> HasUsableKeys(
      IDbContextFactory<TContext> factory,
      CancellationToken ct
    )
    {
      await using var context = await factory.CreateDbContextAsync(ct).ConfigureAwait(false);
      var findings = new List<string>();
      // Reading the model builds it, which surfaces orphaned mappings and
      // conflicting configuration as exceptions (reported as the failure).
      foreach (var entityType in context.Model.GetEntityTypes())
      {
        // Owned entities share their owner's key.
        if (entityType.IsOwned())
          continue;
        var key = entityType.FindPrimaryKey();
        if (key is null)
        {
          findings.Add($"'{entityType.ClrType.Name}' has no primary key");
          continue;
        }
        if (key.Properties.FirstOrDefault(p => p.ClrType.IsArray) is { } arrayKey)
        {
          findings.Add(
            $"'{entityType.ClrType.Name}' uses the array property '{arrayKey.Name}' as a key, "
              + "which breaks change tracking (arrays compare by reference)"
          );
        }
      }
      return findings.Count == 0
        ? true
        : throw new InvalidOperationException(string.Join("; ", findings));
    }

    private static string Describe(DbContext context)
    {
      try
      {
        var connection = context.Database.GetDbConnection();
        return string.IsNullOrEmpty(connection.DataSource)
          ? connection.Database
          : $"{connection.DataSource}/{connection.Database}";
      }
      catch (Exception)
      {
        return "its database";
      }
    }
  }
}
