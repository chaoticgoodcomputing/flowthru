using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Flowthru.Data.Quality;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// An options record bound in place to a section of the host's
/// configuration, <c>.Bind(b =&gt; b.FromConfiguration().AtSection(…))</c>,
/// so a catalog needs no <see cref="IConfiguration"/> constructor argument.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class ConfigurationBindingTests
{
  public sealed class SplitOptions
  {
    public double TestSize { get; set; }
    public int Seed { get; set; }
  }

  public sealed class OptionsCatalog : CatalogAbstract
  {
    public IItem<SplitOptions> Split =>
      Declare(
        Item.Of<SplitOptions>("Split")
          .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Split"))
      );

    public IItem<int> SeedUsed => Declare(Item.Of<int>("SeedUsed"));
  }

  private static OptionsCatalog Resolve(Dictionary<string, string?> values)
  {
    var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(configuration);
      b.RegisterCatalog<OptionsCatalog>();
    });
    return services.BuildServiceProvider().GetRequiredService<OptionsCatalog>();
  }

  [Test]
  public async Task Load_ReadsTheSectionFromTheHostConfiguration()
  {
    var catalog = Resolve(
      new() { ["Flowthru:Flows:Split:TestSize"] = "0.25", ["Flowthru:Flows:Split:Seed"] = "7" }
    );

    var loaded = await catalog.Split.Load().Run();

    var value = ((EffResult<SplitOptions>.Success)loaded).Value;
    Assert.That(value.TestSize, Is.EqualTo(0.25));
    Assert.That(value.Seed, Is.EqualTo(7));
  }

  [Test]
  public async Task Flow_ReadsTheOptionsRecordAsAStepInput()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Flows:Split:Seed"] = "42" }
      )
      .Build();
    OptionsCatalog? captured = null;
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(configuration);
      b.RegisterCatalog<OptionsCatalog>();
      b.RegisterFlow<OptionsCatalog>(
        "main",
        catalog =>
        {
          captured = catalog;
          return FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<SplitOptions, int>("seed", o => o.Seed, catalog.Split, catalog.SeedUsed)
          );
        }
      );
    });

    await using var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main");

    Assert.That(result.IsSuccess, Is.True);
    var loaded = await captured!.SeedUsed.Load().Run();
    Assert.That(((EffResult<int>.Success)loaded).Value, Is.EqualTo(42));
  }

  [Test]
  public async Task Fingerprint_ChangesWhenASectionValueChanges()
  {
    var before = Resolve(new() { ["Flowthru:Flows:Split:TestSize"] = "0.25" });
    var same = Resolve(new() { ["Flowthru:Flows:Split:TestSize"] = "0.25" });
    var after = Resolve(new() { ["Flowthru:Flows:Split:TestSize"] = "0.5" });

    var a = await before.Split.TryGetFingerprint()!.Run();
    var b = await same.Split.TryGetFingerprint()!.Run();
    var c = await after.Split.TryGetFingerprint()!.Run();

    Assert.That(
      ((EffResult<string>.Success)a).Value,
      Is.EqualTo(((EffResult<string>.Success)b).Value)
    );
    Assert.That(
      ((EffResult<string>.Success)a).Value,
      Is.Not.EqualTo(((EffResult<string>.Success)c).Value)
    );
  }

  [Test]
  public async Task Save_FailsBecauseConfigurationIsReadOnly()
  {
    var catalog = Resolve(new() { ["Flowthru:Flows:Split:TestSize"] = "0.25" });

    var saved = await catalog.Split.Save(new SplitOptions()).Run();

    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
  }

  [Test]
  public async Task AStepThatWritesTheItem_FailsHermeticPreFlight()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Flows:Split:Seed"] = "42" }
      )
      .Build();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(configuration);
      b.RegisterCatalog<OptionsCatalog>();
      b.RegisterFlow<OptionsCatalog>(
        "main",
        catalog =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              // FT1102 flags this at build time; pre-flight catches the flows
              // the analyzer can't see.
#pragma warning disable FT1102
              p.AddStep<int, SplitOptions>(
                "tune",
                seed => new SplitOptions { Seed = seed },
                catalog.SeedUsed,
                catalog.Split
              )
#pragma warning restore FT1102
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.Hermetic });

    var error = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .OfType<PreFlightError.ReadOnlyItemWritten>()
      .Single();
    Assert.That((error.ItemId, error.StepLabel), Is.EqualTo(("Split", "tune")));
    Assert.That(error.Reason, Does.Contain("configuration"));
  }

  [Test]
  public async Task SectionKey_CanBeRepointedThroughConfiguration()
  {
    var catalog = Resolve(
      new()
      {
        ["Flowthru:Catalog:Split:Section"] = "Other:Split",
        ["Other:Split:Seed"] = "99",
        ["Flowthru:Flows:Split:Seed"] = "7",
      }
    );

    var loaded = await catalog.Split.Load().Run();

    Assert.That(((EffResult<SplitOptions>.Success)loaded).Value.Seed, Is.EqualTo(99));
  }

  [Test]
  public void DeclaredItem_ReportsTheConfigurationStorageKind()
  {
    // Configuration items' checks run at Hermetic; the storage
    // kind is how a declared item says it is one.
    var catalog = Resolve(new() { ["Flowthru:Flows:Split:Seed"] = "7" });

    Assert.That(catalog.Split.StorageKind, Is.EqualTo("configuration"));
  }

  [Test]
  public void Description_NamesTheFormatAndSection()
  {
    var binding = Item.Of<SplitOptions>("Split")
      .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Split"))
      .Binding!;

    Assert.That(binding.Format, Is.EqualTo("configuration"));
    Assert.That(binding.Values["Section"], Is.EqualTo("Flowthru:Flows:Split"));
  }

  [Test]
  public void WithoutHostConfiguration_DeclaringTheItemSaysWhatToRegister()
  {
    var catalog = new OptionsCatalog();

    var error = Assert.Catch<InvalidOperationException>(() => _ = catalog.Split);
    Assert.That(error!.Message, Does.Contain("Split").And.Contain("UseConfiguration"));
  }

  [TestCase(ValidationDepth.Hermetic)]
  [TestCase(ValidationDepth.Shallow)]
  [TestCase(ValidationDepth.Deep)]
  public async Task AMissingSection_FailsPreFlight_WithNoCheckDeclared(ValidationDepth depth)
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?> { ["Unrelated:Key"] = "1" })
      .Build();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(configuration);
      b.RegisterCatalog<OptionsCatalog>();
      b.RegisterFlow<OptionsCatalog>(
        "main",
        catalog =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<SplitOptions, int>("seed", o => o.Seed, catalog.Split, catalog.SeedUsed)
          )
      );
    });

    await using var sp = services.BuildServiceProvider();
    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = depth });

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(result.FirstFailure!.Error, Is.InstanceOf<RuntimeError.PreFlightFailed>());
    var report = result.CheckReports.Single(r => r.ItemLabel == "Split");
    Assert.That(report.Failed(BuiltinChecks.ShouldExist), Is.True);
  }

  [Test]
  public async Task AMissingSection_RunsWhenTheItemOptsOut_AndFailsTheLoad()
  {
    var configuration = new ConfigurationBuilder().Build();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(configuration);
      b.RegisterCatalog<OptedOutCatalog>();
    });

    await using var sp = services.BuildServiceProvider();
    var catalog = sp.GetRequiredService<OptedOutCatalog>();

    Assert.That(((IHasBuiltinChecks)catalog.Split).Builtins, Is.Empty);
    var loaded = await catalog.Split.Load().Run();
    Assert.That(loaded, Is.InstanceOf<EffResult<SplitOptions>.Failure>());
  }

  public sealed class OptedOutCatalog : CatalogAbstract
  {
    public IItem<SplitOptions> Split =>
      Declare(
        Item.Of<SplitOptions>("Split")
          .WithoutCheckExists()
          .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Split"))
      );
  }
}
