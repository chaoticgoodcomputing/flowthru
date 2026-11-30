using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// ADR 0012: EF Core bindings contribute resource checks on their context's
/// database, and report column-type drift on a write target as a warning.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreChecksTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  [SetUp]
  public void SetUp() => (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void TearDown()
  {
    try
    {
      File.Delete(_dbPath);
    }
    catch (IOException) { }
  }

  public sealed class Catalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .CheckExists()
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().AllowEmpty())
      );

    public IItem<TestSingletonEntity> Singleton =>
      Declare(
        Item.Of<TestSingletonEntity>("Singleton").Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      );
  }

  [Test]
  public void Bindings_ContributeTheDatabaseResourceChecks()
  {
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
      .Binding!;

    Assert.That(
      binding.ResourceChecks.Select(c => c.Label),
      Is.EqualTo(
        new[]
        {
          EFCoreChecks.DatabaseShouldBeReachable,
          EFCoreChecks.EveryEntityShouldHaveAUsableKey,
        }
      )
    );
    Assert.That(
      binding.ResourceChecks.Select(c => c.Resource).Distinct(),
      Is.EqualTo(binding.ServiceDependencies)
    );
  }

  [Test]
  public void Bindings_ReportWriteTargetColumnTypeDriftAsAWarning()
  {
    var binding = Item.Of<TestSingletonEntity>("Singleton")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      .Binding!;

    Assert.That(
      binding.StructuralChecks.WriteTargetWarnings,
      Is.EqualTo(new[] { EFCoreChecks.WriteTargetColumnTypesShouldMatchTheModel })
    );
  }

  [Test]
  public void Bindings_ReportReadColumnTypeDriftAsAWarning()
  {
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;

    Assert.That(
      binding.StructuralChecks.ReadWarnings,
      Is.EqualTo(new[] { EFCoreChecks.ColumnTypesShouldMatchTheModel })
    );
  }

  [Test]
  public async Task PreFlight_RunsTheResourceChecksOnce_ForEveryItemOfTheContext()
  {
    await using var sp = Host(_factory);

    var report = await PreFlight(sp);

    Assert.That(report.Outcome.IsValid, Is.True);
    var resource = report.Resources.Single();
    Assert.That(
      resource.Results.Select(r => r.Label),
      Has.Exactly(1).EqualTo(EFCoreChecks.DatabaseShouldBeReachable)
    );
    Assert.That(resource.Results.All(r => r.Passed), Is.True);
    Assert.That(resource.AffectedItems, Is.EquivalentTo(new[] { "Items", "Singleton" }));
  }

  [Test]
  public async Task PreFlight_UnreachableDatabase_FailsTheResourceCheck_AndSkipsTheItems()
  {
    var options = new DbContextOptionsBuilder<TestDbContext>()
      .UseSqlite(
        $"Data Source={Path.Combine(_dbPath + ".missing", "nested", "x.db")};Mode=ReadOnly"
      )
      .Options;
    await using var sp = Host(new UnreachableFactory(options));

    var report = await PreFlight(sp);

    var invalid = (Validated<PreFlightError, FlowUnit>.Invalid)report.Outcome;
    Assert.That(
      invalid.Errors.OfType<PreFlightError.CheckFailed>().Select(e => e.CheckLabel),
      Does.Contain(EFCoreChecks.DatabaseShouldBeReachable)
    );
    var items = report.Items.Single(i => i.ItemLabel == "Items");
    Assert.That(items[BuiltinChecks.ShouldExist].Skipped, Is.True);
  }

  private static ServiceProvider Host(IDbContextFactory<TestDbContext> factory)
  {
    var services = new ServiceCollection();
    services.AddSingleton(factory);
    services.AddFlowthru(b => b.RegisterCatalog<Catalog>());
    return services.BuildServiceProvider();
  }

  private static async Task<PreFlightReport> PreFlight(ServiceProvider sp)
  {
    var catalog = sp.GetRequiredService<Catalog>();
    var flow = FlowBuilder.CreateFlow(
      "efcore-checks",
      b =>
        b.AddStep<IEnumerable<TestEntity>, TestSingletonEntity>(
          "first",
          rows => new TestSingletonEntity { Id = 1, Description = "first" },
          catalog.Items,
          catalog.Singleton
        )
    );
    var result = await PreFlightPipeline
      .RunWithReport(flow, inspectionLevel: InspectionLevel.Shallow, services: sp)
      .Run();
    return ((EffResult<PreFlightReport>.Success)result).Value;
  }

  private sealed class UnreachableFactory(DbContextOptions<TestDbContext> options)
    : IDbContextFactory<TestDbContext>
  {
    public TestDbContext CreateDbContext() => new(options);
  }
}
