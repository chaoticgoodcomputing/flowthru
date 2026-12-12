using System.Collections.Immutable;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Core.SourceGenerators.Step;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// FT1425: a step that writes an item whose binding can only be read (a
/// format half that isn't an <c>IWritableFormat</c>, a medium half that isn't
/// an <c>IWritableMedium</c>, or a store that is neither) in any environment
/// fails the build, whether the catalog is in the same project or another.
/// </summary>
[TestFixture]
public class Ft1425UnwritableItemOutputAnalyzerTests
{
  private const string BindingsSource = """
    using System;
    using System.Collections.Generic;
    using Flowthru.Data.Catalog;
    using Flowthru.Data.Storage;

    namespace Shop;

    public abstract record Deployment : IClosedEnvironment
    {
      private Deployment() { }
      public sealed record Development : Deployment;
      public sealed record Production : Deployment;
    }

    // A remote medium that can be read but not written.
    public sealed record Feed(string Url) : Medium<Feed>
    {
      protected override Feed Self => this;
      public override string Location => Url;
      public override IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
      public override IReadOnlyList<string> AcceptedKeys => [];
      public override Feed WithValues(IReadOnlyDictionary<string, string> values) => this;
      public override IStorageMedium CreateMedium(BindingContext context) => throw new NotImplementedException();
    }

    // A format that only reads.
    public sealed record Report : FileFormat<string, Report>
    {
      protected override Report Self => this;
      public override string Format => "report";
      public override ByteEncoding ByteEncoding => new ByteEncoding.Opaque(Format);
      public override string DefaultFilePattern => "*.report";
      public override IReadOnlyList<string> AcceptedKeys => [];
      public override IStorageAdapter<string> CreateAdapter(IStorageMedium medium, BindingContext context) =>
        throw new NotImplementedException();
    }

    // A store that only reads, and one that writes.
    public sealed record Answer : StoreBinding<string, Answer>
    {
      protected override Answer Self => this;
      public override string Format => "answer";
      public override IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
      public override IReadOnlyList<string> AcceptedKeys => [];
      public override Answer WithValues(IReadOnlyDictionary<string, string> values) => this;
      public override IStorageAdapter<string> CreateAdapter(BindingContext context) => throw new NotImplementedException();
    }

    public sealed record Ledger : StoreBinding<string, Ledger>, IWritableFormat, IWritableMedium
    {
      protected override Ledger Self => this;
      public override string Format => "ledger";
      public override IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
      public override IReadOnlyList<string> AcceptedKeys => [];
      public override Ledger WithValues(IReadOnlyDictionary<string, string> values) => this;
      public override IStorageAdapter<string> CreateAdapter(BindingContext context) => throw new NotImplementedException();
    }

    public static class Bindings
    {
      public static FileBinding<string, TextFormat, Feed> OnFeed(this TextFormat format, string url) =>
        format.On(new Feed(url));

      public static Report Report(this BindingBuilder<string> b) => new();

      public static Answer Answer(this BindingBuilder<string> b) => new();

      public static Ledger Ledger(this BindingBuilder<string> b) => new();
    }

    public static class Anchors
    {
      public static ItemAnchor<string, SingleEnvironment> Remote(string label) =>
        Item.Of<string>(label).Bind(b => b.Text().OnFeed("https://example.com/" + label));
    }
    """;

  private const string CatalogSource = """
    using Flowthru.Data.Catalog;
    using static Shop.Deployment;

    namespace Shop;

    public sealed class Catalog : CatalogAbstract
    {
      public IItem<string> Notes => Declare(Item.Of<string>("Notes").Bind(b => b.Text().AtPath("n.txt")));

      public IItem<string> Remote =>
        Declare(Item.Of<string>("Remote").Bind(b => b.Text().OnFeed("https://example.com/r")));

      public IItem<string> Monthly => Declare(Item.Of<string>("Monthly").Bind(b => b.Report().AtPath("m.report")));

      public IItem<string> Reply => Declare(Item.Of<string>("Reply").Bind(b => b.Answer()));

      public IItem<string> Books => Declare(Item.Of<string>("Books").Bind(b => b.Ledger()));

      public IItem<string> Scratch => Declare(Item.Of<string>("Scratch"));

      public IItem<string> Helped => Declare(Anchors.Remote("Helped"));
    }

    public sealed class Deployed : CatalogAbstract<Deployment>
    {
      public IItem<string> Split =>
        Declare(
          Item.Of<string>("Split")
            .Bind((env, b) => env switch
            {
              Development => b.Text().AtPath("s.txt"),
              _ => b.Answer(),
            })
        );

      public IItem<string> Everywhere =>
        Declare(
          Item.Of<string>("Everywhere")
            .Bind((env, b) => env switch
            {
              Development => b.Text().AtPath("e.txt"),
              _ => b.Ledger(),
            })
        );
    }
    """;

  private static string Consumer(string step) =>
    $$"""
      using Flowthru.Flow;

      namespace Writer;

      public static class Flows
      {
        public static FlowBuilder Build(FlowBuilder b, Shop.Catalog catalog, Shop.Deployed deployed) =>
          {{step}};
      }
      """;

  private static string Step(string output) =>
    $"b.AddStep<string, string>(\"step\", s => s, inputs: catalog.Notes, outputs: {output})";

  private static DiagnosticAnalyzer[] Analyzers => [new UnwritableItemOutputAnalyzer()];

  private static async Task<ImmutableArray<Diagnostic>> SameProject(string step)
  {
    var compilation = AnalyzerTestHarness.CreateCompilation(
      new[] { BindingsSource, CatalogSource, Consumer(step) },
      new[] { typeof(CatalogAbstract).Assembly }
    );
    return Relevant(
      await compilation.WithAnalyzers(ImmutableArray.Create(Analyzers)).GetAllDiagnosticsAsync()
    );
  }

  private static async Task<ImmutableArray<Diagnostic>> OtherProject(string step)
  {
    var catalog = AnalyzerTestHarness
      .RunGenerator(
        new DeclaredCapabilitiesGenerator(),
        new[] { BindingsSource, CatalogSource },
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
      .Where(d => d.Id == "FT1425" || d.Severity == DiagnosticSeverity.Error)
      .ToImmutableArray();

  private static string Render(IEnumerable<Diagnostic> diagnostics) =>
    string.Join("\n", diagnostics.Select(d => d.ToString()));

  [TestCase("catalog.Remote", "its medium half, Feed, can only be read")]
  [TestCase("catalog.Monthly", "its format half, Report, can only be read")]
  [TestCase("catalog.Reply", "its store, Answer, can only be read")]
  [TestCase("catalog.Helped", "its medium half, Feed, can only be read")]
  [TestCase("deployed.Split", "its store, Answer, can only be read, in the arm 'b.Answer()'")]
  public async Task WritingAnItemWhoseBindingOnlyReads_IsFt1425(string output, string reason)
  {
    var diagnostics = await SameProject(Step(output));

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1425" }), Render(diagnostics));
    Assert.That(diagnostics[0].GetMessage(), Does.Contain(reason));
    Assert.That(
      diagnostics[0].Location.SourceTree!.GetText().ToString(diagnostics[0].Location.SourceSpan),
      Is.EqualTo(output)
    );
  }

  [TestCase("catalog.Notes")]
  [TestCase("catalog.Books")]
  [TestCase("catalog.Scratch")]
  [TestCase("deployed.Everywhere")]
  public async Task WritingAWritableItem_IsFine(string output) =>
    Assert.That(await SameProject(Step(output)), Is.Empty);

  [Test]
  public async Task ReadingAnItemWhoseBindingOnlyReads_IsFine() =>
    Assert.That(
      await SameProject(
        "b.AddStep<string, string>(\"step\", s => s, inputs: catalog.Remote, outputs: catalog.Notes)"
      ),
      Is.Empty
    );

  [Test]
  public async Task AcrossProjects_WritingAnItemWhoseBindingOnlyReads_IsFt1425()
  {
    var diagnostics = await OtherProject(Step("catalog.Reply"));

    Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "FT1425" }), Render(diagnostics));
    Assert.That(diagnostics[0].GetMessage(), Does.Contain("its store, Answer, can only be read"));
  }

  [Test]
  public async Task AcrossProjects_WritingAWritableItem_IsFine() =>
    Assert.That(await OtherProject(Step("catalog.Books")), Is.Empty);

  [Test]
  public void TheGenerator_RecordsWhyABindingOnlyReads()
  {
    var generated = AnalyzerTestHarness
      .RunGenerator(
        new DeclaredCapabilitiesGenerator(),
        new[] { BindingsSource, CatalogSource },
        typeof(CatalogAbstract).Assembly
      )
      .GeneratedSources.Single()
      .Source;

    Assert.That(
      generated,
      Does.Contain("\"Remote\", Unwritable = \"its medium half, Feed, can only be read\"")
        .And.Contain("\"Helped\", Unwritable = \"its medium half, Feed, can only be read\"")
        .And.Contain("\"Notes\")]")
        .And.Contain("\"Books\")]")
    );
  }
}
