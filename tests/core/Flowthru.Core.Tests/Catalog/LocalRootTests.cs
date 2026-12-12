using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Local bindings name their root (<c>.OnLocal(root).At(path)</c>), the host
/// binds each root (<c>BindRoot</c>) or configuration sets it
/// (<c>Flowthru:Roots:&lt;Name&gt;</c>), and a root nothing binds fails
/// pre-flight naming the items on it. <c>AtPath</c> keeps only absolute paths.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class LocalRootTests
{
  private static readonly ExecutionOptions Hermetic =
    new() { ValidationDepth = ValidationDepth.Hermetic };

  public static class Roots
  {
    public static readonly LocalRoot Raw = LocalRoot.Named("Raw");
    public static readonly LocalRoot Reports = LocalRoot.Named("Reports");
  }

  public sealed class RootedCatalog : CatalogAbstract
  {
    public IItem<string> Companies =>
      Declare(
        Item.Of<string>("Companies").Bind(b => b.Text().OnLocal(Roots.Raw).At("companies.txt"))
      );

    public IItem<string> Shuttles =>
      Declare(
        Item.Of<string>("Shuttles").Bind(b => b.Text().OnLocal(Roots.Raw).At("shuttles.txt"))
      );

    public IItem<string> Report =>
      Declare(
        Item.Of<string>("Report").Bind(b => b.Text().OnLocal(Roots.Reports).At("report.txt"))
      );

    public IItem<string> Staged =>
      Declare(
        Item.Of<string>("Staged")
          .Staged()
          .Bind(b => b.Text().OnLocal(Roots.Reports).At("out/staged.txt"))
      );
  }

  private string _raw = null!;
  private string _reports = null!;

  [SetUp]
  public void SetUp()
  {
    var root = Path.Combine(Path.GetTempPath(), "flowthru-roots-" + Guid.NewGuid().ToString("N"));
    _raw = Path.Combine(root, "raw");
    _reports = Path.Combine(root, "reports");
    Directory.CreateDirectory(_raw);
    Directory.CreateDirectory(_reports);
  }

  [TearDown]
  public void TearDown()
  {
    var root = Path.GetDirectoryName(_raw)!;
    if (Directory.Exists(root))
      Directory.Delete(root, recursive: true);
  }

  private static async Task<string> Write(IItem<string> item, string value)
  {
    var saved = await item.Save(value).Run();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => saved.ToString());
    return value;
  }

  [Test]
  public async Task TwoRoots_ResolveIndependently()
  {
    var catalog = new RootedCatalog().WithBindingContext(
      new BindingContext().WithRoot(Roots.Raw, _raw).WithRoot(Roots.Reports, _reports)
    );

    await Write(catalog.Companies, "acme");
    await Write(catalog.Report, "done");

    Assert.That(File.ReadAllText(Path.Combine(_raw, "companies.txt")), Is.EqualTo("acme"));
    Assert.That(File.ReadAllText(Path.Combine(_reports, "report.txt")), Is.EqualTo("done"));
    Assert.That(File.Exists(Path.Combine(_reports, "companies.txt")), Is.False);
  }

  [Test]
  public async Task ConfigurationSetsARootsDirectory_OverridingBindRoot()
  {
    var moved = Path.Combine(_reports, "moved");
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?> { ["Flowthru:Roots:Raw"] = moved })
      .Build();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(configuration);
      b.BindRoot(Roots.Raw, _raw);
      b.BindRoot(Roots.Reports, _reports);
      b.RegisterCatalog<RootedCatalog>();
    });
    await using var sp = services.BuildServiceProvider();

    await Write(sp.GetRequiredService<RootedCatalog>().Companies, "acme");

    Assert.That(File.ReadAllText(Path.Combine(moved, "companies.txt")), Is.EqualTo("acme"));
    Assert.That(File.Exists(Path.Combine(_raw, "companies.txt")), Is.False);
  }

  [Test]
  public async Task AnItemsRootAndPath_AreConfigurable_ThePathStayingUnderTheRoot()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
          ["Flowthru:Catalog:Companies:Root"] = "Reports",
          ["Flowthru:Catalog:Companies:Path"] = "elsewhere/companies.txt",
        }
      )
      .Build();
    var catalog = new RootedCatalog().WithBindingContext(
      new BindingContext(configuration).WithRoot(Roots.Raw, _raw).WithRoot(Roots.Reports, _reports)
    );

    await Write(catalog.Companies, "acme");

    Assert.That(
      File.ReadAllText(Path.Combine(_reports, "elsewhere", "companies.txt")),
      Is.EqualTo("acme")
    );
  }

  [Test]
  public async Task AStagingItem_FollowsItsItemsRoot()
  {
    var catalog = new RootedCatalog().WithBindingContext(
      new BindingContext().WithRoot(Roots.Reports, _reports)
    );

    await Write(catalog.Staged.Staging(), "draft");

    Assert.That(
      File.ReadAllText(Path.Combine(_reports, "out", LocalMedium.StagingDirectory, "staged.txt")),
      Is.EqualTo("draft")
    );
  }

  private async Task<FlowResult> RunCompaniesToReport(Action<IFlowthruBuilder> configure)
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      configure(b);
      b.RegisterCatalog<RootedCatalog>();
      b.RegisterFlow<RootedCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
            {
              p.AddStep<string, string>("copy", x => x, c.Companies, c.Report);
              p.AddStep<string, string>("copy2", x => x, c.Shuttles, c.Staged);
            }
          )
      );
    });
    await using var sp = services.BuildServiceProvider();
    return await sp.GetRequiredService<IFlowthruService>().RunAsync("main", Hermetic);
  }

  private static IReadOnlyList<PreFlightError> Causes(FlowResult result)
  {
    Assert.That(result.IsSuccess, Is.False);
    return result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .ToList();
  }

  [Test]
  public async Task AnUnboundRoot_FailsPreFlightOnce_NamingTheRootAndEveryItemOnIt()
  {
    var result = await RunCompaniesToReport(b => b.BindRoot(Roots.Reports, _reports));

    var unbound = Causes(result).OfType<PreFlightError.RootUnbound>().Single();
    Assert.That(unbound.Root, Is.EqualTo("Raw"));
    Assert.That(unbound.ItemIds, Is.EquivalentTo(new[] { "Companies", "Shuttles" }));
    Assert.That(unbound.Message, Does.Contain("Flowthru:Roots:Raw").And.Contain("BindRoot"));
    Assert.That(
      Flowthru.Diagnostics.PreFlightErrorClassifier.Classify(unbound).DiagnosticCode,
      Is.EqualTo("FT3019")
    );
  }

  [Test]
  public async Task EveryRootBound_PassesPreFlight()
  {
    File.WriteAllText(Path.Combine(_raw, "companies.txt"), "acme");
    File.WriteAllText(Path.Combine(_raw, "shuttles.txt"), "falcon");

    var result = await RunCompaniesToReport(b =>
      b.BindRoot(Roots.Raw, _raw).BindRoot(Roots.Reports, _reports)
    );

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    Assert.That(File.ReadAllText(Path.Combine(_reports, "report.txt")), Is.EqualTo("acme"));
  }

  [Test]
  public async Task AConfiguredRootNothingUses_FailsPreFlight_SuggestingTheClosestRoot()
  {
    File.WriteAllText(Path.Combine(_raw, "companies.txt"), "acme");
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?> { ["Flowthru:Roots:Rw"] = _raw })
      .Build();

    var result = await RunCompaniesToReport(b =>
      b.UseConfiguration(configuration).BindRoot(Roots.Raw, _raw).BindRoot(Roots.Reports, _reports)
    );

    var stray = Causes(result).OfType<PreFlightError.RootOverrideReachesNothing>().Single();
    Assert.That(stray.Key, Is.EqualTo("Flowthru:Roots:Rw"));
    Assert.That(stray.Suggestion, Is.EqualTo("Raw"));
    Assert.That(stray.RootsInUse, Is.EquivalentTo(new[] { "Raw", "Reports" }));
    Assert.That(stray.Message, Does.Contain("Did you mean 'Raw'?"));
    Assert.That(
      Flowthru.Diagnostics.PreFlightErrorClassifier.Classify(stray).DiagnosticCode,
      Is.EqualTo("FT3018")
    );
  }

  [Test]
  public async Task AMistypedRoot_ForARootNothingBinds_NamesBoth()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?> { ["Flowthru:Roots:Rw"] = _raw })
      .Build();

    var result = await RunCompaniesToReport(b =>
      b.UseConfiguration(configuration).BindRoot(Roots.Reports, _reports)
    );

    var causes = Causes(result).ToList();
    Assert.That(causes.OfType<PreFlightError.RootUnbound>().Single().Root, Is.EqualTo("Raw"));
    Assert.That(
      causes.OfType<PreFlightError.RootOverrideReachesNothing>().Single().Suggestion,
      Is.EqualTo("Raw")
    );
  }

  [Test]
  public async Task AConfiguredRootTheHostBinds_PassesPreFlight_ThoughNoItemIsOnIt()
  {
    File.WriteAllText(Path.Combine(_raw, "companies.txt"), "acme");
    File.WriteAllText(Path.Combine(_raw, "shuttles.txt"), "falcon");
    var spare = LocalRoot.Named("Spare");
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?> { ["Flowthru:Roots:spare"] = _raw })
      .Build();

    var result = await RunCompaniesToReport(b =>
      b.UseConfiguration(configuration)
        .BindRoot(Roots.Raw, _raw)
        .BindRoot(Roots.Reports, _reports)
        .BindRoot(spare, _reports)
    );

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
  }

  [Test]
  public async Task AConfiguredRelativeRoot_FailsPreFlight_NamingTheKey()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(new Dictionary<string, string?> { ["Flowthru:Roots:Raw"] = "data" })
      .Build();

    var result = await RunCompaniesToReport(b =>
      b.UseConfiguration(configuration).BindRoot(Roots.Raw, _raw).BindRoot(Roots.Reports, _reports)
    );

    var failed = Causes(result).OfType<PreFlightError.BindingFailed>().First();
    Assert.That(failed.Message, Does.Contain("Flowthru:Roots:Raw").And.Contain("relative"));
  }

  public sealed class AtPathCatalog(string path) : CatalogAbstract
  {
    public IItem<string> File => Declare(Item.Of<string>("File").Bind(b => b.Text().AtPath(path)));
  }

  [Test]
  public void ARelativeAtPathTheCompilerCantSee_FailsWhenTheItemBinds()
  {
    var relative = string.Concat("data", "/file.txt");
    var catalog = new AtPathCatalog(relative);

    var error = Assert.Catch<InvalidOperationException>(() => _ = catalog.File);
    Assert.That(error!.Message, Does.Contain("relative").And.Contain(".OnLocal(root)"));
  }

  [Test]
  public void ARelativePathOverride_OnAnAtPathItem_FailsWhenTheItemBinds()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:File:Path"] = "relative.txt" }
      )
      .Build();
    var catalog = new AtPathCatalog(Path.Combine(_raw, "file.txt")).WithBindingContext(
      new BindingContext(configuration)
    );

    var error = Assert.Catch<InvalidOperationException>(() => _ = catalog.File);
    Assert.That(error!.Message, Does.Contain("relative.txt"));
  }

  [Test]
  public void AnAbsolutePathOverride_OnARootedItem_FailsWhenTheItemBinds()
  {
    var configuration = new ConfigurationBuilder()
      .AddInMemoryCollection(
        new Dictionary<string, string?> { ["Flowthru:Catalog:Companies:Path"] = "/srv/x.txt" }
      )
      .Build();
    var catalog = new RootedCatalog().WithBindingContext(
      new BindingContext(configuration).WithRoot(Roots.Raw, _raw)
    );

    var error = Assert.Catch<InvalidOperationException>(() => _ = catalog.Companies);
    Assert.That(error!.Message, Does.Contain("/srv/x.txt").And.Contain("Raw"));
  }

  [Test]
  public async Task AnAbsoluteAtPath_IsUsedAsWritten()
  {
    var file = Path.Combine(_raw, "file.txt");

    await Write(new AtPathCatalog(file).File, "x");

    Assert.That(File.ReadAllText(file), Is.EqualTo("x"));
  }

  [Test]
  public void BindRoot_TwiceToAnotherDirectory_Throws_AndToTheSameDirectoryIsANoOp()
  {
    var services = new ServiceCollection();

    Assert.DoesNotThrow(
      () => services.AddFlowthru(b => b.BindRoot(Roots.Raw, _raw).BindRoot(Roots.Raw, _raw + "/"))
    );
    var error = Assert.Throws<InvalidOperationException>(
      () =>
        new ServiceCollection().AddFlowthru(b =>
          b.BindRoot(Roots.Raw, _raw).BindRoot(LocalRoot.Named("raw"), _reports)
        )
    );
    Assert.That(error!.Message, Does.Contain(_raw).And.Contain(_reports));
  }

  [Test]
  public void BindRoot_RejectsABlankOrRelativeDirectory()
  {
    Assert.Throws<ArgumentException>(
      () => new ServiceCollection().AddFlowthru(b => b.BindRoot(Roots.Raw, " "))
    );
    Assert.Throws<ArgumentException>(
      () => new ServiceCollection().AddFlowthru(b => b.BindRoot(Roots.Raw, "Data"))
    );
  }

  [TestCase("")]
  [TestCase("a:b")]
  [TestCase("flowthru.state")]
  [TestCase(" Data")]
  public void Named_RejectsANameThatIsntOneConfigurationSegment(string name) =>
    Assert.Throws<ArgumentException>(() => LocalRoot.Named(name));

  [Test]
  public void Roots_AreEqualByName_IgnoringCase()
  {
    Assert.That(LocalRoot.Named("data"), Is.EqualTo(LocalRoot.Data));
    Assert.That(LocalRoot.Named("data").GetHashCode(), Is.EqualTo(LocalRoot.Data.GetHashCode()));
  }

  [Test]
  public void At_RejectsAnAbsolutePath() =>
    Assert.Throws<ArgumentException>(
      () => BindingBuilder<string>.Instance.Text().OnLocal(Roots.Raw).At("/srv/a.txt")
    );

  [Test]
  public void ARootedBinding_ListsItsRootAndPath_AsConfigurableValues()
  {
    var binding = BindingBuilder<string>.Instance.Text().OnLocal(Roots.Raw).At("a/b.txt");

    Assert.That(binding.Values["Root"], Is.EqualTo("Raw"));
    Assert.That(binding.Values["Path"], Is.EqualTo("a/b.txt"));
  }

  [Test]
  public void ADirectoryBinding_OnARoot_ResolvesUnderIt()
  {
    var binding = BindingBuilder<DirectoryOf<string>>
      .Instance.Directory(f => f.Text())
      .OnLocal(Roots.Raw)
      .At("pages");

    Assert.That(binding.Values["Root"], Is.EqualTo("Raw"));
    Assert.That(
      () => binding.CreateAdapter(BindingContext.Empty),
      Throws.InstanceOf<InvalidOperationException>().With.Message.Contains("Raw")
    );
    Assert.That(binding.CreateAdapter(new BindingContext().WithRoot(Roots.Raw, _raw)), Is.Not.Null);
  }
}
