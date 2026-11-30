using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Doc-comment metadata lifting in <see cref="CatalogPropertyGenerator"/>
/// ([ADR-0016](/src/core/docs/adr/0016-catalog-metadata.md)). A catalog
/// property's <c>/// &lt;summary&gt;</c> becomes the item's description, and
/// custom XML doc elements (<c>&lt;owner&gt;</c>, <c>&lt;classification&gt;</c>)
/// become its custom properties. The generator registers both against the
/// catalog type and property name.
/// </summary>
[TestFixture]
public class CatalogItemMetadataGeneratorTests
{
  [Test]
  public void Summary_IsRegisteredAsTheItemDescription()
  {
    var emitted = EmitMetadataSource(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);

      public class Catalog : CatalogAbstract
      {
        /// <summary>
        ///   Raw company
        ///   records.
        /// </summary>
        public IItem<IEnumerable<Row>> Companies =>
          Declare(Item.Of<IEnumerable<Row>>("Companies").Bind(b => b.Memory()));
      }
      """
    );

    Assert.That(emitted, Does.Contain("typeof(global::Sample.Catalog)"));
    Assert.That(emitted, Does.Contain("\"Companies\""));
    Assert.That(
      emitted,
      Does.Contain("\"Raw company records.\""),
      "The summary's whitespace should collapse to single spaces."
    );
  }

  [Test]
  public void CustomElements_AreRegisteredAsCustomProperties()
  {
    var emitted = EmitMetadataSource(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);

      public class Catalog : CatalogAbstract
      {
        /// <summary>Raw company records.</summary>
        /// <owner>data-platform</owner>
        /// <classification>internal</classification>
        /// <remarks>Not metadata.</remarks>
        public IItem<IEnumerable<Row>> Companies =>
          Declare(Item.Of<IEnumerable<Row>>("Companies").Bind(b => b.Memory()));
      }
      """
    );

    Assert.That(emitted, Does.Contain("[\"owner\"] = \"data-platform\""));
    Assert.That(emitted, Does.Contain("[\"classification\"] = \"internal\""));
    Assert.That(
      emitted,
      Does.Not.Contain("remarks"),
      "Standard doc tags are documentation, not custom metadata."
    );
  }

  [Test]
  public void SummaryReferences_RenderAsTheirTargetName()
  {
    var emitted = EmitMetadataSource(
      """
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Config(int X);

      public class Catalog : CatalogAbstract
      {
        /// <summary>Settings for <see cref="Config"/> with <c>X</c> "quoted".</summary>
        public IItem<Config> Settings =>
          Declare(Item.Of<Config>("Settings").Bind(b => b.Memory()));
      }
      """
    );

    Assert.That(emitted, Does.Contain("\"Settings for Config with X \\\"quoted\\\".\""));
  }

  [Test]
  public void JsonItemPartialProperty_LiftsItsDocComment()
  {
    var emitted = EmitMetadataSource(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);

      public partial class Catalog : CatalogAbstract
      {
        /// <summary>Rows from disk.</summary>
        /// <owner>data-platform</owner>
        [JsonItem("rows.json")]
        public partial IItem<IEnumerable<Row>> Rows { get; }
      }
      """
    );

    Assert.That(emitted, Does.Contain("\"Rows from disk.\""));
    Assert.That(emitted, Does.Contain("[\"owner\"] = \"data-platform\""));
  }

  [Test]
  public void UndocumentedItemsAndNonCatalogs_EmitNothing()
  {
    var result = AnalyzerTestHarness.RunGenerator(
      new CatalogPropertyGenerator(),
      """
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Config(int X);

      public class Catalog : CatalogAbstract
      {
        public IItem<Config> Settings =>
          Declare(Item.Of<Config>("Settings").Bind(b => b.Memory()));
      }

      public class NotACatalog
      {
        /// <summary>Not a catalog item.</summary>
        public IItem<Config>? Settings { get; }
      }
      """,
      typeof(CatalogAbstract).Assembly
    );

    Assert.That(result.GeneratedSources, Is.Empty);
  }

  [Test]
  public void AMalformedDocComment_ReportsAWarning_InsteadOfDroppingItsMetadataSilently()
  {
    var result = AnalyzerTestHarness.RunGenerator(
      new CatalogPropertyGenerator(),
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);

      public class Catalog : CatalogAbstract
      {
        /// <summary>Raw company records.</summary>
        /// <owner>data-platform</ownr>
        public IItem<IEnumerable<Row>> Companies =>
          Declare(Item.Of<IEnumerable<Row>>("Companies").Bind(b => b.Memory()));
      }
      """,
      typeof(CatalogAbstract).Assembly
    );

    var warning = result.Diagnostics.Single(d => d.Id == "FT1410");
    Assert.That(warning.Severity, Is.EqualTo(DiagnosticSeverity.Warning));
    Assert.That(warning.GetMessage(), Does.Contain("Companies"));
    // Reported on the property's name.
    Assert.That(warning.Location.SourceSpan.Length, Is.EqualTo("Companies".Length));
    Assert.That(warning.Location.GetLineSpan().StartLinePosition.Line, Is.EqualTo(10));
  }

  [Test]
  public void GeneratedRegistration_Compiles()
  {
    var result = AnalyzerTestHarness.RunGenerator(
      new CatalogPropertyGenerator(),
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;
      namespace Sample;

      public record Row(int X);

      public class Catalog : CatalogAbstract
      {
        /// <summary>Raw company records.</summary>
        /// <owner>data-platform</owner>
        public IItem<IEnumerable<Row>> Companies =>
          Declare(Item.Of<IEnumerable<Row>>("Companies").Bind(b => b.Memory()));
      }
      """,
      typeof(CatalogAbstract).Assembly
    );

    var errors = result
      .OutputCompilation.GetDiagnostics()
      .Where(d => d.Severity == DiagnosticSeverity.Error)
      .Select(d => d.ToString())
      .ToList();
    Assert.That(errors, Is.Empty);
  }

  private static string EmitMetadataSource(string source)
  {
    var result = AnalyzerTestHarness.RunGenerator(
      new CatalogPropertyGenerator(),
      source,
      typeof(CatalogAbstract).Assembly
    );
    var metadata = result
      .GeneratedSources.Where(g =>
        g.HintName.EndsWith(".ItemMetadata.g.cs", StringComparison.Ordinal)
      )
      .ToList();
    Assert.That(
      metadata,
      Has.Count.EqualTo(1),
      "Expected one item-metadata file. Generated: "
        + string.Join(", ", result.GeneratedSources.Select(g => g.HintName))
    );
    return metadata[0].Source;
  }
}
