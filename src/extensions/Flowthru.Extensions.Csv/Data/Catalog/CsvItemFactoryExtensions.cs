using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Csv;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Extension methods that contribute CSV smart constructors into
/// <see cref="ItemFactory.Enumerable"/> and
/// <see cref="ItemFactory.Directory"/>. End users see them as
/// <c>ItemFactory.Enumerable.Csv&lt;TRow&gt;(...)</c> and
/// <c>ItemFactory.Directory.Csv&lt;TRow&gt;(...)</c> via a single
/// <c>using Flowthru.Data.Catalog;</c> import.
/// </summary>
public static class CsvItemFactoryExtensions
{
  /// <summary>
  /// Local CSV file holding rows of <typeparamref name="TRow"/>. Composes a
  /// <see cref="FileStorageMedium"/> +
  /// <see cref="CsvFormatSerializer{TRow}"/> +
  /// <see cref="EnumerableContainerAdapter{TRow}"/>.
  /// </summary>
  /// <param name="_">The factory anchor — discriminates extension target.</param>
  /// <param name="label">Catalog label for DAG resolution.</param>
  /// <param name="filePath">
  /// Local path to the CSV file, or a <c>file://</c> URI. A remote file is
  /// bound through its medium in a catalog instead:
  /// <c>.Bind(b =&gt; b.Csv().OnHttp(baseUri).At(path))</c>.
  /// </param>
  /// <param name="nullValues">
  /// Optional null-sentinel list for nullable properties. Defaults to
  /// <c>[""]</c> (empty cells round-trip as null). Pass
  /// <c>["", "NA", "N/A", "NULL"]</c> for pandas-style messy-data
  /// handling. The first entry is also the canonical write-side
  /// representation when a nullable property is null.
  /// </param>
  public static IItem<IEnumerable<TRow>> Csv<TRow>(
    this EnumerableItemFactory _,
    string label,
    string filePath,
    IReadOnlyList<string>? nullValues = null
  )
    where TRow : notnull, IFlatSchema, ITextSerializable
  {
    var format = nullValues is null
      ? new CsvFormatSerializer<TRow>()
      : new CsvFormatSerializer<TRow>(nullValues);

    var medium = new LocalMedium(filePath).CreateMedium(BindingContext.Empty);

    return new Item<IEnumerable<TRow>>(
      label,
      new ComposedStorageAdapter<IEnumerable<TRow>, TRow>(
        medium,
        format,
        new EnumerableContainerAdapter<TRow>()
      )
    );
  }

  /// <summary>
  /// Directory of CSV files, each containing an independent collection
  /// of <typeparamref name="TRow"/> rows of the same schema. Save
  /// hard-deletes existing <c>*.csv</c> files first so re-runs are
  /// deterministic.
  /// </summary>
  /// <remarks>
  /// All files must share identical headers. This is intentionally not
  /// a partitioning primitive — each file is an independent unit. To
  /// chunk one logical dataset across files, do that as a step before
  /// write and reassemble in a step after read.
  /// </remarks>
  public static IItem<DirectoryOf<IEnumerable<TRow>>> Csv<TRow>(
    this DirectoryItemFactory _,
    string label,
    string directoryPath,
    string filePattern = "*.csv",
    IReadOnlyList<string>? nullValues = null
  )
    where TRow : notnull, IFlatSchema, ITextSerializable
  {
    var format = nullValues is null
      ? new CsvFormatSerializer<TRow>()
      : new CsvFormatSerializer<TRow>(nullValues);

    return new Item<DirectoryOf<IEnumerable<TRow>>>(
      label,
      new DirectoryStorageAdapter<IEnumerable<TRow>>(
        directoryPath,
        filePattern,
        perFilePath => new ComposedStorageAdapter<IEnumerable<TRow>, TRow>(
          new FileStorageMedium(perFilePath),
          format,
          new EnumerableContainerAdapter<TRow>()
        )
      )
    );
  }
}
