using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Excel;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Excel binding description: one worksheet of an .xlsx workbook, read as
/// <typeparamref name="TRow"/> rows. Built with
/// <c>.Bind(b =&gt; b.Excel().AtPath(…).WithSheet(…))</c>; inspecting it
/// performs no I/O. Excel items are read-only.
/// </summary>
/// <remarks>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>: <c>Path</c>,
/// <c>Sheet</c>, and <c>NullValues</c> as a configuration array
/// (<c>NullValues:0</c>, <c>NullValues:1</c>, …), which replaces the code's
/// list whole.
/// </remarks>
public sealed record ExcelBinding<TRow> : FileBinding<IEnumerable<TRow>, ExcelBinding<TRow>>
  where TRow : notnull, IFlatSchema, ITextSerializable
{
  /// <summary>Configuration key of <see cref="Sheet"/>.</summary>
  public const string SheetKey = "Sheet";

  /// <summary>Configuration key of <see cref="NullValues"/>.</summary>
  public const string NullValuesKey = "NullValues";

  internal ExcelBinding() { }

  /// <inheritdoc/>
  public override string Format => "excel";

  /// <inheritdoc/>
  /// <remarks>Excel stores numbers as doubles and blanks cells for null and empty alike. So <c>Auto</c> checks also run after write (ADR 0013).</remarks>
  protected override bool LossyRoundTrip => true;

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.xlsx";

  /// <summary>The worksheet name; <c>null</c> until <see cref="WithSheet"/>.</summary>
  public string? Sheet { get; private init; }

  /// <summary>
  /// Null sentinels for nullable properties; <c>null</c> means the default
  /// (<c>[""]</c>).
  /// </summary>
  public IReadOnlyList<string>? NullValues { get; private init; }

  /// <summary>Set the worksheet to read within the workbook.</summary>
  public ExcelBinding<TRow> WithSheet(string sheetName)
  {
    if (string.IsNullOrWhiteSpace(sheetName))
      throw new ArgumentException("Sheet name cannot be null or whitespace.", nameof(sheetName));
    return this with { Sheet = sheetName };
  }

  /// <summary>Null sentinels for nullable properties. Defaults to <c>[""]</c>.</summary>
  public ExcelBinding<TRow> WithNullValues(IReadOnlyList<string> nullValues)
  {
    ArgumentNullException.ThrowIfNull(nullValues);
    return this with { NullValues = nullValues };
  }

  /// <inheritdoc/>
  protected override IEnumerable<KeyValuePair<string, string>> OptionValues()
  {
    if (Sheet is not null)
    {
      yield return new(SheetKey, Sheet);
    }
    if (NullValues is not null)
    {
      foreach (var entry in BindingValues.List(NullValuesKey, NullValues))
      {
        yield return entry;
      }
    }
  }

  /// <inheritdoc/>
  protected override ExcelBinding<TRow> WithOptionValues(
    IReadOnlyDictionary<string, string> values
  ) =>
    this with
    {
      Sheet = values.TryGetValue(SheetKey, out var sheet) ? sheet : Sheet,
      NullValues = BindingValues.GetList(values, NullValuesKey) ?? NullValues,
    };

  /// <inheritdoc/>
  public override IStorageAdapter<IEnumerable<TRow>> CreateAdapterForFile(
    string filePath,
    BindingContext context
  )
  {
    if (Sheet is null)
      throw new InvalidOperationException(
        "The excel binding requires WithSheet(...): "
          + ".Bind(b => b.Excel().AtPath(\"…\").WithSheet(\"Sheet1\"))."
      );
    var format = NullValues is null
      ? new ExcelFormatSerializer<TRow>(Sheet)
      : new ExcelFormatSerializer<TRow>(Sheet, NullValues);
    return new ComposedStorageAdapter<IEnumerable<TRow>, TRow>(
      ResolveMedium(filePath, context),
      reader: format,
      writer: null,
      new EnumerableContainerAdapter<TRow>()
    );
  }
}
