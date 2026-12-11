using Flowthru.Data.Schema;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Singleton-JSON format: one JSON file holds one <typeparamref name="T"/>.
/// Built with <c>.Bind(b =&gt; b.Json().AtPath(…))</c>; inspecting it performs
/// no I/O.
/// </summary>
public sealed record JsonFormat<T> : FileFormat<T, JsonFormat<T>>
  where T : notnull, IStructuredSerializable
{
  internal JsonFormat() { }

  /// <inheritdoc/>
  protected override JsonFormat<T> Self => this;

  /// <inheritdoc/>
  /// <remarks>The single-value adapter writes the file directly.</remarks>
  protected override bool StagesWrites => false;

  /// <inheritdoc/>
  public override string Format => "json";

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.json";

  /// <inheritdoc/>
  public override IStorageAdapter<T> CreateAdapter(IStorageMedium medium, BindingContext context) =>
    medium is FileStorageMedium fileMedium
      ? new SingletonJsonAdapter<T>(fileMedium.FilePath)
      : new SingletonJsonAdapter<T>(medium);
}

/// <summary>
/// JSON-array format: one JSON file holds an array of <typeparamref name="TRow"/>.
/// Built with <c>.Bind(b =&gt; b.Json().AtPath(…))</c>; inspecting it performs
/// no I/O. It streams reads and stages writes.
/// </summary>
public sealed record JsonArrayFormat<TRow>
  : FileFormat<IEnumerable<TRow>, JsonArrayFormat<TRow>>,
    IStreamableBinding<TRow>,
    IStagedWriteBinding<IEnumerable<TRow>>
  where TRow : notnull, IStructuredSerializable
{
  internal JsonArrayFormat() { }

  /// <inheritdoc/>
  protected override JsonArrayFormat<TRow> Self => this;

  /// <inheritdoc/>
  public override string Format => "json";

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.json";

  /// <inheritdoc/>
  public override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    IStorageMedium medium,
    BindingContext context
  ) => Composed(medium);

  /// <inheritdoc/>
  public ISupportsStreamingView<TRow> CreateStreamingView(BindingContext context) =>
    Composed(MediumOf(context));

  /// <inheritdoc/>
  public ISupportsStagedWrite<IEnumerable<TRow>> CreateStagedWrite(BindingContext context) =>
    Composed(MediumOf(context));

  private static ComposedStorageAdapter<IEnumerable<TRow>, TRow> Composed(IStorageMedium medium) =>
    new(medium, new JsonFormatSerializer<TRow>(), new EnumerableContainerAdapter<TRow>());
}
