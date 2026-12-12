using System.Collections.Immutable;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// FT1414: <c>.AsStream()</c> on a catalog item whose declaration didn't opt
/// into <c>.Streamable()</c> fails the build, as does <c>.InPlace()</c>
/// without an in-place opt-in, or without the one the parameter it's passed
/// to demands, whether the catalog is in the same project (read from source)
/// or another one (read from the attributes the generator writes on its
/// assembly).
/// </summary>
[TestFixture]
public class Ft1414ViewWithoutOptInAnalyzerTests
{
  private const string CatalogSource = """
    using System.Collections.Generic;
    using Flowthru.Data.Catalog;
    using Flowthru.Data.Schema;

    namespace Shop;

    public sealed record Order : IStructuredSerializable
    {
      public int Id { get; init; }
    }

    public sealed class Catalog : CatalogAbstract
    {
      public IItem<IEnumerable<Order>> Orders =>
        Declare(Item.Of<IEnumerable<Order>>("Orders").Streamable().Bind(b => b.Json().AtPath("o.json")));

      public IItem<IEnumerable<Order>> Plain =>
        Declare(Item.Of<IEnumerable<Order>>("Plain").Bind(b => b.Json().AtPath("p.json")));

      public IItem<IEnumerable<Order>> Helper => Declare(Build("Helper"));

      public IItem<IEnumerable<Order>> HelperStreams =>
        Declare(Build("HelperStreams").Streamable().Bind(b => b.Json().AtPath("s.json")));

      public IItem<IEnumerable<Order>> Dynamic => Declare(Field);

      private static readonly ItemAnchor<IEnumerable<Order>, SingleEnvironment> Field =
        Item.Of<IEnumerable<Order>>("Dynamic");

      public IItem<IEnumerable<Order>> Audited =>
        Declare(
          Item.Of<IEnumerable<Order>>("Audited")
            .Staged(b => b.Memory())
            .Bind(b => b.Json().AtPath("a.json"))
        );

      public IItem<IEnumerable<Order>> Exported =>
        Declare(Item.Of<IEnumerable<Order>>("Exported").BulkExportable());

      private static ItemAnchor<IEnumerable<Order>, SingleEnvironment> Build(string label) =>
        Item.Of<IEnumerable<Order>>(label);
    }

    internal sealed class InternalCatalog : CatalogAbstract
    {
      public IItem<IEnumerable<Order>> Hidden =>
        Declare(Item.Of<IEnumerable<Order>>("Hidden").Bind(b => b.Json().AtPath("h.json")));
    }
    """;

  private static string Consumer(string read) =>
    $$"""
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;

      namespace Reader;

      public static class Reads
      {
        public static object Read(Shop.Catalog catalog) => {{read}};

        private static object Import(
          [DemandsCapability(ItemCapability.BulkImportable)] InPlaceView<IEnumerable<Shop.Order>> target
        ) => target;
      }
      """;

  private static async Task<ImmutableArray<Diagnostic>> SameProject(string read) =>
    (
      await AnalyzerTestHarness.RunAsync(
        new ViewWithoutOptInAnalyzer(),
        new[] { CatalogSource, Consumer(read) },
        typeof(CatalogAbstract).Assembly
      )
    )
      .Where(d => d.Id == "FT1414" || d.Severity == DiagnosticSeverity.Error)
      .ToImmutableArray();

  private static async Task<ImmutableArray<Diagnostic>> OtherProject(string read)
  {
    var catalog = AnalyzerTestHarness
      .RunGenerator(
        new DeclaredCapabilitiesGenerator(),
        CatalogSource,
        typeof(CatalogAbstract).Assembly
      )
      .OutputCompilation;
    using var image = new MemoryStream();
    var emitted = catalog.Emit(image);
    Assert.That(emitted.Success, Is.True, string.Join("\n", emitted.Diagnostics));

    var consumer = AnalyzerTestHarness
      .CreateCompilation(new[] { Consumer(read) }, new[] { typeof(CatalogAbstract).Assembly })
      .WithAssemblyName("Consumer")
      .AddReferences(MetadataReference.CreateFromImage(image.ToArray()));
    return (
      await consumer
        .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ViewWithoutOptInAnalyzer()))
        .GetAllDiagnosticsAsync()
    )
      .Where(d => d.Id == "FT1414" || d.Severity == DiagnosticSeverity.Error)
      .ToImmutableArray();
  }

  private static string Render(IEnumerable<Diagnostic> diagnostics) =>
    string.Join("\n", diagnostics.Select(d => d.ToString()));

  [Test]
  public async Task AsStream_OnAnItemDeclaredWithoutStreamable_IsAnError()
  {
    var diagnostics = await SameProject("catalog.Plain.AsStream()");

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1414" }), Render(diagnostics));
    Assert.That(diagnostics[0].GetMessage(), Does.Contain("'Plain'").And.Contain(".Streamable()"));
  }

  [Test]
  public async Task TheDiagnostic_PointsAtTheDeclarationsItemOf()
  {
    var diagnostic = (await SameProject("catalog.Plain.AsStream()")).Single();

    var location = diagnostic.AdditionalLocations.Single();

    Assert.That(
      location.SourceTree!.GetText().ToString(location.SourceSpan),
      Is.EqualTo("Item.Of<IEnumerable<Order>>(\"Plain\")")
    );
  }

  [Test]
  public async Task Staging_OnAnItemDeclaredWithoutStaged_IsAnError()
  {
    var diagnostics = await SameProject("catalog.Plain.Staging()");

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1414" }), Render(diagnostics));
    Assert.That(diagnostics[0].GetMessage(), Does.Contain("'Plain'").And.Contain(".Staged()"));
  }

  [Test]
  public async Task Staging_OnAnItemWithAStagingItem_IsFine() =>
    Assert.That(await SameProject("catalog.Audited.Staging()"), Is.Empty);

  [Test]
  public async Task Staging_OnAnItemDeclaredInAnotherProject_IsChecked()
  {
    Assert.That(await OtherProject("catalog.Audited.Staging()"), Is.Empty);
    Assert.That(
      (await OtherProject("catalog.Plain.Staging()")).Select(d => d.Id),
      Is.EqualTo(new[] { "FT1414" })
    );
  }

  [Test]
  public async Task AsStream_OnAStreamableItem_IsFine() =>
    Assert.That(await SameProject("catalog.Orders.AsStream()"), Is.Empty);

  [Test]
  public async Task AsStream_OnADeclarationItCantRead_IsLeftToRunTime() =>
    Assert.That(await SameProject("catalog.Dynamic.AsStream()"), Is.Empty);

  [Test]
  public async Task AsStream_OnAHelperBuiltItemWithoutStreamable_IsAnError_WithNoFixLocation()
  {
    var diagnostics = await SameProject("catalog.Helper.AsStream()");

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1414" }), Render(diagnostics));
    // The helper's Item.Of builds other items too; the fix doesn't add an opt-in there.
    Assert.That(diagnostics[0].AdditionalLocations, Is.Empty);
  }

  [Test]
  public async Task AsStream_OnAHelperBuiltItemOptedInAtTheCallSite_IsFine() =>
    Assert.That(await SameProject("catalog.HelperStreams.AsStream()"), Is.Empty);

  [Test]
  public async Task AsStream_OnAnItemThatIsntACatalogProperty_IsLeftToRunTime() =>
    Assert.That(await SameProject("new[] { catalog.Plain }[0].AsStream()"), Is.Empty);

  [Test]
  public async Task AcrossProjects_AnItemDeclaredWithoutStreamable_IsAnError()
  {
    var diagnostics = await OtherProject("catalog.Plain.AsStream()");

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1414" }), Render(diagnostics));
    Assert.That(diagnostics[0].AdditionalLocations, Is.Empty);
  }

  [Test]
  public async Task AcrossProjects_AStreamableItem_IsFine() =>
    Assert.That(await OtherProject("catalog.Orders.AsStream()"), Is.Empty);

  [Test]
  public async Task AcrossProjects_ADeclarationTheGeneratorCouldntRead_IsLeftToRunTime() =>
    Assert.That(await OtherProject("catalog.Dynamic.AsStream()"), Is.Empty);

  [Test]
  public async Task AcrossProjects_AHelperBuiltItem_IsChecked()
  {
    Assert.That(await OtherProject("catalog.HelperStreams.AsStream()"), Is.Empty);
    Assert.That(
      (await OtherProject("catalog.Helper.AsStream()")).Select(d => d.Id),
      Is.EqualTo(new[] { "FT1414" })
    );
  }

  [Test]
  public async Task InPlace_OnAnItemWithNoInPlaceOptIn_IsAnError_NamingEachOptInThatWouldDo()
  {
    var diagnostics = await SameProject("catalog.Plain.InPlace()");

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1414" }), Render(diagnostics));
    Assert.That(
      diagnostics[0].GetMessage(),
      Does.Contain("one of .ByteAddressable(), .BulkExportable() or .BulkImportable()")
    );
    // No single opt-in to add, so the fix isn't offered.
    Assert.That(
      diagnostics[0].Properties,
      Does.Not.ContainKey(ViewWithoutOptInAnalyzer.OptInProperty)
    );
  }

  [Test]
  public async Task InPlace_OnAnItemWithAnyInPlaceOptIn_IsFine() =>
    Assert.That(await SameProject("catalog.Exported.InPlace()"), Is.Empty);

  [Test]
  public async Task InPlace_PassedToAParameterThatDemandsACapability_NeedsThatOptIn()
  {
    var diagnostics = await SameProject("Import(catalog.Exported.InPlace())");

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1414" }), Render(diagnostics));
    Assert.That(
      diagnostics[0].GetMessage(),
      Does.Contain("'Exported'").And.Contain(".BulkImportable()")
    );
    Assert.That(
      diagnostics[0].Properties[ViewWithoutOptInAnalyzer.OptInProperty],
      Is.EqualTo("BulkImportable")
    );
  }

  [Test]
  public async Task AcrossProjects_InPlace_ReadsTheExportedOptIns()
  {
    Assert.That(await OtherProject("catalog.Exported.InPlace()"), Is.Empty);
    Assert.That(
      (await OtherProject("Import(catalog.Exported.InPlace())")).Select(d => d.Id),
      Is.EqualTo(new[] { "FT1414" })
    );
  }

  [Test]
  public void TheGenerator_ListsEveryReadableDeclarationsOptIns()
  {
    var generated = AnalyzerTestHarness
      .RunGenerator(
        new DeclaredCapabilitiesGenerator(),
        CatalogSource,
        typeof(CatalogAbstract).Assembly
      )
      .GeneratedSources.Single()
      .Source;

    Assert.That(
      generated,
      Does.Contain(
          "DeclaredCapabilitiesAttribute(typeof(global::Shop.Catalog), \"Orders\", \"Streamable\")"
        )
        .And.Contain("DeclaredCapabilitiesAttribute(typeof(global::Shop.Catalog), \"Plain\")")
        .And.Contain(
          "DeclaredCapabilitiesAttribute(typeof(global::Shop.Catalog), \"Exported\", \"BulkExportable\")"
        )
        .And.Contain(
          "DeclaredCapabilitiesAttribute(typeof(global::Shop.Catalog), \"HelperStreams\", \"Streamable\")"
        )
        .And.Contain("DeclaredCapabilitiesAttribute(typeof(global::Shop.Catalog), \"Helper\")")
        .And.Not.Contain("\"Dynamic\"")
        .And.Not.Contain("InternalCatalog")
    );
  }
}
