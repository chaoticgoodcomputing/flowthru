using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Binary-file binding description: one file holds one <see cref="byte"/>
/// array. Built with <c>.Bind(b =&gt; b.Binary().AtPath(…))</c>; inspecting
/// it performs no I/O.
/// </summary>
/// <remarks>
/// <see cref="FileBinding{T, TSelf}.Path"/> is configurable as
/// <c>Flowthru:Catalog:&lt;Label&gt;:Path</c>. Binary files are filesystem-only.
/// </remarks>
public sealed record BinaryBinding : FileBinding<byte[], BinaryBinding>
{
  internal BinaryBinding() { }

  /// <inheritdoc/>
  /// <remarks>The file adapter writes the file directly.</remarks>
  protected override bool StagesWrites => false;

  /// <inheritdoc/>
  public override string Format => "binary";

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*";

  /// <inheritdoc/>
  public override IStorageAdapter<byte[]> CreateAdapterForFile(
    string filePath,
    BindingContext context
  ) => new BinaryFileStorageAdapter(filePath);
}
