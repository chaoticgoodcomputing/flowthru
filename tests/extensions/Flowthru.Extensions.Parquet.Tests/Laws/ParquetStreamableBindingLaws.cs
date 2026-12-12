using Flowthru.Data.Catalog;
using Flowthru.Extensions.Parquet.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Parquet.Tests.Laws;

/// <summary>
/// Runs <see cref="IStreamableBindingLaws{TRow}"/> against the Parquet format
/// (<see cref="ParquetFormat{TRow}"/>) on a local file.
/// </summary>
[LawsSubject(typeof(ParquetFormat<>))]
[TestFixture]
public class ParquetStreamableBindingLaws : IStreamableBindingLaws<FlatRow>
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-streamable-parquet-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IItem<IEnumerable<FlatRow>> CreateItem() =>
    TestItems.Bind(
      Item.Of<IEnumerable<FlatRow>>("Rows")
        .Streamable()
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At($"rows-{Guid.NewGuid():N}.parquet")),
      new BindingContext().WithRoot(LocalRoot.Data, _root)
    );

  // Values the format round-trips exactly: no nulls, binary-exact doubles.
  protected override IReadOnlyList<FlatRow> SampleRows { get; } =
    [
      new()
      {
        Id = 1,
        Name = "one",
        Value = 1.5,
      },
      new()
      {
        Id = 2,
        Name = "two",
        Value = -2.25,
      },
      new()
      {
        Id = 3,
        Name = "three",
        Value = 3,
      },
    ];

  protected override IReadOnlyList<FlatRow> OtherRows { get; } =
    [
      new()
      {
        Id = 9,
        Name = "nine",
        Value = 9.5,
      },
      new()
      {
        Id = 8,
        Name = "eight",
        Value = 8,
      },
    ];
}
