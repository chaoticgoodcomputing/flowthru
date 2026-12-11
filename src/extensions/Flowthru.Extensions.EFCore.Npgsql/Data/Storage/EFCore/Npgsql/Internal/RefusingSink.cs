using Flowthru.Prelude;

namespace Flowthru.Data.Storage.EFCore.Npgsql.Internal;

/// <summary>
/// The streaming sink of a read-only item: it fails when opened, before
/// anything reaches the table, so the transfer fails as a value.
/// </summary>
/// <typeparam name="T">The entity type.</typeparam>
internal sealed class RefusingSink<T>(string message) : IFlowSink<T>
{
  /// <inheritdoc/>
  public int BatchSize => 1;

  /// <inheritdoc/>
  public ValueTask OpenAsync(CancellationToken cancellationToken) =>
    ValueTask.FromException(new InvalidOperationException(message));

  /// <inheritdoc/>
  public ValueTask WriteBatchAsync(IReadOnlyList<T> batch, CancellationToken cancellationToken) =>
    ValueTask.FromException(new InvalidOperationException(message));

  /// <inheritdoc/>
  public ValueTask CompleteAsync(CancellationToken cancellationToken) =>
    ValueTask.FromException(new InvalidOperationException(message));

  /// <inheritdoc/>
  public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
