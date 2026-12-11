using System.Runtime.CompilerServices;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Flowthru.Tests.Kits.Hosting;

/// <summary>
/// Laws every <see cref="IFlowthruBuilder"/> and the
/// <see cref="IFlowRegistration"/> it returns must satisfy: what a host or
/// an extension's <c>UseX()</c> registers through the builder shows up in
/// the built host, and every configuring call returns the builder so calls
/// chain.
/// </summary>
/// <remarks>
/// Core implements the builder (<c>AddFlowthru</c> hands it to the configure
/// callback). Extensions only call it, but they depend on these promises,
/// so a replacement builder keeps them. A subclass builds a host from a
/// builder callback (<see cref="FlowthruHostKit.CreateHost"/>).
/// </remarks>
[LawsFor(typeof(IFlowthruBuilder))]
[LawsFor(typeof(IFlowRegistration))]
public abstract class IFlowthruBuilderLaws : FlowthruHostKit
{
  /// <summary>A service added to <see cref="IFlowthruBuilder.Services"/> resolves from the host.</summary>
  [Test]
  public void ServicesIsTheHostsCollectionLaw()
  {
    var marker = new Marker();

    var host = Host(b => b.Services.AddSingleton(marker));

    Assert.That(host.GetRequiredService<Marker>(), Is.SameAs(marker));
  }

  /// <summary>A registered catalog resolves from the host, built once.</summary>
  [Test]
  public void ARegisteredCatalogResolvesOnceLaw()
  {
    var built = 0;

    var host = Host(b =>
      b.RegisterCatalog(_ =>
      {
        built++;
        return new KitCatalog(Scratch);
      })
    );

    Assert.That(
      host.GetRequiredService<KitCatalog>(),
      Is.SameAs(host.GetRequiredService<KitCatalog>())
    );
    Assert.That(built, Is.EqualTo(1));
  }

  /// <summary>Every configuring call returns the builder it was called on.</summary>
  [Test]
  public void ConfiguringCallsReturnTheBuilderLaw()
  {
    var returned = new List<(string Call, bool Same)>();

    Host(b =>
    {
      void Same(string call, IFlowthruBuilder result) =>
        returned.Add((call, ReferenceEquals(b, result)));
      Same("RegisterCatalog", b.RegisterCatalog(_ => new KitCatalog(Scratch)));
      Same("UseConfiguration", b.UseConfiguration(new ConfigurationBuilder().Build()));
      Same("UseCacheStorage", b.UseCacheStorage(_ => TestItems.Memory<CacheManifest>("kit-cache")));
      Same("RegisterValidationHook(id)", b.RegisterValidationHook("kit-hook", Passes));
      Same(
        "RegisterValidationHook(registration)",
        b.RegisterValidationHook(new PassingRegistrationHook())
      );
      Same("RegisterValidationHook(flow)", b.RegisterValidationHook(new FlowHook(fail: false)));
      Same(
        "AddFlowServiceInspector",
        b.AddFlowServiceInspector<Marker>((_, _) => Task.FromResult(Inspect.Pass()))
      );
      Same("ConfigureMetadata", b.ConfigureMetadata(_ => { }));
      Same("ConfigureExecution", b.ConfigureExecution(_ => { }));
    });

    Assert.That(returned.Where(r => !r.Same).Select(r => r.Call), Is.Empty);
  }

  /// <summary>
  /// <see cref="IFlowthruBuilder.RegisterFlow(string, Func{BuiltFlow})"/>
  /// returns a registration under the label it was given; describing it
  /// returns the same registration, and a null description is refused.
  /// </summary>
  [Test]
  public void ARegistrationCarriesItsLabelLaw()
  {
    IFlowRegistration? registration = null;
    IFlowRegistration? described = null;

    Host(b =>
    {
      registration = b.RegisterFlow("main", () => AddOne("main", Stored("in", 1), Empty("out")));
      described = registration.WithDescription("adds one");
      Assert.Throws<ArgumentNullException>(() => registration.WithDescription(null!));
    });

    Assert.That(registration!.Label, Is.EqualTo("main"));
    Assert.That(described, Is.SameAs(registration));
  }

  /// <summary>
  /// A flow registered with up to five dependencies is listed by the service
  /// and, when run, its factory gets the instances the host resolves.
  /// </summary>
  [Test]
  public async Task RegisteredFlowsReachTheServiceWithTheirDependenciesLaw()
  {
    var (d1, d2, d3, d4, d5) = (new Dep1(), new Dep2(), new Dep3(), new Dep4(), new Dep5());
    var seen = new List<object>();
    BuiltFlow Flow(string label, params object[] deps)
    {
      seen.AddRange(deps);
      return AddOne(label, Stored($"{label}-in", 1), Empty($"{label}-out"));
    }

    var host = Host(b =>
    {
      b.RegisterCatalog(_ => d1);
      b.RegisterCatalog(_ => d2);
      b.RegisterCatalog(_ => d3);
      b.RegisterCatalog(_ => d4);
      b.RegisterCatalog(_ => d5);
      b.RegisterFlow("f0", () => Flow("f0"));
      b.RegisterFlow<Dep1>("f1", a => Flow("f1", a));
      b.RegisterFlow<Dep1, Dep2>("f2", (a, c) => Flow("f2", a, c));
      b.RegisterFlow<Dep1, Dep2, Dep3>("f3", (a, c, e) => Flow("f3", a, c, e));
      b.RegisterFlow<Dep1, Dep2, Dep3, Dep4>("f4", (a, c, e, f) => Flow("f4", a, c, e, f));
      b.RegisterFlow<Dep1, Dep2, Dep3, Dep4, Dep5>(
        "f5",
        (a, c, e, f, g) => Flow("f5", a, c, e, f, g)
      );
    });
    var service = ServiceOf(host);

    Assert.That(
      service.RegisteredFlowLabels,
      Is.EqualTo(new[] { "f0", "f1", "f2", "f3", "f4", "f5" })
    );
    var result = await service.RunAsync();
    Assert.That(result.IsSuccess, Is.True, () => $"{result.FirstFailure}");
    Assert.That(seen.Distinct(), Is.EquivalentTo(new object[] { d1, d2, d3, d4, d5 }));
  }

  /// <summary><see cref="IFlowthruBuilder.UseConfiguration"/> makes the host's configuration that one.</summary>
  [Test]
  public void UseConfigurationRegistersItLaw()
  {
    var configuration = new ConfigurationBuilder().Build();

    var host = Host(b => b.UseConfiguration(configuration));

    Assert.That(host.GetRequiredService<IConfiguration>(), Is.SameAs(configuration));
  }

  /// <summary>
  /// <c>UseCacheStorage(sp =&gt; item)</c> replaces the host's cache manifest
  /// item, through the builder's <see cref="IFlowthruBuilder.Services"/>.
  /// </summary>
  [Test]
  public void UseCacheStorageReplacesTheManifestItemLaw()
  {
    var item = TestItems.Memory<CacheManifest>("kit-cache");

    var host = Host(b => b.UseCacheStorage(_ => item));

    Assert.That(host.GetRequiredService<IItem<CacheManifest>>(), Is.SameAs(item));
  }

  /// <summary><see cref="IFlowthruBuilder.ConfigureExecution"/> sets the defaults a run starts from.</summary>
  [Test]
  public void ConfigureExecutionSetsTheRunDefaultsLaw()
  {
    var host = Host(b => b.ConfigureExecution(d => d.Parallelism = 3));

    Assert.That(
      host.GetRequiredService<IOptions<ExecutionDefaults>>().Value.Parallelism,
      Is.EqualTo(3)
    );
  }

  /// <summary>Each kind of validation hook the builder registers runs before a flow does.</summary>
  [Test]
  public async Task RegisteredValidationHooksRunLaw()
  {
    foreach (
      var register in new Action<IFlowthruBuilder>[]
      {
        b => b.RegisterValidationHook("by-id", Fails("by-id")),
        b => b.RegisterValidationHook(new FailingRegistrationHook()),
        b => b.RegisterValidationHook(new FlowHook(fail: true)),
      }
    )
    {
      var runs = new StrongBox<int>();
      var service = Service(b =>
      {
        b.RegisterFlow("main", () => AddOne("main", Stored("in", 1), Empty("out"), runs));
        register(b);
      });

      var result = await service.RunAsync("main");

      Assert.That(result.PreFlightFailed, Is.True);
      Assert.That(runs.Value, Is.Zero);
    }
  }

  /// <summary>Metadata providers added through <see cref="IFlowthruBuilder.ConfigureMetadata"/> emit on a run.</summary>
  [Test]
  public async Task ConfiguredMetadataProvidersEmitLaw()
  {
    var provider = new CountingProvider();
    var service = Service(b =>
    {
      b.RegisterFlow("main", () => AddOne("main", Stored("in", 1), Empty("out")));
      b.ConfigureMetadata(m =>
        m.AddProvider((IMetadataProvider)provider).AddProvider((IPostRunMetadataProvider)provider)
      );
    });

    var result = await service.RunAsync("main");

    Assert.That(result.IsSuccess, Is.True, () => $"{result.FirstFailure}");
    Assert.That((provider.PreRun, provider.PostRun), Is.EqualTo((1, 1)));
  }

  /// <summary>A service the laws register through <see cref="IFlowthruBuilder.Services"/>.</summary>
  public sealed class Marker;

  /// <summary>A dependency a flow factory takes.</summary>
  public sealed class Dep1;

  /// <inheritdoc cref="Dep1"/>
  public sealed class Dep2;

  /// <inheritdoc cref="Dep1"/>
  public sealed class Dep3;

  /// <inheritdoc cref="Dep1"/>
  public sealed class Dep4;

  /// <inheritdoc cref="Dep1"/>
  public sealed class Dep5;

  private sealed class PassingRegistrationHook : IRegistrationValidationHook
  {
    public string HookId => "kit-registration";

    public ValidationDepth MinimumDepth => ValidationDepth.Hermetic;

    public FlowIO<Validated<PreFlightError, FlowUnit>> Validate(IServiceProvider services) =>
      Passes(services);
  }

  private sealed class FailingRegistrationHook : IRegistrationValidationHook
  {
    public string HookId => "kit-registration";

    public ValidationDepth MinimumDepth => ValidationDepth.Hermetic;

    public FlowIO<Validated<PreFlightError, FlowUnit>> Validate(IServiceProvider services) =>
      Fails(HookId)(services);
  }

  private sealed class FlowHook(bool fail) : IFlowValidationHook
  {
    public string HookId => "kit-flow";

    public ValidationDepth MinimumDepth => ValidationDepth.Hermetic;

    public FlowIO<Validated<PreFlightError, FlowUnit>> Validate(BuiltFlow flow) =>
      fail ? Fails(HookId)(null!) : Passes(null!);
  }

  private sealed class CountingProvider : IMetadataProvider, IPostRunMetadataProvider
  {
    public int PreRun { get; private set; }

    public int PostRun { get; private set; }

    public string ProviderId => "kit-counting";

    public FlowIO<FlowUnit> Emit(FlowMetadataContext ctx) =>
      FlowIO.Lift(() =>
      {
        PreRun++;
        return FlowUnit.Default;
      });

    public FlowIO<FlowUnit> Emit(FlowRunMetadataContext ctx) =>
      FlowIO.Lift(() =>
      {
        PostRun++;
        return FlowUnit.Default;
      });
  }
}
