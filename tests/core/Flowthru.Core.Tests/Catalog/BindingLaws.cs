using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>Runs <see cref="IBindingLaws{T}"/> against <see cref="MemoryBinding{T}"/>.</summary>
[TestFixture]
public class MemoryBindingLaws : IBindingLaws<int>
{
  protected override IBinding<int> CreateBinding() =>
    Item.Of<int>("Count").Bind(b => b.Memory()).Binding!;
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="JsonArrayBinding{TRow}"/>,
/// a file binding, pointed at a file that doesn't exist yet.
/// </summary>
[TestFixture]
public class JsonArrayBindingLaws : IBindingLaws<IEnumerable<JsonExtArrayRow>>
{
  protected override IBinding<IEnumerable<JsonExtArrayRow>> CreateBinding() =>
    Item.Of<IEnumerable<JsonExtArrayRow>>("Rows")
      .Bind(b => b.Json().AtPath(Path.Combine(Scratch, "missing", "rows.json")))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "rows.json"),
    };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="ConfigurationBinding{T}"/>,
/// whose one value is the configuration section.
/// </summary>
[TestFixture]
public class ConfigurationBindingLaws : IBindingLaws<ConfigurationBindingTests.SplitOptions>
{
  protected override IBinding<ConfigurationBindingTests.SplitOptions> CreateBinding() =>
    Item.Of<ConfigurationBindingTests.SplitOptions>("Split")
      .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Split"))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [ConfigurationBinding<ConfigurationBindingTests.SplitOptions>.SectionKey] = "Elsewhere:Split",
    };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="DirectoryBinding{T}"/>,
/// a store that fills both halves, with its file format's values among its own.
/// </summary>
[TestFixture]
public class DirectoryBindingLaws : IBindingLaws<DirectoryOf<JsonExtSingletonRow>>
{
  protected override IBinding<DirectoryOf<JsonExtSingletonRow>> CreateBinding() =>
    Item.Of<DirectoryOf<JsonExtSingletonRow>>("Docs")
      .Bind(b => b.Directory(f => f.Json()).AtPath(Path.Combine(Scratch, "missing", "docs")))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "docs"),
      [DirectoryBinding<JsonExtSingletonRow>.FilePatternKey] = "*.doc.json",
    };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a file binding over the
/// single-document <see cref="JsonFormat{T}"/>.
/// </summary>
[TestFixture]
public class JsonBindingLaws : IBindingLaws<JsonExtSingletonRow>
{
  protected override IBinding<JsonExtSingletonRow> CreateBinding() =>
    Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().AtPath(Path.Combine(Scratch, "missing", "row.json")))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "row.json"),
    };
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against a file binding over <see cref="TextFormat"/>.</summary>
[TestFixture]
public class TextBindingLaws : IBindingLaws<string>
{
  protected override IBinding<string> CreateBinding() =>
    Item.Of<string>("Notes")
      .Bind(b => b.Text().AtPath(Path.Combine(Scratch, "missing", "notes.txt")))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "notes.txt"),
    };
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against a file binding over <see cref="BinaryFormat"/>.</summary>
[TestFixture]
public class BinaryBindingLaws : IBindingLaws<byte[]>
{
  protected override IBinding<byte[]> CreateBinding() =>
    Item.Of<byte[]>("Blob")
      .Bind(b => b.Binary().AtPath(Path.Combine(Scratch, "missing", "blob.bin")))
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "blob.bin"),
    };
}

/// <summary>
/// Runs <see cref="ISupportsStagedWriteLaws{T}"/> against the composed
/// adapter a JSON file binding builds: a file medium staged by a sibling
/// temp file.
/// </summary>
[TestFixture]
public class JsonFileStagedWriteLaws : ISupportsStagedWriteLaws<IEnumerable<JsonExtArrayRow>>
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-staged-json-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override IStorageAdapter<IEnumerable<JsonExtArrayRow>> CreateAdapter() =>
    Item.Of<IEnumerable<JsonExtArrayRow>>("Rows")
      .Bind(b => b.Json().AtPath(Path.Combine(_root, $"rows-{Guid.NewGuid():N}.json")))
      .Binding!.CreateAdapter(BindingContext.Empty.ForItem("Rows"));

  protected override IEnumerable<JsonExtArrayRow> Stored { get; } =
    [new JsonExtArrayRow { Id = 1, Value = "stored" }];

  protected override IEnumerable<JsonExtArrayRow> Staged { get; } =
    [new JsonExtArrayRow { Id = 2, Value = "staged" }, new JsonExtArrayRow { Id = 3, Value = "x" }];
}

/// <summary>Runs <see cref="ISupportsStagedMediumLaws"/> against <see cref="FileStorageMedium"/>.</summary>
[TestFixture]
public class FileStorageMediumStagedLaws : ISupportsStagedMediumLaws
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-staged-medium-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  protected override ISupportsStagedMedium CreateMedium() =>
    new FileStorageMedium(Path.Combine(_root, $"data-{Guid.NewGuid():N}.bin"));
}
