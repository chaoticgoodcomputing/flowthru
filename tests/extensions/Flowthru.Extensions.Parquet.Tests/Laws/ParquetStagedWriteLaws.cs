using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Parquet.Tests.Fixtures;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.Parquet.Tests.Laws;

/// <summary>
/// Runs <see cref="ISupportsStagedWriteLaws{T}"/> against the adapter a
/// Parquet binding builds over a file.
/// </summary>
[TestFixture]
public class ParquetStagedWriteLaws : ISupportsStagedWriteLaws<IEnumerable<FlatRow>>
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-staged-parquet-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IStorageAdapter<IEnumerable<FlatRow>> CreateAdapter() =>
    Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Parquet().AtPath(Path.Combine(_root, $"rows-{Guid.NewGuid():N}.parquet")))
      .Binding!.CreateAdapter(BindingContext.Empty.ForItem("Rows"));

  protected override IEnumerable<FlatRow> Stored { get; } =
    [
      new FlatRow
      {
        Id = 1,
        Name = "stored",
        Value = 1.5,
      },
    ];

  protected override IEnumerable<FlatRow> Staged { get; } =
    [
      new FlatRow
      {
        Id = 2,
        Name = "staged",
        Value = 2.25,
      },
      new FlatRow
      {
        Id = 3,
        Name = "also staged",
        Value = -4,
      },
    ];
}
