using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flowthru.Data.Storage.EFCore.Npgsql.Internal;

/// <summary>
/// The <see cref="StagedBulkImportChannel{T}"/> behind an Npgsql adapter's
/// staged bulk import: a raw binary <c>COPY ... FROM STDIN</c> inside a
/// dedicated transaction, which staging leaves open instead of committing.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="StageAsync"/> finishes the <c>COPY</c> (the server's verdict on
/// the payload surfaces there) and hands the open transaction to the staged
/// import it returns: reading it reads the table inside the transaction,
/// publishing commits, discarding rolls back. Disposing the channel before
/// staging cancels the <c>COPY</c> and rolls back, as the unstaged channel
/// does; after staging it leaves the transaction to the staged import.
/// </para>
/// <para>
/// <strong>Ownership.</strong> Until staged, the channel owns the DbContext
/// (and its connection), the transaction and the copy stream. The staged
/// import then owns the context and the transaction, and releases both when
/// published or discarded.
/// </para>
/// </remarks>
/// <typeparam name="T">The entity type the table maps.</typeparam>
internal sealed class NpgsqlRawCopyStagedImportChannel<T> : StagedBulkImportChannel<IEnumerable<T>>
{
  private readonly NpgsqlRawCopyStream _copy;
  private readonly NpgsqlTransaction _transaction;
  private readonly DbContext _context;
  private readonly Func<
    DbContext,
    NpgsqlTransaction,
    CancellationToken,
    Task<IEnumerable<T>>
  > _read;

  private bool _copyFinished;
  private bool _staged;
  private bool _disposed;

  internal NpgsqlRawCopyStagedImportChannel(
    NpgsqlRawCopyStream copy,
    NpgsqlTransaction transaction,
    DbContext context,
    Func<DbContext, NpgsqlTransaction, CancellationToken, Task<IEnumerable<T>>> read
  )
  {
    _copy = copy ?? throw new ArgumentNullException(nameof(copy));
    _transaction = transaction ?? throw new ArgumentNullException(nameof(transaction));
    _context = context ?? throw new ArgumentNullException(nameof(context));
    _read = read ?? throw new ArgumentNullException(nameof(read));
  }

  /// <inheritdoc/>
  public override async ValueTask<IStagedWrite<IEnumerable<T>>> StageAsync(
    CancellationToken cancellationToken
  )
  {
    ObjectDisposedException.ThrowIf(_disposed, this);
    if (_staged)
      throw new InvalidOperationException("The import channel is already staged.");

    // Npgsql sends CopyDone on disposal; the server's verdict on the payload
    // (constraint violations, malformed binary data) surfaces here.
    await _copy.DisposeAsync().ConfigureAwait(false);
    _copyFinished = true;
    _staged = true;
    return new StagedImport(_context, _transaction, _read);
  }

  // ── Stream (write-only) ───────────────────────────────────────────────

  public override bool CanRead => false;
  public override bool CanSeek => false;
  public override bool CanWrite => !_disposed && !_copyFinished;
  public override long Length => throw new NotSupportedException();
  public override long Position
  {
    get => throw new NotSupportedException();
    set => throw new NotSupportedException();
  }

  public override void Write(byte[] buffer, int offset, int count) =>
    _copy.Write(buffer, offset, count);

  public override void Write(ReadOnlySpan<byte> buffer) => _copy.Write(buffer);

  public override Task WriteAsync(
    byte[] buffer,
    int offset,
    int count,
    CancellationToken cancellationToken
  ) => _copy.WriteAsync(buffer, offset, count, cancellationToken);

  public override ValueTask WriteAsync(
    ReadOnlyMemory<byte> buffer,
    CancellationToken cancellationToken = default
  ) => _copy.WriteAsync(buffer, cancellationToken);

  public override void Flush() => _copy.Flush();

  public override Task FlushAsync(CancellationToken cancellationToken) =>
    _copy.FlushAsync(cancellationToken);

  public override int Read(byte[] buffer, int offset, int count) =>
    throw new NotSupportedException("The bulk-import channel is write-only.");

  public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

  public override void SetLength(long value) => throw new NotSupportedException();

  // ── Disposal ──────────────────────────────────────────────────────────

  public override async ValueTask DisposeAsync()
  {
    if (_disposed)
      return;
    _disposed = true;
    // Once staged, the staged import owns the transaction and the context.
    if (!_staged)
    {
      try
      {
        await AbortAsync().ConfigureAwait(false);
      }
      finally
      {
        try
        {
          await _transaction.DisposeAsync().ConfigureAwait(false);
        }
        catch
        { /* connection teardown below still aborts server-side */
        }
        await _context.DisposeAsync().ConfigureAwait(false);
      }
    }
    await base.DisposeAsync().ConfigureAwait(false);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing && !_disposed)
      DisposeAsync().AsTask().GetAwaiter().GetResult();
    base.Dispose(disposing);
  }

  /// <summary>
  /// Cancel the in-flight COPY and roll the transaction back, best-effort and
  /// uncancellable; closing the connection without a commit aborts it
  /// server-side regardless.
  /// </summary>
  private async ValueTask AbortAsync()
  {
    if (!_copyFinished)
    {
      _copyFinished = true;
      try
      {
        await _copy.CancelAsync().ConfigureAwait(false);
      }
      catch
      { /* the operation may already be broken; rollback below still applies */
      }
      try
      {
        await _copy.DisposeAsync().ConfigureAwait(false);
      }
      catch
      { /* post-cancel disposal noise */
      }
    }
    try
    {
      await _transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
    }
    catch
    { /* the provider may have already aborted the transaction */
    }
  }

  /// <summary>The import, staged: readable inside its transaction, then published or discarded once.</summary>
  private sealed class StagedImport(
    DbContext context,
    NpgsqlTransaction transaction,
    Func<DbContext, NpgsqlTransaction, CancellationToken, Task<IEnumerable<T>>> read
  ) : IStagedWrite<IEnumerable<T>>
  {
    private int _settled;

    public FlowIO<IEnumerable<T>> Load() =>
      FlowIO.LiftAsync(
        ct => read(context, transaction, ct),
        source: $"NpgsqlStagedImport[{typeof(T).Name}].Load"
      );

    public FlowIO<FlowUnit> Promote() =>
      FlowIO.LiftAsync(
        async ct =>
        {
          Settle();
          try
          {
            await transaction.CommitAsync(ct).ConfigureAwait(false);
          }
          finally
          {
            await ReleaseAsync().ConfigureAwait(false);
          }
          return FlowUnit.Default;
        },
        source: $"NpgsqlStagedImport[{typeof(T).Name}].Promote"
      );

    public FlowIO<FlowUnit> Discard() =>
      FlowIO.LiftAsync(
        async _ =>
        {
          Settle();
          try
          {
            // Not cancellable: a discard must leave the table as it was.
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
          }
          finally
          {
            await ReleaseAsync().ConfigureAwait(false);
          }
          return FlowUnit.Default;
        },
        source: $"NpgsqlStagedImport[{typeof(T).Name}].Discard"
      );

    private void Settle()
    {
      if (Interlocked.Exchange(ref _settled, 1) == 1)
        throw new InvalidOperationException(
          "The staged import was already published or discarded."
        );
    }

    private async ValueTask ReleaseAsync()
    {
      try
      {
        await transaction.DisposeAsync().ConfigureAwait(false);
      }
      catch
      { /* connection teardown below still aborts server-side */
      }
      await context.DisposeAsync().ConfigureAwait(false);
    }
  }
}
