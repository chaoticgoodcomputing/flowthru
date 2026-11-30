using System.Runtime.CompilerServices;
using Flowthru.Data.Schema;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A Parquet fixture for an FUnit item test (ADR 0015). Holds a row item of a
/// flat schema. For that test, the item is bound to this file instead of its
/// own <c>.Bind</c>, whatever it's stored as in production. Parquet isn't
/// hand-editable, so prefer <c>[JsonFixture]</c> unless the test is about
/// data that only Parquet carries, such as its column types.
/// </summary>
/// <example>
/// <code>
/// [ParquetFixture("Fixtures/companies_rating_over_one.parquet")]
/// [Fails(label: "rating should be between 0 and 1")]
/// public void RatingOverOne_FailsTheRangeCheck() { }
/// </code>
/// </example>
[FixtureHolds(
  FixtureShapes.Rows,
  typeof(IFlatSchema),
  typeof(IBinarySerializable),
  Requirement = "a flat [FlowthruSchema] record"
)]
public sealed class ParquetFixtureAttribute : FixtureAttribute
{
  /// <summary>Name the Parquet fixture at <paramref name="path"/>.</summary>
  /// <param name="path">The fixture file, relative to this source file.</param>
  /// <param name="sourceFilePath">Filled in by the compiler.</param>
  public ParquetFixtureAttribute(string path, [CallerFilePath] string sourceFilePath = "")
    : base(path, sourceFilePath) { }

  /// <inheritdoc/>
  public override IBinding<T> CreateBinding<T>() =>
    InvokeGeneric<IBinding<T>>(
      typeof(ParquetFixtureAttribute),
      nameof(Rows),
      SchemaTypeOf<T>(),
      ResolvedPath
    );

  private static IBinding<IEnumerable<TRow>> Rows<TRow>(string path)
    where TRow : notnull, IFlatSchema, IBinarySerializable =>
    new ParquetBinding<TRow>().AtPath(path);
}
