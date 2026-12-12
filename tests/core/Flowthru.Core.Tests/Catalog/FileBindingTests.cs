using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Core's file formats (JSON, text, binary) and the directory lift
/// bind in place as inspectable descriptions, and round-trip once resolved.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class FileBindingTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-file-binding-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  // ── JSON ─────────────────────────────────────────────────────────────

  [Test]
  public void JsonSingleton_IsDescribedWithoutAnAdapter()
  {
    var binding = Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("row.json"))
      .Binding;

    Assert.That(
      binding,
      Is.TypeOf<FileBinding<JsonExtSingletonRow, JsonFormat<JsonExtSingletonRow>, LocalMedium>>()
    );
    Assert.That(binding!.Format, Is.EqualTo("json"));
    Assert.That(binding.Values[BindingKeys.Path], Is.EqualTo("row.json"));
  }

  [Test]
  public void JsonSingleton_RoundTripsThroughBind()
  {
    var value = new JsonExtSingletonRow { Id = 7, Name = "seven" };

    var loaded = RoundTrip(
      Item.Of<JsonExtSingletonRow>("Row")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("row.json")),
      value
    );

    Assert.That(loaded, Is.EqualTo(value));
    Assert.That(File.Exists(Path.Combine(_root, "row.json")));
  }

  [Test]
  public void JsonArray_RoundTripsThroughBind()
  {
    var rows = new[]
    {
      new JsonExtArrayRow { Id = 1, Value = "a" },
      new JsonExtArrayRow { Id = 2, Value = "b" },
    };

    var binding = Item.Of<IEnumerable<JsonExtArrayRow>>("Rows")
      .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("rows.json"));
    var loaded = RoundTrip(binding, rows);

    Assert.That(
      binding.Binding,
      Is.TypeOf<
        FileBinding<IEnumerable<JsonExtArrayRow>, JsonArrayFormat<JsonExtArrayRow>, LocalMedium>
      >()
    );
    Assert.That(loaded, Is.EqualTo(rows));
  }

  [Test]
  public void Json_ConfiguredPath_ReachesTheAdapter()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Row:Path"] = "elsewhere.json" }
      )
      .Build();
    var context = new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, _root);
    var binding = Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("row.json"))
      .Binding!;

    Save(
      context.Resolve("Row", binding).CreateAdapter(context),
      new JsonExtSingletonRow { Id = 1, Name = "x" }
    );

    Assert.That(File.Exists(Path.Combine(_root, "elsewhere.json")));
    Assert.That(File.Exists(Path.Combine(_root, "row.json")), Is.False);
  }

  [Test]
  public void AtPath_WithAScheme_FailsWhenTheAdapterIsBuilt_NamingTheMediumMethod()
  {
    var binding = Item.Of<JsonExtSingletonRow>("Row")
      .Bind(b => b.Json().AtPath("s3://bucket/row.json"))
      .Binding!;

    Assert.That(
      () => binding.CreateAdapter(BindingContext.Empty),
      Throws
        .InvalidOperationException.With.Message.Contain("local file path")
        .And.Message.Contain(".OnS3(")
    );
  }

  // ── Text and binary ──────────────────────────────────────────────────

  [Test]
  public void Text_RoundTripsThroughBind()
  {
    var binding = Item.Of<string>("Notes")
      .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("notes.txt"));

    Assert.That(binding.Binding!.Format, Is.EqualTo("text"));
    Assert.That(RoundTrip(binding, "hello"), Is.EqualTo("hello"));
  }

  [Test]
  public void Binary_RoundTripsThroughBind()
  {
    var binding = Item.Of<byte[]>("Blob")
      .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("blob.bin"));

    Assert.That(binding.Binding!.Format, Is.EqualTo("binary"));
    Assert.That(RoundTrip(binding, new byte[] { 1, 2, 3 }), Is.EqualTo(new byte[] { 1, 2, 3 }));
  }

  [TestCase("")]
  [TestCase("  ")]
  public void AtPath_Blank_Throws(string path)
  {
    Assert.That(
      () => Item.Of<string>("Notes").Bind(b => b.Text().AtPath(path)),
      Throws.ArgumentException
    );
  }

  // ── Directory lift ───────────────────────────────────────────────────

  [Test]
  public void Directory_IsDescribedWithTheFileFormatsPattern()
  {
    var binding = Item.Of<DirectoryOf<JsonExtSingletonRow>>("Docs")
      .Bind(b => b.Directory(f => f.Json()).OnLocal(LocalRoot.Data).At("docs"))
      .Binding;

    var directory = (DirectoryBinding<JsonExtSingletonRow>)binding!;
    Assert.That(directory.Format, Is.EqualTo("directory"));
    Assert.That(directory.File.Format, Is.EqualTo("json"));
    Assert.That(directory.Values[BindingKeys.Path], Is.EqualTo("docs"));
    Assert.That(
      directory.Values[DirectoryBinding<JsonExtSingletonRow>.FilePatternKey],
      Is.EqualTo("*.json")
    );
  }

  [Test]
  public void Directory_RoundTripsThroughBind()
  {
    var docs = new DirectoryOf<JsonExtSingletonRow>(
      new Dictionary<string, JsonExtSingletonRow>
      {
        ["a.json"] = new() { Id = 1, Name = "a" },
        ["b.json"] = new() { Id = 2, Name = "b" },
      }
    );

    var loaded = RoundTrip(
      Item.Of<DirectoryOf<JsonExtSingletonRow>>("Docs")
        .Bind(b => b.Directory(f => f.Json()).OnLocal(LocalRoot.Data).At("docs")),
      docs
    );

    Assert.That(loaded.Count, Is.EqualTo(2));
    Assert.That(loaded.Values.Select(v => v.Name).Order(), Is.EqualTo(new[] { "a", "b" }));
  }

  [Test]
  public void Directory_ConfiguredFilePattern_ReachesTheAdapter()
  {
    Directory.CreateDirectory(Path.Combine(_root, "docs"));
    File.WriteAllText(Path.Combine(_root, "docs", "keep.data"), """{"id":1,"name":"keep"}""");
    File.WriteAllText(Path.Combine(_root, "docs", "skip.json"), """{"id":2,"name":"skip"}""");
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Docs:FilePattern"] = "*.data" }
      )
      .Build();
    var context = new BindingContext(configuration: configuration).WithRoot(LocalRoot.Data, _root);
    var binding = Item.Of<DirectoryOf<JsonExtSingletonRow>>("Docs")
      .Bind(b => b.Directory(f => f.Json()).OnLocal(LocalRoot.Data).At("docs"))
      .Binding!;

    var loaded = Load(context.Resolve("Docs", binding).CreateAdapter(context));

    Assert.That(loaded.Values.Select(v => v.Name), Is.EqualTo(new[] { "keep" }));
  }

  // ── helpers ──────────────────────────────────────────────────────────

  private T RoundTrip<T>(ItemAnchor<T, SingleEnvironment> anchor, T value)
    where T : notnull
  {
    var context = new BindingContext().WithRoot(LocalRoot.Data, _root);
    var adapter = context.Resolve(anchor.Label, anchor.Binding!).CreateAdapter(context);
    Save(adapter, value);
    return Load(adapter);
  }

  private static void Save<T>(IStorageAdapter<T> adapter, T value)
    where T : notnull
  {
    var result = adapter.Save(value).Run().GetAwaiter().GetResult();
    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>(), result.ToString());
  }

  [Test]
  public void ARowFileBinding_StagesWrites_ThroughItsHalves_AndIsLossless()
  {
    var binding = Item.Of<IEnumerable<JsonExtArrayRow>>("Rows")
      .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("rows.json"))
      .Binding!;

    Assert.That(binding.Traits, Is.EqualTo(new BindingTraits { LossyRoundTrip = false }));
    Assert.That(StagesWrites(binding), Is.True);
  }

  [Test]
  public void ASingleJsonDocument_StagesWrites()
  {
    Assert.That(
      StagesWrites(
        Item.Of<JsonExtSingletonRow>("Row")
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("row.json"))
          .Binding!
      ),
      Is.True
    );
  }

  [Test]
  public void ATextFileBinding_DoesNotStageWrites()
  {
    Assert.That(
      StagesWrites(
        Item.Of<string>("Notes")
          .Bind(b => b.Text().OnLocal(LocalRoot.Data).At("notes.txt"))
          .Binding!
      ),
      Is.False
    );
  }

  // Staging is evidence from the binding's halves: a format that stages over
  // a medium that can hold a staged write.
  private static bool StagesWrites<T>(IBinding<T> binding)
    where T : notnull =>
    ItemStaging.Of(binding, TestItems.DefaultContext.ForItem("Item")).StagesWrites;

  private static T Load<T>(IStorageAdapter<T> adapter)
    where T : notnull
  {
    var result = adapter.Load().Run().GetAwaiter().GetResult();
    Assert.That(result, Is.InstanceOf<EffResult<T>.Success>(), result.ToString());
    return ((EffResult<T>.Success)result).Value;
  }
}
