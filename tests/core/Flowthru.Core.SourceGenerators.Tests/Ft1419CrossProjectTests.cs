using System.Collections.Immutable;
using System.Reflection;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// FT1419 for a state catalog compiled in another project: the analyzer reads
/// the item's opt-ins from the attribute the generator writes on that
/// catalog's assembly, so a recorded-metadata item not declared
/// <c>.Persistent()</c> fails the host's build there too.
/// </summary>
[TestFixture]
public class Ft1419CrossProjectTests
{
  private const string StateCatalogSource = """
    using Flowthru.Data.Catalog;
    using Flowthru.State;

    namespace Shop;

    public sealed class StateCatalog : CatalogAbstract
    {
      public IItem<RecordedMetadata> Kept =>
        Declare(Item.Of<RecordedMetadata>("Kept").Persistent().Bind(b => b.Json().AtPath("m.json")));

      public IItem<RecordedMetadata> Loose =>
        Declare(Item.Of<RecordedMetadata>("Loose").Bind(b => b.Json().AtPath("l.json")));
    }
    """;

  private static string Host(string member) =>
    $$"""
      using Flowthru.Hosting;

      namespace Host;

      public static class Setup
      {
        public static IFlowthruBuilder Configure(IFlowthruBuilder b) =>
          b.UseRecordedMetadataStorage(sp =>
            ((Shop.StateCatalog)sp.GetService(typeof(Shop.StateCatalog))!).{{member}}
          );
      }
      """;

  private static async Task<ImmutableArray<Diagnostic>> FromAnotherProject(string member)
  {
    var catalog = AnalyzerTestHarness
      .RunGenerator(
        new DeclaredCapabilitiesGenerator(),
        StateCatalogSource,
        typeof(CatalogAbstract).Assembly
      )
      .OutputCompilation;
    using var image = new MemoryStream();
    var emitted = catalog.Emit(image);
    Assert.That(emitted.Success, Is.True, string.Join("\n", emitted.Diagnostics));

    var host = AnalyzerTestHarness
      .CreateCompilation(
        new[] { Host(member) },
        // IServiceProvider is forwarded from System.ComponentModel.
        new[] { typeof(CatalogAbstract).Assembly, Assembly.Load("System.ComponentModel") }
      )
      .WithAssemblyName("Host")
      .AddReferences(MetadataReference.CreateFromImage(image.ToArray()));
    var diagnostics = await host.WithAnalyzers(
        ImmutableArray.Create<DiagnosticAnalyzer>(new RecordedMetadataPersistenceAnalyzer())
      )
      .GetAllDiagnosticsAsync();
    return diagnostics
      .Where(d => d.Id == "FT1419" || d.Severity == DiagnosticSeverity.Error)
      .ToImmutableArray();
  }

  [Test]
  public async Task AnItemNotDeclaredPersistent_InAnotherProject_IsFt1419()
  {
    var diagnostics = await FromAnotherProject("Loose");

    Assert.That(
      diagnostics.Select(d => d.Id),
      Is.EqualTo(new[] { "FT1419" }),
      string.Join("\n", diagnostics)
    );
    Assert.That(diagnostics[0].GetMessage(), Does.Contain("Loose"));
    Assert.That(diagnostics[0].AdditionalLocations, Is.Empty, "No source to point at.");
  }

  [Test]
  public async Task AnItemDeclaredPersistent_InAnotherProject_IsFine() =>
    Assert.That(await FromAnotherProject("Kept"), Is.Empty);
}
