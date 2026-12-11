using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Plain-text format: one file holds one <see cref="string"/>. Built with
/// <c>.Bind(b =&gt; b.Text().AtPath(…))</c>.
/// </summary>
public sealed record TextFormat : FileFormat<string, TextFormat>
{
  internal TextFormat() { }

  /// <inheritdoc/>
  protected override TextFormat Self => this;

  /// <inheritdoc/>
  protected override bool StagesWrites => false;

  /// <inheritdoc/>
  public override string Format => "text";

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.txt";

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
