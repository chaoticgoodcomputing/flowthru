using Flowthru.Data.Schema;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Singleton-JSON binding description: one JSON file holds one
/// <typeparamref name="T"/>. Built with <c>.Bind(b =&gt; b.Json().AtPath(…))</c>;
/// inspecting it performs no I/O.
/// </summary>
/// <remarks>
/// <see cref="FileBinding{T, TSelf}.Path"/> is configurable as
/// <c>Flowthru:Catalog:&lt;Label&gt;:Path</c>.
/// </remarks>
public sealed record JsonBinding<T> : FileBinding<T, JsonBinding<T>>
  where T : notnull, IStructuredSerializable
{
  internal JsonBinding() { }

  /// <inheritdoc/>
  /// <remarks>The single-value adapter writes the file directly.</remarks>
  protected override bool StagesWrites => false;

  /// <inheritdoc/>
  public override string Format => "json";

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.json";

  /// <inheritdoc/>
  public override IStorageAdapter<T> CreateAdapterForFile(string filePath, BindingContext context)
  {
    var medium = ResolveMedium(filePath, context);
    return medium is FileStorageMedium fileMedium
      ? new SingletonJsonAdapter<T>(fileMedium.FilePath)
      : new SingletonJsonAdapter<T>(medium);
  }
}

/// <summary>
/// Array-JSON binding description: one JSON file holds an array of
/// <typeparamref name="TRow"/>. Built with
/// <c>.Bind(b =&gt; b.Json().AtPath(…))</c> on an
/// <c>IEnumerable&lt;TRow&gt;</c> item; inspecting it performs no I/O.
/// </summary>
/// <remarks>
/// <see cref="FileBinding{T, TSelf}.Path"/> is configurable as
/// <c>Flowthru:Catalog:&lt;Label&gt;:Path</c>.
/// </remarks>
public sealed record JsonArrayBinding<TRow> : FileBinding<IEnumerable<TRow>, JsonArrayBinding<TRow>>
  where TRow : notnull, IStructuredSerializable
{
  internal JsonArrayBinding() { }

  /// <inheritdoc/>
  public override string Format => "json";

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.json";

  /// <inheritdoc/>
  public override IStorageAdapter<IEnumerable<TRow>> CreateAdapterForFile(
    string filePath,
    BindingContext context
  ) =>
    new ComposedStorageAdapter<IEnumerable<TRow>, TRow>(
      ResolveMedium(filePath, context),
      new JsonFormatSerializer<TRow>(),
      new EnumerableContainerAdapter<TRow>()
    );
}
