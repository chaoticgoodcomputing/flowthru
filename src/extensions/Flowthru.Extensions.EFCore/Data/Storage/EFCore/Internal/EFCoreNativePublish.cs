using System.Data;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// The native publish of an EF Core table (<see cref="ISupportsNativePublish"/>):
/// a staging table in the same database is copied in with one
/// <c>DELETE</c> and one <c>INSERT … SELECT</c>, inside a transaction Core
/// publishes (commits) or discards (rolls back). The rows never leave the
/// database, and the staging table keeps them.
/// </summary>
/// <remarks>
/// Offered on PostgreSQL and SQLite, whose <c>INSERT</c> takes the key
/// values the staging table holds. Two tables pair when they map the same
/// entity type to the same columns in the same database (provider, data
/// source and database), in different places. A read-only view, a
/// provider that can't hold the transaction, and a private in-memory SQLite
/// database never pair.
/// </remarks>
internal sealed class EFCoreNativePublish : ISupportsNativePublish
{
  private static readonly string[] Providers =
  [
    "Npgsql.EntityFrameworkCore.PostgreSQL",
    "Microsoft.EntityFrameworkCore.Sqlite",
  ];

  private readonly Func<DbContext> _open;
  private readonly Type _entity;
  private readonly bool _available;
  private readonly string _identity = string.Empty;
  private readonly string? _sharedIdentity;
  private readonly (string? Schema, string Name) _table;
  private readonly string _qualified = string.Empty;
  private readonly IReadOnlyList<string> _columns = [];
  private readonly ISqlGenerationHelper? _sql;

  /// <param name="open">Opens a context over the table, which the caller disposes.</param>
  /// <param name="entity">The entity type the table maps.</param>
  /// <param name="writable"><c>false</c> for a read-only view, which never pairs.</param>
  public EFCoreNativePublish(Func<DbContext> open, Type entity, bool writable)
  {
    _open = open;
    _entity = entity;
    using var probe = open();
    if (
      !writable
      || !Providers.Contains(probe.Database.ProviderName)
      || !EFCoreStaging.CanStage(probe)
      || EFCoreStagingTransaction.IsPrivateInMemory(probe.Database.GetDbConnection())
      || probe.Model.FindEntityType(entity) is not { } entityType
      || entityType.GetTableName() is not { } name
    )
      return;
    var schema = entityType.GetSchema();
    var table = probe.Model.GetRelationalModel().FindTable(name, schema);
    if (table is null)
      return;
    var conflict = EFCoreConflictProfile.Probe(probe);
    _identity = conflict.Identity;
    _sharedIdentity = EFCoreStaging.SharedIdentity(conflict);
    _table = (schema, name);
    _sql = probe.GetService<ISqlGenerationHelper>();
    _qualified = _sql.DelimitIdentifier(name, schema);
    _columns = table.Columns.Where(c => c.ComputedColumnSql is null).Select(c => c.Name).ToList();
    _available = _columns.Count > 0;
  }

  /// <inheritdoc/>
  public bool CanPublishNativelyFrom(ISupportsNativePublish staging) =>
    staging is EFCoreNativePublish other
    && _available
    && other._available
    && other._entity == _entity
    && string.Equals(other._identity, _identity, StringComparison.Ordinal)
    && other._table != _table
    && other._columns.ToHashSet(StringComparer.Ordinal).SetEquals(_columns);

  /// <inheritdoc/>
  public FlowIO<IStagedPublish> StagePublishFrom(ISupportsNativePublish staging)
  {
    var source = $"EFCore.NativePublish[{_entity.Name}]";
    if (!CanPublishNativelyFrom(staging))
      return FlowIO.Fail<IStagedPublish>(
        new Validation.Runtime.RuntimeError.InvariantViolated(
          source,
          "a native publish was asked of a staging table it doesn't pair with"
        )
      );
    var from = (EFCoreNativePublish)staging;
    var columns = string.Join(", ", _columns.Select(c => _sql!.DelimitIdentifier(c)));
    var delete = $"DELETE FROM {_qualified}";
    var insert = $"INSERT INTO {_qualified} ({columns}) SELECT {columns} FROM {from._qualified}";
    return EFCoreStaging
      .Stage(
        _open,
        _sharedIdentity,
        async (context, ct) =>
        {
          await ExecuteAsync(context, delete, ct).ConfigureAwait(false);
          await ExecuteAsync(context, insert, ct).ConfigureAwait(false);
        },
        (_, _) => Task.FromResult(FlowUnit.Default),
        source
      )
      .Map(staged => (IStagedPublish)new StagedPublish(staged));
  }

  private static async Task ExecuteAsync(DbContext context, string sql, CancellationToken ct)
  {
    await using var command = context.Database.GetDbConnection().CreateCommand();
    command.CommandText = sql;
    command.CommandType = CommandType.Text;
    command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
    await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
  }

  private sealed class StagedPublish(IStagedWrite<FlowUnit> staged) : IStagedPublish
  {
    public FlowIO<FlowUnit> Publish() => staged.Publish();

    public FlowIO<FlowUnit> Discard() => staged.Discard();
  }
}
