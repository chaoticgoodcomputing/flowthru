using System.Collections.Immutable;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Core.SourceGenerators.Step;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// A step that writes an item declared <c>.ReadOnly()</c> (FT1102), or reads
/// one declared <c>.WriteOnly()</c> (FT1415), fails the build, whether the
/// catalog is in the same project (read from source) or another one (read
/// from the attributes the generator writes on its assembly). A declaration
/// the analyzers can't read is left to pre-flight.
/// </summary>
[TestFixture]
public class ItemRestrictionAnalyzerTests
{
  private const string CatalogSource = """
    using System.Collections.Generic;
    using Flowthru.Data.Catalog;

    namespace Shop;

    public sealed class Catalog : CatalogAbstract
    {
      public IItem<string> Prices =>
        Declare(Item.Of<string>("Prices").ReadOnly().Bind(b => b.Text().AtPath("p.txt")));

      public IItem<string> Audit =>
        Declare(Item.Of<string>("Audit").WriteOnly().Bind(b => b.Text().AtPath("a.txt")));

      public IItem<string> Notes =>
        Declare(Item.Of<string>("Notes").MaxWriters(1).Bind(b => b.Text().AtPath("n.txt")));

      public IItem<string> Helper => Declare(Build("Helper"));

      private static ItemAnchor<string, SingleEnvironment> Build(string label) =>
        Item.Of<string>(label).ReadOnly();
    }
    """;

  private static string Consumer(string step) =>
    $$"""
      using Flowthru.Flow;

      namespace Reader;

      public static class Flows
      {
        public static FlowBuilder Build(FlowBuilder b, Shop.Catalog catalog) => {{step}};
      }
      """;

  private static DiagnosticAnalyzer[] Analyzers =>
    [new ReadOnlyItemOutputAnalyzer(), new WriteOnlyItemInputAnalyzer()];

  private static async Task<ImmutableArray<Diagnostic>> SameProject(string step)
  {
    var compilation = AnalyzerTestHarness.CreateCompilation(
      new[] { CatalogSource, Consumer(step) },
      new[] { typeof(CatalogAbstract).Assembly }
    );
    return Relevant(
      await compilation
        .WithAnalyzers(ImmutableArray.Create(Analyzers))
        .GetAllDiagnosticsAsync()
    );
  }

  private static async Task<ImmutableArray<Diagnostic>> OtherProject(string step)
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
      .CreateCompilation(new[] { Consumer(step) }, new[] { typeof(CatalogAbstract).Assembly })
      .WithAssemblyName("Consumer")
      .AddReferences(MetadataReference.CreateFromImage(image.ToArray()));
    return Relevant(
      await consumer.WithAnalyzers(ImmutableArray.Create(Analyzers)).GetAllDiagnosticsAsync()
    );
  }

  private static ImmutableArray<Diagnostic> Relevant(ImmutableArray<Diagnostic> diagnostics) =>
    diagnostics
      .Where(d => d.Id is "FT1102" or "FT1415" || d.Severity == DiagnosticSeverity.Error)
      .ToImmutableArray();

  private static string Render(IEnumerable<Diagnostic> diagnostics) =>
    string.Join("\n", diagnostics.Select(d => d.ToString()));

  private static string Step(string inputs, string outputs) =>
    $"b.AddStep<string, string>(\"step\", s => s, inputs: {inputs}, outputs: {outputs})";

  [Test]
  public async Task WritingAReadOnlyItem_IsFt1102()
  {
    var diagnostics = await SameProject(Step("catalog.Notes", "catalog.Prices"));

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1102" }), Render(diagnostics));
    Assert.That(diagnostics[0].GetMessage(), Does.Contain("Prices").And.Contain(".ReadOnly()"));
  }

  [Test]
  public async Task ReadingAReadOnlyItem_IsFine() =>
    Assert.That(await SameProject(Step("catalog.Prices", "catalog.Notes")), Is.Empty);

  [Test]
  public async Task ReadingAWriteOnlyItem_IsFt1415()
  {
    var diagnostics = await SameProject(Step("catalog.Audit", "catalog.Notes"));

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1415" }), Render(diagnostics));
    Assert.That(
      diagnostics[0].GetMessage(),
      Does.Contain("'Audit'").And.Contain(".WriteOnly()")
    );
  }

  [Test]
  public async Task WritingAWriteOnlyItem_IsFine() =>
    Assert.That(await SameProject(Step("catalog.Notes", "catalog.Audit")), Is.Empty);

  [Test]
  public async Task AWriteOnlyItemAmongVariadicInputs_IsFt1415_OnThatElement()
  {
    var diagnostics = await SameProject(
      "b.AddStep<string, string>(\"step\", s => string.Concat(s), "
        + "inputs: [catalog.Notes, catalog.Audit], outputs: catalog.Prices)"
    );

    Assert.That(
      diagnostics.Select(d => d.Id).OrderBy(id => id),
      Is.EqualTo(new[] { "FT1102", "FT1415" }),
      Render(diagnostics)
    );
    var ft1415 = diagnostics.Single(d => d.Id == "FT1415");
    Assert.That(
      ft1415.Location.SourceTree!.GetText().ToString(ft1415.Location.SourceSpan),
      Is.EqualTo("catalog.Audit")
    );
  }

  [Test]
  public async Task ACapacityCeiling_IsNoRestrictionOnUse() =>
    Assert.That(await SameProject(Step("catalog.Notes", "catalog.Notes")), Is.Empty);

  [Test]
  public async Task ADeclarationTheAnalyzerCantRead_IsLeftToPreFlight() =>
    Assert.That(await SameProject(Step("catalog.Notes", "catalog.Helper")), Is.Empty);

  [Test]
  public async Task AcrossProjects_WritingAReadOnlyItem_IsFt1102() =>
    Assert.That(
      (await OtherProject(Step("catalog.Notes", "catalog.Prices"))).Select(d => d.Id),
      Is.EqualTo(new[] { "FT1102" })
    );

  [Test]
  public async Task AcrossProjects_ReadingAWriteOnlyItem_IsFt1415() =>
    Assert.That(
      (await OtherProject(Step("catalog.Audit", "catalog.Notes"))).Select(d => d.Id),
      Is.EqualTo(new[] { "FT1415" })
    );

  [Test]
  public async Task AcrossProjects_UsesTheRestrictionsAllow_AreFine() =>
    Assert.That(await OtherProject(Step("catalog.Prices", "catalog.Audit")), Is.Empty);

  [Test]
  public void TheGenerator_RecordsTheRestrictions()
  {
    var generated = AnalyzerTestHarness
      .RunGenerator(
        new DeclaredCapabilitiesGenerator(),
        CatalogSource,
        typeof(CatalogAbstract).Assembly
      )
      .GeneratedSources.Single().Source;

    Assert.That(
      generated,
      Does.Contain("\"Prices\", Restrictions = new[] { \"ReadOnly\" }")
        .And.Contain("\"Audit\", Restrictions = new[] { \"WriteOnly\" }")
        .And.Contain("\"Notes\")]")
    );
  }
}
