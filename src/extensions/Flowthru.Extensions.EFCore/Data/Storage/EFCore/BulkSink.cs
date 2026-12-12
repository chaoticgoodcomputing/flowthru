using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Prelude;
using LinqToDB.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flowthru.Data.Storage.EFCore;

/// <summary>
/// Streaming bulk writers into an EF Core table: the sink end of
/// <c>AddBulkLoad(source.AsStream(), sink)</c>, where a
/// <c>.WithBulkSave(…)</c> item would hold the whole input in memory first.
/// </summary>
/// <example>
/// <code>
/// flow.AddBulkLoad(catalog.Orders.AsStream(), BulkSink.Insert&lt;Order, ShopDbContext&gt;(factory));
/// </code>
/// </example>
public static class BulkSink
{
  /// <summary>
  /// A sink that appends a stream to <typeparamref name="T"/>'s table one
  /// batch at a time, each batch one bulk copy, all in one transaction that
  /// commits when the stream ends. Memory stays at one batch; a stream that
  /// fails rolls the whole write back.
  /// </summary>
  /// <typeparam name="T">The entity type.</typeparam>
  /// <typeparam name="TContext">The EF Core context that maps it.</typeparam>
  /// <param name="contextFactory">The context factory; the sink opens one context and disposes it.</param>
  /// <param name="options">Batch size, timeout and identity handling.</param>
  /// <exception cref="InvalidOperationException">
  /// The bulk copy can't write <typeparamref name="T"/> (FTEF3001): the
  /// context's provider isn't SQLite, PostgreSQL or SQL Server, or the entity
  /// has a member it can't write, such as an owned collection. Thrown here,
  /// while the flow is built.
  /// </exception>
  public static IFlowSink<T> Insert<T, TContext>(
    IDbContextFactory<TContext> contextFactory,
    BulkSaveOptions? options = null
  )
    where T : class
    where TContext : DbContext
  {
    ArgumentNullException.ThrowIfNull(contextFactory);
    return Insert<T, TContext>(contextFactory.CreateDbContext, options);
  }

  /// <inheritdoc cref="Insert{T, TContext}(IDbContextFactory{TContext}, BulkSaveOptions?)"/>
  public static IFlowSink<T> Insert<T, TContext>(
    Func<TContext> contextFactory,
    BulkSaveOptions? options = null
  )
    where T : class
    where TContext : DbContext
  {
    ArgumentNullException.ThrowIfNull(contextFactory);
    using (var probe = contextFactory())
    {
      if (
        EFCoreBulk.Refusal(probe, typeof(T), BulkSave.Insert, $"BulkSink<{typeof(T).Name}>") is
        { } refusal
      )
        throw new InvalidOperationException($"{refusal.DiagnosticCode}: {refusal.Message}");
    }
    return new EFCoreBulkSink<T, TContext>(contextFactory, options);
  }
}

/// <summary>
/// The sink <see cref="BulkSink.Insert{T, TContext}(IDbContextFactory{TContext}, BulkSaveOptions?)"/>
/// builds: <see cref="Open"/> opens a context and a transaction,
/// <see cref="WriteBatch"/> bulk copies each batch inside it, and
/// <see cref="Complete"/> commits. Disposed without completing, it rolls
/// back, so a stream that fails partway leaves the table as it was.
/// </summary>
/// <remarks>
/// A batch is copied before <see cref="WriteBatch"/>'s effect finishes and
/// never kept, so the driver may reuse its buffer. A sink writes one stream:
/// build a fresh one per load.
/// </remarks>
/// <typeparam name="T">The entity type.</typeparam>
/// <typeparam name="TContext">The EF Core context that maps it.</typeparam>
public sealed class EFCoreBulkSink<T, TContext> : IFlowSink<T>
  where T : class
  where TContext : DbContext
{
  private readonly Func<TContext> _contextFactory;
  private readonly BulkSaveOptions _options;

  private TContext? _context;
  private IDbContextTransaction? _transaction;
  private DataConnection? _connection;
  private BulkCopyOptions? _copy;
  private bool _completed;

  internal EFCoreBulkSink(Func<TContext> contextFactory, BulkSaveOptions? options)
  {
    _contextFactory = contextFactory;
    _options = options ?? new BulkSaveOptions();
  }

  /// <inheritdoc/>
  /// <remarks><see cref="BulkSaveOptions.BatchSize"/>, 2000 by default.</remarks>
  public int BatchSize => _options.BatchSize;

  /// <summary>How many batches <see cref="WriteBatch"/> has written.</summary>
  internal int BatchesWritten { get; private set; }

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Open() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        if (_context is not null)
          throw new InvalidOperationException("The bulk sink is already open.");
        _context = _contextFactory();
        // Every batch copies inside this transaction, and only Complete
        // commits it.
        _transaction = await _context.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        _connection = EFCoreBulk.Connect(_context, typeof(T));
        _copy = EFCoreBulk.CopyOptions(_context, _options);
        return FlowUnit.Default;
      },
      source: $"BulkSink.Open[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<T> batch) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        if (_connection is null || _copy is null)
          throw new InvalidOperationException("The bulk sink isn't open.");
        await EFCoreBulk.Copy(_connection, _copy, batch, ct).ConfigureAwait(false);
        BatchesWritten++;
        return FlowUnit.Default;
      },
      source: $"BulkSink.WriteBatch[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Complete() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        if (_transaction is null)
          throw new InvalidOperationException("The bulk sink isn't open.");
        await _transaction.CommitAsync(ct).ConfigureAwait(false);
        _completed = true;
        return FlowUnit.Default;
      },
      source: $"BulkSink.Complete[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public async ValueTask DisposeAsync()
  {
    if (_connection is not null)
    {
      await _connection.DisposeAsync().ConfigureAwait(false);
      _connection = null;
    }
    if (_transaction is not null)
    {
      if (!_completed)
      {
        // Roll back even when cancellation is why the sink is disposed.
        try
        {
          await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
          when (ex is System.Data.Common.DbException or InvalidOperationException)
        {
          // The provider may have aborted the transaction already.
        }
      }
      await _transaction.DisposeAsync().ConfigureAwait(false);
      _transaction = null;
    }
    if (_context is not null)
    {
      await _context.DisposeAsync().ConfigureAwait(false);
      _context = null;
    }
  }
}
