using Flowthru.Core.SourceGenerators.Algebra;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Data.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Design-time tests for binding capabilities, compiled against the real
/// Flowthru.Core: an anchor's opt-ins (<c>.Streamable()</c>, <c>.Staged()</c>,
/// …) make the compiler check every <c>Bind</c> arm, whichever half of the
/// binding (format or medium) the capability depends on, in any opt-in order.
/// </summary>
[TestFixture]
public class CapabilityBindCompilationTests
{
  private const string Header = """
    using System;
    using System.Collections.Generic;
    using Flowthru.Data.Catalog;
    using Flowthru.Data.Schema;
    using Flowthru.Data.Storage;
    using static Sample.Deployment;

    namespace Sample;

    public abstract record Deployment : IClosedEnvironment
    {
      private Deployment() { }
      public sealed record Development : Deployment;
      public sealed record Production : Deployment;
    }

    public sealed record Order : IStructuredSerializable
    {
      public int Id { get; init; }
    }

    // A store that streams reads and derives a staging item, filling both halves itself.
    public sealed record Warehouse<TRow>
      : StoreBinding<IEnumerable<TRow>, Warehouse<TRow>>,
        IStreamableBinding<TRow>,
        IStagedWriteBinding<IEnumerable<TRow>>,
        IStagingMedium,
        IStageableBinding,
        IPersistentMedium
      where TRow : notnull
    {
      public IBinding<T> DeriveStaging<T>(StagingRequest<T> item) where T : notnull => item.Binding;
      protected override Warehouse<TRow> Self => this;
      public override string Format => "warehouse";
      public override IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
      public override IReadOnlyList<string> AcceptedKeys => [];
      public override Warehouse<TRow> WithValues(IReadOnlyDictionary<string, string> values) => this;
      public override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(BindingContext context) => throw new NotImplementedException();
      public ISupportsStreamingView<TRow> CreateStreamingView(BindingContext context) => throw new NotImplementedException();
      public ISupportsStagedWrite<IEnumerable<TRow>> CreateStagedWrite(BindingContext context) => throw new NotImplementedException();
    }

    // A store with no capabilities: it doesn't even persist.
    public sealed record Ledger<TRow> : StoreBinding<IEnumerable<TRow>, Ledger<TRow>>
      where TRow : notnull
    {
      protected override Ledger<TRow> Self => this;
      public override string Format => "ledger";
      public override IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
      public override IReadOnlyList<string> AcceptedKeys => [];
      public override Ledger<TRow> WithValues(IReadOnlyDictionary<string, string> values) => this;
      public override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(BindingContext context) => throw new NotImplementedException();
    }

    // A plain description that implements only IBinding<T>.
    public sealed record Plain<T>(T Value) : IBinding<T> where T : notnull
    {
      public string Format => "plain";
      public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();
      public IReadOnlyList<string> AcceptedKeys => [];
      public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;
      public IStorageAdapter<T> CreateAdapter(BindingContext context) => throw new NotImplementedException();
      public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];
      public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];
      public Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks => Flowthru.Data.Quality.StructuralChecks<T>.Standard;
      public BindingTraits Traits => BindingTraits.Default;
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

    public static class Feeds
    {
      public static FileBinding<T, TFormat, Feed> OnFeed<T, TFormat>(this FileFormat<T, TFormat> format, string url)
        where T : notnull
        where TFormat : FileFormat<T, TFormat> => format.On(new Feed(url));
    }

    public static class Stores
    {
      public static Warehouse<TRow> Warehouse<TRow>(this BindingBuilder<IEnumerable<TRow>> b) where TRow : notnull => new();
      public static Ledger<TRow> Ledger<TRow>(this BindingBuilder<IEnumerable<TRow>> b) where TRow : notnull => new();
    }

    """;

  private static async Task<List<Diagnostic>> ErrorsAsync(string body)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new ExhaustiveClosedSumSuppressor(),
      Header + body,
      typeof(CatalogAbstract).Assembly
    );
    return diags.Where(d => d.Severity == DiagnosticSeverity.Error && !d.IsSuppressed).ToList();
  }

  private static string Render(IEnumerable<Diagnostic> diags) =>
    string.Join("\n", diags.Select(d => $"{d.Id}: {d.GetMessage()}"));

  private static string EnvCatalog(string items) =>
    $$"""
      public sealed class Catalog : CatalogAbstract<Deployment>
      {
      {{items}}
      }
      """;

  [Test]
  public async Task Fixture_Compiles()
  {
    var errors = await ErrorsAsync(EnvCatalog(""));

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task Streamable_ArmsOfDifferentKinds_Compile()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Streamable()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("orders.json"),
              Production => b.Warehouse(),
            }));
        """
      )
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task Streamable_AnArmThatCantStream_FailsOnThatArm()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Streamable()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("orders.json"),
              Production => b.Ledger(),
            }));
        """
      )
    );

    Assert.That(errors.Select(e => e.Id), Does.Contain("CS0029"), Render(errors));
    Assert.That(
      errors.Where(e => e.Id == "CS0029").Select(e => e.GetMessage()),
      Has.All.Contains("Ledger"),
      Render(errors)
    );
  }

  [Test]
  public async Task Persistent_ArmsThatPersist_Compile()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .ReadOnly()
            .Persistent()
            .Streamable()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("orders.json"),
              Production => b.Warehouse(),
            }));
        """
      )
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task Transient_ArmsWhoseMediumDeletes_Compile()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Transient()
            .Streamable()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("orders.json"),
              Production => b.Json().AtPath("/srv/orders.json"),
            }));
        """
      )
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task Transient_AStoreThatCantDelete_FailsOnThatArm()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Transient()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("orders.json"),
              Production => b.Warehouse(),
            }));
        """
      )
    );

    Assert.That(errors.Select(e => e.Id), Does.Contain("CS0029"), Render(errors));
    Assert.That(
      errors.Where(e => e.Id == "CS0029").Select(e => e.GetMessage()),
      Has.All.Contains("Warehouse"),
      Render(errors)
    );
  }

  [Test]
  public async Task Transient_AMediumThatCantDelete_Fails()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Transient()
            .Bind(b => b.Json().OnFeed("https://example.test/orders.json")));
        """
      )
    );

    Assert.That(
      errors.Select(e => e.Id),
      Does.Contain("CS1662").Or.Contain("CS0029"),
      Render(errors)
    );
  }

  [Test]
  public async Task Persistent_AMemoryArm_FailsOnThatArm()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Persistent()
            .Bind((env, b) => env switch
            {
              Development => b.Memory(),
              Production => b.Json().AtPath("orders.json"),
            }));
        """
      )
    );

    Assert.That(errors.Select(e => e.Id), Does.Contain("CS0029"), Render(errors));
    Assert.That(
      errors.Where(e => e.Id == "CS0029").Select(e => e.GetMessage()),
      Has.All.Contains("MemoryBinding"),
      Render(errors)
    );
  }

  [Test]
  public async Task Persistent_AMediumThatDoesNotPersist_Fails()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Persistent()
            .Bind((env, b) => env switch
            {
              Development => b.Json().OnFeed("https://example.test/orders.json"),
              Production => b.Ledger(),
            }));
        """
      )
    );

    Assert.That(
      errors.Where(e => e.Id == "CS0029").Select(e => e.GetMessage()),
      Has.Some.Contains("Feed").And.Some.Contains("Ledger"),
      Render(errors)
    );
  }

  [Test]
  public async Task OptIns_InEitherOrder_Compile()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> A => Declare(Item.Of<IEnumerable<Order>>("A")
            .Streamable().Staged()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("a.json"),
              Production => b.Warehouse(),
            }));

          public IItem<IEnumerable<Order>> B => Declare(Item.Of<IEnumerable<Order>>("B")
            .Staged().Streamable()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("b.json"),
              Production => b.Warehouse(),
            }));
        """
      )
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task OptIns_ChecksBeforeAndAfter_Compile()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .CheckEach(o => o.Id > 0, label: "ids should be positive")
            .Streamable()
            .CheckExists()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("orders.json"),
              Production => b.Warehouse(),
            })
            .Check(rows => rows != null, label: "rows should be present"));
        """
      )
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task Staged_AMediumThatCantDeriveAStagingItem_FailsOnThatArm()
  {
    // A local file derives its staging item; a read-only feed doesn't.
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Staged()
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("orders.json"),
              Production => b.Json().OnFeed("https://example.org/orders.json"),
            }));
        """
      )
    );

    Assert.That(errors.Select(e => e.Id), Does.Contain("CS0029"), Render(errors));
  }

  [Test]
  public async Task ExplicitStaging_AcceptsAnyBinding()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Staged(b => b.Json().AtPath("staging/orders.json"))
            .Bind((env, b) => env switch
            {
              Development => b.Json().AtPath("orders.json"),
              Production => b.Ledger(),
            }));
        """
      )
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task ByteAddressable_LocalFile_Compiles()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract
      {
        public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
          .ByteAddressable()
          .Bind(b => b.Json().AtPath("orders.json")));
      }
      """
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task ByteAddressable_AStoreThatIsnt_DoesNotCompile()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract
      {
        public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
          .ByteAddressable()
          .Bind(b => b.Warehouse()));
      }
      """
    );

    Assert.That(
      errors.Select(e => e.Id),
      Does.Contain("CS0029").Or.Contain("CS1662"),
      Render(errors)
    );
  }

  [Test]
  public async Task AFormatWithNoLocation_IsNotABinding()
  {
    var errors = await ErrorsAsync(
      """
      public sealed class Catalog : CatalogAbstract
      {
        public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
          .Bind(b => b.Json()));
      }
      """
    );

    Assert.That(errors, Is.Not.Empty, Render(errors));
  }

  [Test]
  public async Task NoOptIns_AnyBindingCompiles()
  {
    var errors = await ErrorsAsync(
      EnvCatalog(
        """
          public IItem<int> Seed => Declare(Item.Of<int>("Seed")
            .Bind((env, b) => env switch
            {
              Development => new Plain<int>(1),
              Production => b.Memory(),
            }));

          public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
            .Bind((env, b) => env switch
            {
              Development => b.Json().OnFeed("https://example.org/orders.json"),
              Production => b.Ledger(),
            }));
        """
      )
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task ConfigurationOverride_KeepsTheMediumType()
  {
    var errors = await ErrorsAsync(
      """
      public static class Use
      {
        public static FileBinding<IEnumerable<Order>, JsonArrayFormat<Order>, LocalMedium> Repoint(
          FileBinding<IEnumerable<Order>, JsonArrayFormat<Order>, LocalMedium> binding) =>
          binding.WithValues(new Dictionary<string, string> { ["Path"] = "b.json" });
      }
      """
    );

    Assert.That(errors, Is.Empty, Render(errors));
  }

  [Test]
  public async Task CatalogAnalyzers_StillSeeChecksDeclaredAfterAnOptIn()
  {
    const string body = """
      public sealed class Catalog : CatalogAbstract
      {
        public IItem<IEnumerable<Order>> Orders => Declare(Item.Of<IEnumerable<Order>>("Orders")
          .Streamable()
          .Check(rows => rows != null, "rows should be present")
          .Bind(b => b.Json().AtPath("orders.json")));
      }
      """;

    var ft1401 = await AnalyzerTestHarness.RunAsync(
      new RowItemValueCheckAnalyzer(),
      Header + body,
      typeof(CatalogAbstract).Assembly
    );
    var ft1405 = await AnalyzerTestHarness.RunAsync(
      new CheckLabelNamedAnalyzer(),
      Header + body,
      typeof(CatalogAbstract).Assembly
    );

    Assert.That(ft1401.Select(d => d.Id), Does.Contain("FT1401"), Render(ft1401));
    Assert.That(ft1405.Select(d => d.Id), Does.Contain("FT1405"), Render(ft1405));
  }
}
