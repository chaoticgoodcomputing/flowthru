using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Data.Catalog;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Behavioural tests for <see cref="CatalogPropertyGenerator"/>. The
/// generator emits partial property bodies for catalog properties
/// annotated with <c>[JsonItem("path")]</c> as a declared item bound to a
/// JSON file: <c>Declare(Item.Of&lt;T&gt;("Name").Bind(b =&gt; b.Json().OnLocal(LocalRoot.Data).At("path")))</c>,
/// where <c>T</c> is the property's container type.
/// </summary>
[TestFixture]
public class CatalogPropertyGeneratorTests
{
  // ── Gating: partial keyword required ──────────────────────────────────

  [Test]
  public void NonPartialProperty_EmitsNothing()
  {
    // ExtractCatalogProperty requires the property to be marked `partial`
    // (the generator emits a partial body, so the user's slot must be
    // partial). A non-partial property is silently filtered out.
    var source = """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public partial class Catalog : CatalogAbstract
      {
        [JsonItem("path/to/file.json")]
        public IItem<IEnumerable<Row>> Rows { get; } = null!;
      }

      public record Row(int X);
      """;

    var result = AnalyzerTestHarness.RunGenerator(
      new CatalogPropertyGenerator(),
      source,
      typeof(JsonItemAttribute).Assembly
    );

    Assert.That(
      result.GeneratedSources,
      Is.Empty,
      "Non-partial property must not trigger generated source."
    );
  }

  // ── Enumerable shape ──────────────────────────────────────────────────

  [Test]
  public void EnumerableIItemProperty_EmitsEnumerableJsonFactory()
  {
    var source = """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);

      public partial class Catalog : CatalogAbstract
      {
        [JsonItem("data/rows.json")]
        public partial IItem<IEnumerable<Row>> Rows { get; }
      }
      """;

    var emitted = EmitFirstSource(source);

    Assert.That(
      emitted,
      Does.Contain(
        "Declare(global::Flowthru.Data.Catalog.Item.Of<global::System.Collections.Generic.IEnumerable<global::Sample.Row>>(\"Rows\")"
      ),
      "An IItem<IEnumerable<T>> property must declare an IEnumerable<T> item labelled after the property."
    );
    Assert.That(
      emitted,
      Does.Contain(
        ".Bind(b => b.Json().OnLocal(global::Flowthru.Data.Catalog.LocalRoot.Data).At(\"data/rows.json\")))"
      ),
      "A relative path from the JsonItem attribute goes on LocalRoot.Data."
    );
    Assert.That(emitted, Does.Not.Contain("CreateItem"));
  }

  [Test]
  public void AnAbsoluteJsonItemPath_StaysOnAtPath()
  {
    const string source = """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);

      public partial class Catalog : CatalogAbstract
      {
        [JsonItem("/srv/rows.json")]
        public partial IItem<IEnumerable<Row>> Rows { get; }
      }
      """;

    Assert.That(
      EmitFirstSource(source),
      Does.Contain(".Bind(b => b.Json().AtPath(\"/srv/rows.json\")))")
    );
  }

  // ── Singleton shape ───────────────────────────────────────────────────

  [Test]
  public void SingletonIItemProperty_EmitsSingletonJsonFactory()
  {
    var source = """
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Config(int Threshold);

      public partial class Catalog : CatalogAbstract
      {
        [JsonItem("config.json")]
        public partial IItem<Config> Config { get; }
      }
      """;

    var emitted = EmitFirstSource(source);

    Assert.That(
      emitted,
      Does.Contain(
        "Declare(global::Flowthru.Data.Catalog.Item.Of<global::Sample.Config>(\"Config\")"
      ),
      "An IItem<T> property must declare a T item."
    );
    Assert.That(
      emitted,
      Does.Not.Contain("IEnumerable"),
      "A singleton property must not be declared as a collection."
    );
  }

  // ── Path escaping ─────────────────────────────────────────────────────

  [Test]
  public void PathWithDoubleQuotes_IsEscapedInGeneratedString()
  {
    // The generator runs the path through SymbolDisplayFormatExt.EscapeStringLiteral
    // before splicing it into the generated source. A double-quote in
    // the path must be backslash-escaped so the emitted C# remains
    // valid.
    var source = """"
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);

      public partial class Catalog : CatalogAbstract
      {
        [JsonItem("path/with\"quote.json")]
        public partial IItem<IEnumerable<Row>> Rows { get; }
      }
      """";

    var emitted = EmitFirstSource(source);
    Assert.That(
      emitted,
      Does.Contain(@"path/with\""quote.json"),
      "Double quotes in the path must be backslash-escaped in the emitted string literal."
    );
  }

  // ── Multiple properties on one catalog ────────────────────────────────

  [Test]
  public void TwoCatalogPropertiesOnSameClass_EmitInSinglePartialFile()
  {
    // The generator groups emissions by containing class so the user
    // sees one `partial class` per file, not one per property.
    var source = """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);
      public record Config(int Threshold);

      public partial class Catalog : CatalogAbstract
      {
        [JsonItem("rows.json")]
        public partial IItem<IEnumerable<Row>> Rows { get; }

        [JsonItem("config.json")]
        public partial IItem<Config> Config { get; }
      }
      """;

    var result = AnalyzerTestHarness.RunGenerator(
      new CatalogPropertyGenerator(),
      source,
      typeof(JsonItemAttribute).Assembly
    );

    var files = result
      .GeneratedSources.Where(g => g.HintName.Contains("Catalog.JsonItems.g.cs"))
      .ToList();
    Assert.That(
      files,
      Has.Count.EqualTo(1),
      "Both properties on one catalog class should collapse into a single emitted file. Generated: "
        + string.Join(", ", result.GeneratedSources.Select(g => g.HintName))
    );

    var emitted = files[0].Source;
    Assert.That(emitted, Does.Contain("Rows"));
    Assert.That(emitted, Does.Contain("Config"));
    Assert.That(emitted, Does.Contain("IEnumerable<global::Sample.Row>>(\"Rows\")"));
    Assert.That(emitted, Does.Contain("Item.Of<global::Sample.Config>(\"Config\")"));
  }

  // ── Hint-name / header ────────────────────────────────────────────────

  [Test]
  public void EmittedSource_HasAutoGeneratedHeaderAndExpectedHintName()
  {
    var source = """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample.Catalogs;

      public record Row(int X);

      public partial class MyCatalog : CatalogAbstract
      {
        [JsonItem("rows.json")]
        public partial IItem<IEnumerable<Row>> Rows { get; }
      }
      """;

    var result = AnalyzerTestHarness.RunGenerator(
      new CatalogPropertyGenerator(),
      source,
      typeof(JsonItemAttribute).Assembly
    );

    var match = result.GeneratedSources.FirstOrDefault(g =>
      g.HintName == "Sample.Catalogs.MyCatalog.JsonItems.g.cs"
    );
    Assert.That(
      match.Source,
      Is.Not.Null,
      "Hint name should be `{Namespace}.{TypeName}.JsonItems.g.cs`. Generated: "
        + string.Join(", ", result.GeneratedSources.Select(g => g.HintName))
    );
    Assert.That(match.Source, Does.Contain("// <auto-generated/>"));
    Assert.That(match.Source, Does.Contain("#nullable enable"));
    Assert.That(match.Source, Does.Contain("namespace Sample.Catalogs;"));
    Assert.That(match.Source, Does.Contain("partial class MyCatalog"));
  }

  // ── helper ────────────────────────────────────────────────────────────

  private static string EmitFirstSource(string source)
  {
    var result = AnalyzerTestHarness.RunGenerator(
      new CatalogPropertyGenerator(),
      source,
      typeof(JsonItemAttribute).Assembly
    );
    Assert.That(
      result.GeneratedSources,
      Is.Not.Empty,
      "Expected at least one generated file. Diagnostics: "
        + string.Join("; ", result.Diagnostics.Select(d => d.GetMessage()))
    );
    return result.GeneratedSources[0].Source;
  }
}
