using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>Runs <see cref="IBindingLaws{T}"/> against <see cref="MemoryBinding{T}"/>.</summary>
[LawsSubject(typeof(MemoryBinding<>))]
[TestFixture]
public class MemoryBindingLaws : IBindingLaws<int>
{
  protected override IBinding<int> CreateBinding() =>
    Item.Of<int>("Count").Bind(b => b.Memory()).Binding!;

  protected override IEnumerable<int> SampleValues() => [42, 0];
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a file binding over
/// <see cref="JsonArrayFormat{TRow}"/>, pointed at a file that doesn't exist yet.
/// </summary>
[LawsSubject(typeof(FileBinding<,,>))]
[LawsSubject(typeof(JsonArrayFormat<>))]
[TestFixture]
public class JsonArrayBindingLaws : IBindingLaws<IEnumerable<JsonExtArrayRow>>
{
  protected override IBinding<IEnumerable<JsonExtArrayRow>> CreateBinding() =>
    Item.Of<IEnumerable<JsonExtArrayRow>>("Rows")
      .Bind(b => b.Json().AtPath(Path.Combine(Scratch, "missing", "rows.json")))
      .Binding!;

  protected override IEnumerable<IEnumerable<JsonExtArrayRow>> SampleValues() =>
    [
      [
        new JsonExtArrayRow { Id = 1, Value = "one" },
        new JsonExtArrayRow { Id = 2, Value = "two" },
      ],
      [],
    ];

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
[LawsSubject(typeof(ConfigurationBinding<>))]
[TestFixture]
public class ConfigurationBindingLaws : IBindingLaws<ConfigurationBindingTests.SplitOptions>
{
  protected override IBinding<ConfigurationBindingTests.SplitOptions> CreateBinding() =>
    Item.Of<ConfigurationBindingTests.SplitOptions>("Split")
      .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Split"))
      .Binding!;

  protected override BindingContext Context =>
    new BindingContext(
      new ConfigurationBuilder()
        .AddInMemoryCollection(
          new Dictionary<string, string?>
          {
            ["Flowthru:Flows:Split:TestSize"] = "0.2",
            ["Flowthru:Flows:Split:Seed"] = "7",
          }
        )
        .Build()
    ).ForItem("Split");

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
[LawsSubject(typeof(DirectoryBinding<>))]
[TestFixture]
public class DirectoryBindingLaws : IBindingLaws<DirectoryOf<JsonExtSingletonRow>>
{
  protected override IBinding<DirectoryOf<JsonExtSingletonRow>> CreateBinding() =>
    Item.Of<DirectoryOf<JsonExtSingletonRow>>("Docs")
      .Bind(b => b.Directory(f => f.Json()).AtPath(Path.Combine(Scratch, "missing", "docs")))
      .Binding!;

  protected override IEnumerable<DirectoryOf<JsonExtSingletonRow>> SampleValues() =>
    [
      new DirectoryOf<JsonExtSingletonRow>(
        new Dictionary<string, JsonExtSingletonRow>
        {
          ["a.json"] = new() { Id = 1, Name = "a" },
          ["b.json"] = new() { Id = 2, Name = "b" },
        }
      ),
    ];

  protected override void AssertSameValue(
    DirectoryOf<JsonExtSingletonRow> expected,
    DirectoryOf<JsonExtSingletonRow> actual
  ) => Assert.That(actual.Values, Is.EquivalentTo(expected.Values));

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
[LawsSubject(typeof(FileBinding<,,>))]
[LawsSubject(typeof(JsonFormat<>))]
[TestFixture]
public class JsonBindingLaws : IBindingLaws<JsonExtSingletonRow>
{
  protected override IBinding<JsonExtSingletonRow> CreateBinding() =>
    Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().AtPath(Path.Combine(Scratch, "missing", "row.json")))
      .Binding!;

  protected override IEnumerable<JsonExtSingletonRow> SampleValues() =>
    [new JsonExtSingletonRow { Id = 1, Name = "one" }];

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "row.json"),
    };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a JSON file binding on a root,
/// whose local medium reads <c>Root</c> beside <c>Path</c>.
/// </summary>
[LawsSubject(typeof(FileBinding<,,>))]
[LawsSubject(typeof(LocalMedium))]
[TestFixture]
public class RootedJsonBindingLaws : IBindingLaws<JsonExtSingletonRow>
{
  protected override IBinding<JsonExtSingletonRow> CreateBinding() =>
    Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("missing/row.json"))
      .Binding!;

  protected override BindingContext Context =>
    new BindingContext().WithRoot(LocalRoot.Data, Scratch).ForItem("Laws");

  protected override IEnumerable<JsonExtSingletonRow> SampleValues() =>
    [new JsonExtSingletonRow { Id = 1, Name = "one" }];

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [LocalMedium.RootKey] = "Elsewhere",
      [BindingKeys.Path] = "elsewhere/row.json",
    };
}

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against a <see cref="DirectoryBinding{T}"/>
/// on a root, which reads <c>Root</c> beside <c>Path</c> and <c>FilePattern</c>.
/// </summary>
[LawsSubject(typeof(DirectoryBinding<>))]
[TestFixture]
public class RootedDirectoryBindingLaws : IBindingLaws<DirectoryOf<JsonExtSingletonRow>>
{
  protected override IBinding<DirectoryOf<JsonExtSingletonRow>> CreateBinding() =>
    Item.Of<DirectoryOf<JsonExtSingletonRow>>("Docs")
      .Bind(b => b.Directory(f => f.Json()).OnLocal(LocalRoot.Data).At("missing/docs"))
      .Binding!;

  protected override BindingContext Context =>
    new BindingContext().WithRoot(LocalRoot.Data, Scratch).ForItem("Laws");

  protected override IEnumerable<DirectoryOf<JsonExtSingletonRow>> SampleValues() =>
    [
      new DirectoryOf<JsonExtSingletonRow>(
        new Dictionary<string, JsonExtSingletonRow>
        {
          ["a.json"] = new() { Id = 1, Name = "a" },
        }
      ),
    ];

  protected override void AssertSameValue(
    DirectoryOf<JsonExtSingletonRow> expected,
    DirectoryOf<JsonExtSingletonRow> actual
  ) => Assert.That(actual.Values, Is.EquivalentTo(expected.Values));

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [LocalMedium.RootKey] = "Elsewhere",
      [BindingKeys.Path] = "elsewhere/docs",
      [DirectoryBinding<JsonExtSingletonRow>.FilePatternKey] = "*.doc.json",
    };
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against a file binding over <see cref="TextFormat"/>.</summary>
[LawsSubject(typeof(FileBinding<,,>))]
[LawsSubject(typeof(TextFormat))]
[TestFixture]
public class TextBindingLaws : IBindingLaws<string>
{
  protected override IBinding<string> CreateBinding() =>
    Item.Of<string>("Notes")
      .Bind(b => b.Text().AtPath(Path.Combine(Scratch, "missing", "notes.txt")))
      .Binding!;

  protected override IEnumerable<string> SampleValues() => ["notes\nover two lines", ""];

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string>
    {
      [BindingKeys.Path] = Path.Combine(Scratch, "elsewhere", "notes.txt"),
    };
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against a file binding over <see cref="BinaryFormat"/>.</summary>
[LawsSubject(typeof(FileBinding<,,>))]
[LawsSubject(typeof(BinaryFormat))]
[TestFixture]
public class BinaryBindingLaws : IBindingLaws<byte[]>
{
  protected override IBinding<byte[]> CreateBinding() =>
    Item.Of<byte[]>("Blob")
      .Bind(b => b.Binary().AtPath(Path.Combine(Scratch, "missing", "blob.bin")))
      .Binding!;

  protected override IEnumerable<byte[]> SampleValues() =>
    [
      [0x00, 0xff, 0x10, 0x80],
      [],
    ];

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
[LawsSubject(typeof(ComposedStorageAdapter<,>))]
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
[LawsSubject(typeof(FileStorageMedium))]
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
