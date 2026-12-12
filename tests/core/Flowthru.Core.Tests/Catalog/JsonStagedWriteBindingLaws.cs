using Flowthru.Data.Catalog;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>Runs <see cref="IStagedWriteBindingLaws{T}"/> against the single-document <see cref="JsonFormat{T}"/> on a local file.</summary>
[LawsSubject(typeof(JsonFormat<>))]
[TestFixture]
public class JsonStagedWriteBindingLaws : IStagedWriteBindingLaws<JsonExtSingletonRow>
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

  protected override IBinding<JsonExtSingletonRow> CreateBinding() =>
    Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().AtPath(Path.Combine(_root, "row.json")))
      .Binding!;

  protected override JsonExtSingletonRow Stored { get; } = new() { Id = 1, Name = "stored" };

  protected override JsonExtSingletonRow Staged { get; } = new() { Id = 2, Name = "staged" };
}

/// <summary>Runs <see cref="IStagedWriteBindingLaws{T}"/> against <see cref="JsonArrayFormat{TRow}"/> on a local file.</summary>
[LawsSubject(typeof(JsonArrayFormat<>))]
[TestFixture]
public class JsonArrayStagedWriteBindingLaws : IStagedWriteBindingLaws<IEnumerable<JsonExtArrayRow>>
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

  protected override IBinding<IEnumerable<JsonExtArrayRow>> CreateBinding() =>
    Item.Of<IEnumerable<JsonExtArrayRow>>("Rows")
      .Bind(b => b.Json().AtPath(Path.Combine(_root, "rows.json")))
      .Binding!;

  protected override IEnumerable<JsonExtArrayRow> Stored { get; } =
    [new JsonExtArrayRow { Id = 1, Value = "stored" }];

  protected override IEnumerable<JsonExtArrayRow> Staged { get; } =
    [new JsonExtArrayRow { Id = 2, Value = "staged" }, new JsonExtArrayRow { Id = 3, Value = "x" }];
}
