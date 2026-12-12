using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// An EF Core table can be <c>.Transient()</c>: after a run that succeeds,
/// Core deletes its rows; the table itself stays. A run that fails keeps
/// them for inspection.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreTransientTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-efcore-transient-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    SqliteConnection.ClearAllPools();
    File.Delete(_dbPath);
    Directory.Delete(_dir, recursive: true);
  }

  public sealed class TransientCatalog : CatalogAbstract
  {
    internal static string Dir { get; set; } = "";

    public IItem<IEnumerable<TestEntity>> Incoming =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Incoming")
          .Bind(b => b.Json().AtPath(Path.Combine(Dir, "incoming.json")))
      );

    public IItem<IEnumerable<TestEntity>> Middle =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Middle")
          .Transient()
          .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      );

    public IItem<IEnumerable<TestEntity>> Final =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Final")
          .CheckEach(condition: r => r.Value >= 0, label: "value should not be negative")
          .Bind(b => b.Json().AtPath(Path.Combine(Dir, "final.json")))
      );
  }

  private async Task<FlowResult> RunAsync(params TestEntity[] incoming)
  {
    await File.WriteAllTextAsync(
      Path.Combine(_dir, "incoming.json"),
      JsonSerializer.Serialize(incoming)
    );
    TransientCatalog.Dir = _dir;
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<TransientCatalog>();
      b.RegisterFlow<TransientCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep("first", (IEnumerable<TestEntity> r) => r, c.Incoming, c.Middle)
                .AddStep("second", (IEnumerable<TestEntity> r) => r, c.Middle, c.Final)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();
    return await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.Hermetic });
  }

  private async Task<int> MiddleRowsAsync()
  {
    await using var db = _factory.CreateDbContext();
    return await db.Items.CountAsync();
  }

  private static TestEntity Row(int id, double value) =>
    new()
    {
      Id = id,
      Name = $"row {id}",
      Value = value,
    };

  [Test]
  public async Task ATransientTable_IsEmptiedAfterARunThatSucceeds()
  {
    var result = await RunAsync(Row(1, 1), Row(2, 2));

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(File.Exists(Path.Combine(_dir, "final.json")), Is.True);
    Assert.That(await MiddleRowsAsync(), Is.Zero);
  }

  [Test]
  public async Task ATransientTable_IsKeptAfterARunThatFails()
  {
    var result = await RunAsync(Row(1, 1), Row(2, -2));

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(await MiddleRowsAsync(), Is.EqualTo(2));
  }
}
