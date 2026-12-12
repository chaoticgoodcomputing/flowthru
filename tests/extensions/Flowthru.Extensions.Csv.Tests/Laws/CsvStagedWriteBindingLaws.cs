using Flowthru.Data.Catalog;
using Flowthru.Extensions.Csv.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.Csv.Tests.Laws;

/// <summary>Runs <see cref="IStagedWriteBindingLaws{T}"/> against <see cref="CsvFormat{TRow}"/> on a local file.</summary>
[LawsSubject(typeof(CsvFormat<>))]
[TestFixture]
public class CsvStagedWriteBindingLaws : IStagedWriteBindingLaws<IEnumerable<FlatRow>>
{
  private string _root = null!;

  [SetUp]
  public void SetUp() =>
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-staged-binding-{Guid.NewGuid():N}");

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IBinding<IEnumerable<FlatRow>> CreateBinding() =>
    Item.Of<IEnumerable<FlatRow>>("Rows")
      .Bind(b => b.Csv().AtPath(Path.Combine(_root, "rows.csv")))
      .Binding!;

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
        Name = "x",
        Value = -4,
      },
    ];
}
