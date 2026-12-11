using Flowthru.Prelude;
using Flowthru.Validation.Runtime;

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
  public FlowIO<FlowUnit> Open() => Refuse();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<T> batch) => Refuse();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Complete() => Refuse();

  /// <inheritdoc/>
  public ValueTask DisposeAsync() => ValueTask.CompletedTask;

  private FlowIO<FlowUnit> Refuse() =>
    FlowIO.Fail<FlowUnit>(
      new RuntimeError.External("RefusingSink", new InvalidOperationException(message))
    );
}
