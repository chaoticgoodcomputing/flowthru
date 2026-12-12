using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Plain-text format: one file holds one <see cref="string"/>. Built with
/// <c>.Bind(b =&gt; b.Text().OnLocal(…).At(…))</c>.
/// </summary>
public sealed record TextFormat : FileFormat<string, TextFormat>, IWritableFormat
{
  internal TextFormat() { }

  /// <inheritdoc/>
  protected override TextFormat Self => this;

  /// <inheritdoc/>
  public override string Format => "text";

  /// <inheritdoc/>
  /// <remarks>Opaque: plain text has no row structure an engine could read.</remarks>
  public override ByteEncoding ByteEncoding => new ByteEncoding.Opaque(Format);

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.txt";

  /// <inheritdoc/>
  /// <remarks>None: the format has no options.</remarks>
  public override IReadOnlyList<string> AcceptedKeys => [];

  /// <inheritdoc/>
  public override IStorageAdapter<string> CreateAdapter(
    IStorageMedium medium,
    BindingContext context
  ) => new TextFileStorageAdapter(PathOf(medium, Format));

  internal static string PathOf(IStorageMedium medium, string format) =>
    medium is FileStorageMedium file
      ? file.FilePath
      : throw new InvalidOperationException(
        $"The {format} format reads local files only; its medium is a {medium.GetType().Name}."
      );
}
