using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.Csv.Tests.Fixtures;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.Csv.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against the CSV format (<see cref="CsvFormat{TRow}"/>),
/// including its list-valued <c>NullValues</c> option.
/// </summary>
[TestFixture]
public class CsvBindingLaws : IBindingLaws<IEnumerable<FlatRow>>
{
  protected override IBinding<IEnumerable<FlatRow>> CreateBinding() =>
    Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().AtPath(Path.Combine(Scratch, "missing", "rows.csv")))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "rows.csv"),
      ["NullValues:0"] = "NA",
      ["NullValues:1"] = "NULL",
    };
}

/// <summary>
/// Runs <see cref="ISupportsStagedWriteLaws{T}"/> against the adapter a CSV
/// binding builds over a file.
/// </summary>
[TestFixture]
public class CsvStagedWriteLaws : ISupportsStagedWriteLaws<IEnumerable<FlatRow>>
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-staged-csv-{Guid.NewGuid():N}");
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
      .Bind(b => b.Csv().AtPath(Path.Combine(_root, $"rows-{Guid.NewGuid():N}.csv")))
      .Binding!.CreateAdapter(BindingContext.Empty.ForItem("Rows"));

  // Values CSV round-trips exactly: no nulls, binary-exact doubles.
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
