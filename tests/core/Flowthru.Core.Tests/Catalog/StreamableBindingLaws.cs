using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Runs <see cref="IStreamableBindingLaws{TRow}"/> against the JSON array
/// format (<see cref="JsonArrayFormat{TRow}"/>) on a local file, whose
/// streaming view is the composed file adapter's.
/// </summary>
[LawsSubject(typeof(JsonArrayFormat<>))]
[LawsSubject(typeof(ComposedStorageAdapter<,>))]
[TestFixture]
public class JsonArrayStreamableBindingLaws : IStreamableBindingLaws<JsonExtArrayRow>
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-streamable-json-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IItem<IEnumerable<JsonExtArrayRow>> CreateItem() =>
    TestItems.Bind(
      Item.Of<IEnumerable<JsonExtArrayRow>>("Rows")
        .Streamable()
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At($"rows-{Guid.NewGuid():N}.json")),
      new BindingContext().WithRoot(LocalRoot.Data, _root)
    );

  protected override IReadOnlyList<JsonExtArrayRow> SampleRows { get; } =
    [
      new() { Id = 1, Value = "one" },
      new() { Id = 2, Value = "two" },
      new() { Id = 3, Value = "three" },
    ];

  protected override IReadOnlyList<JsonExtArrayRow> OtherRows { get; } =
    [new() { Id = 9, Value = "nine" }, new() { Id = 8, Value = "eight" }];
}
