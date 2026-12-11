using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Binary format: one file holds one <see cref="byte"/> array (PNG, PDF, …).
/// Built with <c>.Bind(b =&gt; b.Binary().AtPath(…))</c>.
/// </summary>
public sealed record BinaryFormat : FileFormat<byte[], BinaryFormat>
{
  internal BinaryFormat() { }

  /// <inheritdoc/>
  protected override BinaryFormat Self => this;

  /// <inheritdoc/>
  protected override bool StagesWrites => false;

  /// <inheritdoc/>
  public override string Format => "binary";

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*";

  /// <inheritdoc/>
  public override IStorageAdapter<byte[]> CreateAdapter(
    IStorageMedium medium,
    BindingContext context
  ) => new BinaryFileStorageAdapter(TextFormat.PathOf(medium, Format));
}
