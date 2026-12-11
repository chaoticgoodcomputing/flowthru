using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// Where an EF Core item's derived staging item lives: its entity's table
/// (and every entity sharing that table) moved to a staging schema, or on a
/// provider without schemas (SQLite), to a table of the same name with
/// <see cref="TableSuffix"/> in the same database. One context type
/// addresses both: a staging context is the item's own context type built
/// over options that rewrite the model, cached under its own model key.
/// </summary>
/// <remarks>
/// The staging table has the item's columns, keys and indexes, but no
/// foreign keys: the audit reads the staged rows, and the keys are enforced
/// when they are published into the item's table.
/// </remarks>
internal static class EFCoreStagingTables
{
  /// <summary>The suffix of a staging table on a provider without schemas.</summary>
  public const string TableSuffix = "_staging";

  /// <summary>The suffix of a staging schema named after the item's schema.</summary>
  public const string SchemaSuffix = "_staging";

  /// <summary>The staging schema of a table in a model that names no schema.</summary>
  public const string DefaultSchema = "staging";

  /// <summary>
  /// The staging schema of a table in <paramref name="schema"/>:
  /// <c>{schema}_staging</c>, or <see cref="DefaultSchema"/> when the model
  /// names none (the connection's default schema).
  /// </summary>
  public static string SchemaFor(string? schema) =>
    string.IsNullOrEmpty(schema) ? DefaultSchema : schema + SchemaSuffix;

  /// <summary>
  /// The staging placement <paramref name="context"/> was built with, or
  /// <c>null</c> for an item's own context.
  /// </summary>
  public static EFCoreStagingOptionsExtension? Of(DbContext context)
  {
    try
    {
      return context.GetService<IDbContextOptions>().FindExtension<EFCoreStagingOptionsExtension>();
    }
    catch (InvalidOperationException)
    {
      return null;
    }
  }

  /// <summary><c>true</c> on a provider with no schemas (SQLite), where staging is a suffixed table.</summary>
  public static bool HasNoSchemas(DbContext context) =>
    context.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;

  /// <summary>
  /// Move <paramref name="entity"/>'s table, and the table of every entity
  /// that shares it (owned types, a hierarchy's root), to its staging place.
  /// </summary>
  public static void Redirect(IMutableModel model, Type entity, string? schema)
  {
    if (model.FindEntityType(entity) is not { } target || target.GetTableName() is not { } table)
      return; // a view or a query-backed entity has no table of its own
    var original = target.GetSchema();
    var sharing = model
      .GetEntityTypes()
      .Where(e => e.BaseType is null && e.GetTableName() == table && e.GetSchema() == original)
      .ToList();
    foreach (var shared in sharing)
    {
      if (schema is null)
        shared.SetTableName(table + TableSuffix);
      else
        shared.SetSchema(schema);
    }
  }
}

/// <summary>
/// The options of a staging context: which entity's table moves, and where.
/// Every staging context shares one internal service provider; the model
/// cache keys on the placement (<see cref="EFCoreStagingModelCacheKeyFactory"/>).
/// </summary>
/// <param name="Entity">The entity whose table moves.</param>
/// <param name="Schema">The staging schema; <c>null</c> for a suffixed table in the same schema.</param>
internal sealed record EFCoreStagingOptionsExtension(Type Entity, string? Schema)
  : IDbContextOptionsExtension
{
  private DbContextOptionsExtensionInfo? _info;

  public DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

  public void ApplyServices(IServiceCollection services) { }

  public void Validate(IDbContextOptions options) { }

  private sealed class ExtensionInfo(EFCoreStagingOptionsExtension extension)
    : DbContextOptionsExtensionInfo(extension)
  {
    private EFCoreStagingOptionsExtension Staging => (EFCoreStagingOptionsExtension)Extension;

    public override bool IsDatabaseProvider => false;

    public override string LogFragment =>
      $"FlowthruStaging={Staging.Entity.Name}@{Staging.Schema ?? EFCoreStagingTables.TableSuffix} ";

    public override int GetServiceProviderHashCode() => 0;

    public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) =>
      other is ExtensionInfo;

    public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) =>
      debugInfo["Flowthru:Staging"] = $"{Staging.Entity.FullName}@{Staging.Schema}";
  }
}

/// <summary>
/// Builds the model as the context's own <c>OnModelCreating</c> does, then
/// moves the staged entity's table to its staging place.
/// </summary>
internal sealed class EFCoreStagingModelCustomizer(ModelCustomizerDependencies dependencies)
  : ModelCustomizer(dependencies)
{
  public override void Customize(ModelBuilder modelBuilder, DbContext context)
  {
    base.Customize(modelBuilder, context);
    if (EFCoreStagingTables.Of(context) is { } staging)
      EFCoreStagingTables.Redirect(modelBuilder.Model, staging.Entity, staging.Schema);
  }
}

/// <summary>
/// Keys a staging context's model on its placement as well as its type, so
/// one context type caches its own model and each staging model apart.
/// </summary>
internal sealed class EFCoreStagingModelCacheKeyFactory : IModelCacheKeyFactory
{
  public object Create(DbContext context, bool designTime) =>
    EFCoreStagingTables.Of(context) is { } staging
      ? (context.GetType(), staging.Entity, staging.Schema, designTime)
      : new ModelCacheKey(context, designTime);
}

/// <summary>
/// Creates staging contexts: <typeparamref name="TContext"/> over the options
/// the item's own factory gives, with the model rewritten to address the
/// staging table. Built when the staging item binds, with no I/O.
/// </summary>
/// <typeparam name="TContext">The item's context type.</typeparam>
internal sealed class EFCoreStagingContextFactory<TContext> : IDbContextFactory<TContext>
  where TContext : DbContext
{
  private readonly Func<TContext> _create;

  /// <param name="inner">The item's own context factory.</param>
  /// <param name="entity">The entity whose table stages.</param>
  /// <param name="stagingSchema">The staging schema the binding names; <c>null</c> derives it.</param>
  /// <param name="services">The host's services, for the context's other constructor arguments.</param>
  /// <exception cref="InvalidOperationException">The context can't stage in a derived table.</exception>
  public EFCoreStagingContextFactory(
    IDbContextFactory<TContext> inner,
    Type entity,
    string? stagingSchema,
    IServiceProvider? services
  )
  {
    using var probe = inner.CreateDbContext();
    var name = typeof(TContext).Name;
    if (!probe.Database.IsRelational())
      throw new InvalidOperationException(
        $"{name} uses {probe.Database.ProviderName}, which has no tables, so EF Core can't derive "
          + "a staging table for it. Give the staging item's binding with .Staged(b => …)."
      );
    var options = probe.GetService<IDbContextOptions>();
    var replaced = options.FindExtension<CoreOptionsExtension>()?.ReplacedServices;
    if (
      replaced?.Keys.Any(k =>
        k.Item1 == typeof(IModelCustomizer) || k.Item1 == typeof(IModelCacheKeyFactory)
      ) == true
    )
      throw new InvalidOperationException(
        $"{name}'s options replace IModelCustomizer or IModelCacheKeyFactory, which a derived "
          + "staging table needs. Give the staging item's binding with .Staged(b => …)."
      );

    string? schema;
    if (EFCoreStagingTables.HasNoSchemas(probe))
    {
      if (stagingSchema is not null)
        throw new InvalidOperationException(
          $"{name} uses {probe.Database.ProviderName}, which has no schemas, so WithStagingSchema "
            + $"doesn't apply; its staging table is the table's name with "
            + $"'{EFCoreStagingTables.TableSuffix}' in the same database."
        );
      schema = null;
    }
    else
    {
      schema =
        stagingSchema
        ?? EFCoreStagingTables.SchemaFor(probe.Model.FindEntityType(entity)?.GetSchema());
    }

    var builder = new DbContextOptionsBuilder<TContext>(
      new DbContextOptions<TContext>(options.Extensions.ToDictionary(e => e.GetType()))
    );
    builder.ReplaceService<IModelCustomizer, EFCoreStagingModelCustomizer>();
    builder.ReplaceService<IModelCacheKeyFactory, EFCoreStagingModelCacheKeyFactory>();
    ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
      new EFCoreStagingOptionsExtension(entity, schema)
    );
    var staging = builder.Options;
    _create = services is null
      ? () =>
        (TContext)(
          Activator.CreateInstance(typeof(TContext), staging)
          ?? throw new InvalidOperationException($"{name} couldn't be created.")
        )
      : () => ActivatorUtilities.CreateInstance<TContext>(services, staging);
    try
    {
      using var check = _create();
    }
    catch (Exception ex) when (ex is MissingMethodException or InvalidOperationException)
    {
      throw new InvalidOperationException(
        $"{name} can't be created over the staging table's options: EF Core derives a staging "
          + $"table only for a context with a constructor taking DbContextOptions<{name}>. Give "
          + "the staging item's binding with .Staged(b => …).",
        ex
      );
    }
  }

  /// <inheritdoc/>
  public TContext CreateDbContext() => _create();
}
