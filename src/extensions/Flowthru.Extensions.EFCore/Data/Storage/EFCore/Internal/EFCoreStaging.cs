using System.Data.Common;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// Transactional staging for the EF Core adapters
/// (<c>AfterWrite</c>): a staged write runs the save inside a transaction, the
/// checks read inside it through the same context, and publishing commits it
/// while discarding rolls it back.
/// </summary>
/// <remarks>
/// <para>
/// <b>Single-writer databases.</b> SQLite admits one writer at a time, so a
/// second output over the same file would wait on the first's open
/// transaction until it timed out. Within one save
/// (<see cref="StagedWriteSession"/>) every staged write over such a database
/// joins one shared transaction. Publishing any of them commits them all
/// (the engine only publishes once every output passed); discarding any rolls
/// them all back. A pooled server takes one transaction per output.
/// </para>
/// <para>
/// <b>Unstaged saves beside it.</b> An unstaged write would wait on the
/// shared transaction's write lock, and an unstaged write committed before it
/// opened wouldn't share its fate, so a save may stage every write into a
/// single-writer database or none: pre-flight refuses a step that mixes them
/// (FT3025). Run without pre-flight, the mix fails the save at once
/// (<see cref="RefuseUnstagedBesideStaged"/>,
/// <see cref="BeginOrJoinAsync"/>) instead of waiting out the database's
/// busy timeout.
/// </para>
/// <para>
/// <b>What can't stage.</b> A context whose provider isn't relational has no
/// transactions, and a retrying execution strategy refuses a transaction it
/// can't replay as a unit (it would have to retry across the checks). Neither
/// stages, so the engine saves directly and marks a failed write invalid.
/// </para>
/// </remarks>
internal static class EFCoreStaging
{
  /// <summary>Whether writes through <paramref name="context"/>'s provider can stage.</summary>
  public static bool CanStage(DbContext context)
  {
    try
    {
      return context.Database.IsRelational()
        && !context.Database.CreateExecutionStrategy().RetriesOnFailure;
    }
    catch (InvalidOperationException)
    {
      return false;
    }
  }

  /// <summary>
  /// The identity staged writes over this database share a transaction under,
  /// or <c>null</c> when each takes its own (a server that admits concurrent writers).
  /// It is the database's readable name, since messages show it.
  /// </summary>
  public static string? SharedIdentity(EFCoreConflictInfo conflict) =>
    conflict.WriteCapacity == 1 ? conflict.StoreName : null;

  /// <summary>
  /// Stage a write: open a context, begin (or join) a transaction, run
  /// <paramref name="write"/> inside it, and return a staged write that reads
  /// with <paramref name="read"/> inside the same transaction.
  /// </summary>
  public static FlowIO<IStagedWrite<TData>> Stage<TData>(
    Func<DbContext> contextFactory,
    string? sharedIdentity,
    Func<DbContext, CancellationToken, Task> write,
    Func<DbContext, CancellationToken, Task<TData>> read,
    string source
  ) =>
    FlowIO.LiftAsync<IStagedWrite<TData>>(
      async ct =>
      {
        var context = contextFactory();
        EFCoreStagingTransaction transaction;
        bool owned;
        try
        {
          (transaction, owned) = await BeginOrJoinAsync(context, sharedIdentity, ct)
            .ConfigureAwait(false);
        }
        catch
        {
          await context.DisposeAsync().ConfigureAwait(false);
          throw;
        }

        try
        {
          await write(context, ct).ConfigureAwait(false);
        }
        catch
        {
          // A shared transaction is rolled back by the engine's discard of
          // the outputs already written, or when the session closes.
          if (owned)
            await transaction.DisposeAsync().ConfigureAwait(false);
          throw;
        }
        return new StagedWrite<TData>(context, transaction, owned, read, source);
      },
      source: source
    );

  /// <summary>
  /// Refuse an unstaged save into a single-writer database the current save
  /// stages into, and otherwise record it, so a later staged write into the
  /// database is refused too. Pre-flight refuses the mix (FT3025); this is
  /// the guard for a run without it.
  /// </summary>
  /// <exception cref="InvalidOperationException">The current save stages into the database.</exception>
  public static void RefuseUnstagedBesideStaged(string? sharedIdentity, string item)
  {
    if (sharedIdentity is null || StagedWriteSession.Current is not { } session)
      return;
    var slot = session.GetOrAdd(Key(sharedIdentity), () => new Slot());
    if (slot.Transaction is not null)
      throw Mixed(item, sharedIdentity);
    slot.UnstagedWrites = true;
  }

  private static InvalidOperationException Mixed(string item, string identity) =>
    new(
      $"{item} can't be written directly into {identity} while the same "
        + "save stages another write into it: the staged write holds the database's only write "
        + "lock until it is published (FT3025). Stage every write the step makes into the "
        + "database, or none."
    );

  private static async Task<(EFCoreStagingTransaction Transaction, bool Owned)> BeginOrJoinAsync(
    DbContext context,
    string? sharedIdentity,
    CancellationToken ct
  )
  {
    var slot = sharedIdentity is null
      ? null
      : StagedWriteSession.Current?.GetOrAdd(Key(sharedIdentity), () => new Slot());
    if (slot is { UnstagedWrites: true })
      throw Mixed("A staged write", sharedIdentity!);
    if (slot?.Transaction is { IsOpen: true } shared && shared.TryJoin(context))
      return (shared, false);

    var transaction = await EFCoreStagingTransaction.BeginAsync(context, ct).ConfigureAwait(false);
    // The first staged write over the database opens the save's shared
    // transaction; the session disposes it.
    if (slot is not null && slot.Transaction is not { IsOpen: true })
    {
      slot.Transaction = transaction;
      return (transaction, false);
    }
    return (transaction, true);
  }

  private static SlotKey Key(string identity) => new(identity);

  private readonly record struct SlotKey(string Identity);

  /// <summary>A save's shared transaction over one single-writer database.</summary>
  private sealed class Slot : IAsyncDisposable
  {
    public EFCoreStagingTransaction? Transaction { get; set; }

    /// <summary><c>true</c> once the save wrote into the database directly.</summary>
    public bool UnstagedWrites { get; set; }

    public ValueTask DisposeAsync() => Transaction?.DisposeAsync() ?? ValueTask.CompletedTask;
  }

  private sealed class StagedWrite<TData>(
    DbContext context,
    EFCoreStagingTransaction transaction,
    bool owned,
    Func<DbContext, CancellationToken, Task<TData>> read,
    string source
  ) : IStagedWrite<TData>
  {
    public FlowIO<TData> Load() =>
      FlowIO.LiftAsync(
        async ct =>
        {
          // Read what the database holds inside the transaction, not what
          // the save left in the change tracker.
          context.ChangeTracker.Clear();
          return await read(context, ct).ConfigureAwait(false);
        },
        source: $"{source}.Load"
      );

    public FlowIO<FlowUnit> Publish() =>
      FlowIO.LiftAsync(
        async ct =>
        {
          try
          {
            await transaction.CommitAsync(ct).ConfigureAwait(false);
          }
          finally
          {
            if (owned)
              await transaction.DisposeAsync().ConfigureAwait(false);
          }
          return FlowUnit.Default;
        },
        source: $"{source}.Publish"
      );

    public FlowIO<FlowUnit> Discard() =>
      FlowIO.LiftAsync(
        async _ =>
        {
          try
          {
            await transaction.RollbackAsync().ConfigureAwait(false);
          }
          finally
          {
            if (owned)
              await transaction.DisposeAsync().ConfigureAwait(false);
          }
          return FlowUnit.Default;
        },
        source: $"{source}.Discard"
      );
  }
}

/// <summary>
/// A staging transaction: the context that began it, the contexts that
/// joined it, and whether it is still open. Committed or rolled back once; later calls are no-ops, except that
/// committing a rolled-back transaction fails.
/// </summary>
internal sealed class EFCoreStagingTransaction : IAsyncDisposable
{
  private readonly DbContext _owner;
  private readonly IDbContextTransaction _transaction;
  private readonly List<DbContext> _joined = [];
  private State _state;
  private bool _disposed;

  private enum State
  {
    Open,
    Committed,
    RolledBack,
  }

  private EFCoreStagingTransaction(DbContext owner, IDbContextTransaction transaction)
  {
    _owner = owner;
    _transaction = transaction;
  }

  public static async Task<EFCoreStagingTransaction> BeginAsync(
    DbContext owner,
    CancellationToken ct
  ) => new(owner, await owner.Database.BeginTransactionAsync(ct).ConfigureAwait(false));

  public bool IsOpen => _state == State.Open && !_disposed;

  /// <summary>
  /// Enlist <paramref name="context"/>, moving it onto this transaction's
  /// connection. <c>false</c> when it targets a different database: a
  /// private in-memory SQLite database on another connection, or another
  /// connection string.
  /// </summary>
  public bool TryJoin(DbContext context)
  {
    var shared = _owner.Database.GetDbConnection();
    var own = context.Database.GetDbConnection();
    if (!ReferenceEquals(own, shared))
    {
      if (IsPrivateInMemory(own) || own.ConnectionString != shared.ConnectionString)
        return false;
      context.Database.SetDbConnection(shared, contextOwnsConnection: false);
    }
    context.Database.UseTransaction(_transaction.GetDbTransaction());
    _joined.Add(context);
    return true;
  }

  public async Task CommitAsync(CancellationToken ct)
  {
    switch (_state)
    {
      case State.Committed:
        return;
      case State.RolledBack:
        throw new InvalidOperationException(
          "The staged write was rolled back with another output over the same database."
        );
    }
    try
    {
      await _transaction.CommitAsync(ct).ConfigureAwait(false);
      _state = State.Committed;
    }
    catch (Exception commitFailed)
    {
      try
      {
        await RollbackAsync().ConfigureAwait(false);
      }
      catch (Exception rollbackFailed)
      {
        throw new AggregateException(commitFailed, rollbackFailed);
      }
      throw;
    }
  }

  public async Task RollbackAsync()
  {
    if (_state != State.Open)
      return;
    _state = State.RolledBack;
    // Not cancellable: a discard must leave the stored data as it was.
    await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
  }

  public async ValueTask DisposeAsync()
  {
    if (_disposed)
      return;
    try
    {
      await RollbackAsync().ConfigureAwait(false);
    }
    finally
    {
      _disposed = true;
      await _transaction.DisposeAsync().ConfigureAwait(false);
      foreach (var context in _joined)
        await context.DisposeAsync().ConfigureAwait(false);
      await _owner.DisposeAsync().ConfigureAwait(false);
    }
  }

  /// <summary>
  /// <c>true</c> for a private in-memory SQLite database: another
  /// connection, even with the same connection string, sees another database.
  /// </summary>
  internal static bool IsPrivateInMemory(DbConnection connection)
  {
    var text = connection.ConnectionString;
    return connection.DataSource == ":memory:"
      || (
        text.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase)
        && !text.Contains("Cache=Shared", StringComparison.OrdinalIgnoreCase)
      );
  }
}
