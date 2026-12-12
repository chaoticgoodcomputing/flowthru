using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Binary format: one file holds one <see cref="byte"/> array (PNG, PDF, …).
/// Built with <c>.Bind(b =&gt; b.Binary().OnLocal(…).At(…))</c>.
/// </summary>
public sealed record BinaryFormat : FileFormat<byte[], BinaryFormat>, IWritableFormat
{
  internal BinaryFormat() { }

  /// <inheritdoc/>
  protected override BinaryFormat Self => this;

  /// <inheritdoc/>
  public override string Format => "binary";

  /// <inheritdoc/>
  /// <remarks>Opaque: raw bytes, whatever the item's value means by them.</remarks>
  public override ByteEncoding ByteEncoding => new ByteEncoding.Opaque(Format);

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*";

  /// <inheritdoc/>
  /// <remarks>None: the format has no options.</remarks>
  public override IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  public override IStorageAdapter<byte[]> CreateAdapter(
    IStorageMedium medium,
    BindingContext context
  ) => new BinaryFileStorageAdapter(TextFormat.PathOf(medium, Format));
}
