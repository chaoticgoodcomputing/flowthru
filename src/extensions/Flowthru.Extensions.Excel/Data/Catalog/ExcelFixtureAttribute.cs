using System.Runtime.CompilerServices;
using Flowthru.Data.Schema;

namespace Flowthru.Data.Catalog;

/// <summary>
/// An Excel (.xlsx) fixture for an FUnit item test (ADR 0015): one worksheet,
/// a header row, then one row per line. Holds a row item of a flat schema.
/// For that test, the item is bound to this workbook instead of its own
/// <c>.Bind</c>, whatever it's stored as in production.
/// </summary>
/// <example>
/// <code>
/// [ExcelFixture("Fixtures/shuttles_duplicate_id.xlsx", Sheet = "Shuttles")]
/// [Fails(label: "ids should be unique")]
/// public void DuplicateId_FailsUniqueness() { }
/// </code>
/// </example>
[FixtureHolds(
  FixtureShapes.Rows,
  typeof(IFlatSchema),
  typeof(ITextSerializable),
  Requirement = "a flat [FlowthruSchema] record"
)]
public sealed class ExcelFixtureAttribute : FixtureAttribute
{
  /// <summary>Name the Excel fixture at <paramref name="path"/>.</summary>
  /// <param name="path">The fixture file, relative to this source file.</param>
  /// <param name="sourceFilePath">Filled in by the compiler.</param>
  public ExcelFixtureAttribute(string path, [CallerFilePath] string sourceFilePath = "")
    : base(path, sourceFilePath) { }

  /// <summary>The worksheet to read. Defaults to <c>"Sheet1"</c>, Excel's first sheet name.</summary>
  public string Sheet { get; set; } = "Sheet1";

  /// <summary>
  /// Null sentinels for nullable properties, as in
  /// <see cref="ExcelBinding{TRow}.WithNullValues"/>; unset means <c>[""]</c>.
  /// </summary>
  public string[]? NullValues { get; set; }

  /// <inheritdoc/>
  public override IBinding<T> CreateBinding<T>() =>
    InvokeGeneric<IBinding<T>>(
      typeof(ExcelFixtureAttribute),
      nameof(Rows),
      SchemaTypeOf<T>(),
      ResolvedPath,
      Sheet,
      NullValues
    );

  private static IBinding<IEnumerable<TRow>> Rows<TRow>(
    string path,
    string sheet,
    string[]? nullValues
  )
    where TRow : notnull, IFlatSchema, ITextSerializable
  {
    var binding = new ExcelBinding<TRow>().AtPath(path).WithSheet(sheet);
    return nullValues is null ? binding : binding.WithNullValues(nullValues);
  }
}
