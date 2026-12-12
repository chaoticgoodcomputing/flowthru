using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Parquet.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.Parquet.Tests.Laws;

/// <summary>
/// Runs <see cref="ISupportsStagedWriteLaws{T}"/> against the adapter a
/// Parquet binding builds over a file.
/// </summary>
[LawsSubject(typeof(ParquetFormat<>))]
[LawsSubject(typeof(ComposedStorageAdapter<,>))]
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

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against the adapter a Parquet
/// binding builds over a file; a missing file is the missing source.
/// </summary>
[LawsSubject(typeof(ParquetFormat<>))]
[TestFixture]
public class ParquetStorageAdapterLaws : IStorageAdapterLaws<IEnumerable<FlatRow>>
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-parquet-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  private IStorageAdapter<IEnumerable<FlatRow>> Create() =>
    Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Parquet().AtPath(Path.Combine(_root, $"rows-{Guid.NewGuid():N}.parquet")))
      .Binding!.CreateAdapter(BindingContext.Empty.ForItem("Rows"));

  protected override IStorageAdapter<IEnumerable<FlatRow>> CreateWellFormed() => Create();

  protected override IStorageAdapter<IEnumerable<FlatRow>> CreateMissingSource() => Create();

  protected override IEnumerable<FlatRow> SampleData { get; } =
    [
      new()
      {
        Id = 1,
        Name = "alpha",
        Value = 1.5,
      },
      new()
      {
        Id = 2,
        Name = "beta",
        Value = -2,
      },
    ];

  protected override IEqualityComparer<IEnumerable<FlatRow>>? Comparer { get; } =
    new SequenceComparer();

  private sealed class SequenceComparer : IEqualityComparer<IEnumerable<FlatRow>>
  {
    public bool Equals(IEnumerable<FlatRow>? x, IEnumerable<FlatRow>? y) =>
      x is not null && y is not null && x.SequenceEqual(y);

    public int GetHashCode(IEnumerable<FlatRow> obj) => obj.Count();
  }
}
