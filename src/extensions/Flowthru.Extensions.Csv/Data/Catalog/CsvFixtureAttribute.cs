using System.Runtime.CompilerServices;
using Flowthru.Data.Schema;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A CSV fixture for an FUnit item test (ADR 0015): a header row, then one
/// row per line. Holds a row item of a flat schema. For that test, the item
/// is bound to this file instead of its own <c>.Bind</c>, whatever it's
/// stored as in production.
/// </summary>
/// <example>
/// <code>
/// [CsvFixture("Fixtures/companies_duplicate_id.csv")]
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
public sealed class CsvFixtureAttribute : FixtureAttribute
{
  /// <summary>Name the CSV fixture at <paramref name="path"/>.</summary>
  /// <param name="path">The fixture file, relative to this source file.</param>
  /// <param name="sourceFilePath">Filled in by the compiler.</param>
  public CsvFixtureAttribute(string path, [CallerFilePath] string sourceFilePath = "")
    : base(path, sourceFilePath) { }

  /// <summary>
  /// Null sentinels for nullable properties, as in
  /// <see cref="CsvBinding{TRow}.WithNullValues"/>; unset means <c>[""]</c>.
  /// </summary>
  public string[]? NullValues { get; set; }

  /// <inheritdoc/>
  public override IBinding<T> CreateBinding<T>()
  {
    var row =
      RowTypeOf<T>()
      ?? throw Unsupported<T>("CSV holds rows, so the item must be IEnumerable<TRow>");
    if (
      !typeof(IFlatSchema).IsAssignableFrom(row) || !typeof(ITextSerializable).IsAssignableFrom(row)
    )
      throw Unsupported<T>($"{row.Name} must be a flat [FlowthruSchema] record");
    return InvokeGeneric<IBinding<T>>(
      typeof(CsvFixtureAttribute),
      nameof(Rows),
      row,
      ResolvedPath,
      NullValues
    );
  }

  private static IBinding<IEnumerable<TRow>> Rows<TRow>(string path, string[]? nullValues)
    where TRow : notnull, IFlatSchema, ITextSerializable
  {
    var binding = new CsvBinding<TRow>().AtPath(path);
    return nullValues is null ? binding : binding.WithNullValues(nullValues);
  }
}
