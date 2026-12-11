using Flowthru.Data.Catalog;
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
/// An EF Core item whose <c>WithQuery</c> filters the table reads a subset,
/// so it's read-only: a save would replace the whole table, rows the filter
/// hides included. Writing it fails hermetic pre-flight, and the adapter
/// refuses the save as a value when validation is off. A query that only
/// orders the rows, or loads navigations, still reads every row and stays
/// writable. Every read path (existence, count, probes, fingerprint) sees
/// the same rows <c>Load</c> does.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreWithQueryTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  [SetUp]
  public async Task SetUp()
  {
    (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();
    await using var db = await _factory.CreateDbContextAsync();
    db.Items.AddRange(Entity(1, 0.5), Entity(2, 2.0), Entity(3, 3.0));
    await db.SaveChangesAsync();
  }

  [TearDown]
  public void TearDown()
  {
    if (File.Exists(_dbPath))
    {
      try
      {
        File.Delete(_dbPath);
      }
      catch
      { /* best effort */
      }
    }
  }

  private static TestEntity Entity(int id, double value) =>
    new()
    {
      Id = id,
      Name = $"row{id}",
      Value = value,
    };

  private static IQueryable<TestEntity> HighOnly(IQueryable<TestEntity> q) =>
    q.Where(e => e.Value > 1.0);

  private static IQueryable<TestEntity> NoneMatch(IQueryable<TestEntity> q) =>
    q.Where(e => e.Value > 100.0);

  private async Task<int[]> StoredIds()
  {
    await using var db = await _factory.CreateDbContextAsync();
    return await db.Items.OrderBy(e => e.Id).Select(e => e.Id).ToArrayAsync();
  }

  private static T Value<T>(EffResult<T> result) => ((EffResult<T>.Success)result).Value;

  private static string FailureMessage<T>(EffResult<T> result) =>
    ((EffResult<T>.Failure)result).Error.Message;

  // ── The binding says so, with no I/O ──────────────────────────────────

  [Test]
  public void AFilteringQuery_MakesEveryEFCoreBindingReadOnly()
  {
    var table = Item.Of<IEnumerable<TestEntity>>("A")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithQuery(HighOnly))
      .Binding!;
    var query = Item.Of<IEnumerable<TestEntity>>("B")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery().WithQuery(q => q.Take(1)))
      .Binding!;
    var entity = Item.Of<TestSingletonEntity>("C")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity().WithQuery(q => q.Where(e => e.Id == 1)))
      .Binding!;

    foreach (
      var reason in new[] { table.Traits, query.Traits, entity.Traits }.Select(t =>
        t.ReadOnlyReason
      )
    )
      Assert.That(reason, Does.Contain("WithQuery"));
  }

  [Test]
  public void IgnoringTheGlobalQueryFilters_MakesTheBindingReadOnly()
  {
    var ignoring = Item.Of<IEnumerable<TestEntity>>("A")
      .Bind(b =>
        b.Using<TestDbContext>()
          .EFCoreTable()
          .WithQuery(q => q.OrderBy(e => e.Id).IgnoreQueryFilters())
      )
      .Binding!;

    Assert.That(ignoring.Traits.ReadOnlyReason, Does.Contain("WithQuery"));
  }

  [Test]
  public void AQueryThatOnlyOrdersOrIncludes_LeavesTheBindingWritable()
  {
    var plain = Item.Of<IEnumerable<TestEntity>>("A")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;
    var ordered = Item.Of<IEnumerable<TestEntity>>("B")
      .Bind(b =>
        b.Using<TestDbContext>()
          .EFCoreTable()
          .WithQuery(q => q.OrderBy(e => e.Value).ThenByDescending(e => e.Id).AsNoTracking())
      )
      .Binding!;

    Assert.That(plain.Traits.ReadOnlyReason, Is.Null);
    Assert.That(ordered.Traits.ReadOnlyReason, Is.Null);
  }

  // ── Pre-flight: writing a filtered item is an error ───────────────────

  public sealed class FilteredCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestEntity>> All =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("All").Bind(b => b.Using<TestDbContext>().EFCoreTable())
      );

    public IItem<IEnumerable<TestEntity>> High =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("High")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithQuery(HighOnly))
      );

    public IItem<IEnumerable<TestEntity>> Ordered =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Ordered")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithQuery(q => q.OrderBy(e => e.Id)))
      );
  }

  private async Task<FlowResult> RunCopy(
    Func<FilteredCatalog, (IItem<IEnumerable<TestEntity>>, IItem<IEnumerable<TestEntity>>)> pick,
    ValidationDepth depth
  )
  {
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<FilteredCatalog>();
      b.RegisterFlow<FilteredCatalog>(
        "main",
        c =>
        {
          var (from, to) = pick(c);
          return FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>>(
                "rewrite",
                rows => rows.Select(r => r with { Name = "rewritten" }).ToList(),
                from,
                to
              )
          );
        }
      );
    });
    await using var sp = services.BuildServiceProvider();
    return await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = depth });
  }

  [Test]
  public async Task WritingAFilteredItem_FailsHermeticPreFlight_AndLeavesTheTable()
  {
    var result = await RunCopy(c => (c.High, c.High), ValidationDepth.Hermetic);

    var error = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => ((RuntimeError.PreFlightFailed)f.Error).Cause)
      .OfType<PreFlightError.ReadOnlyItemWritten>()
      .Single();
    Assert.That(error.ItemId, Is.EqualTo("High"));
    Assert.That(error.StepLabel, Is.EqualTo("rewrite"));
    Assert.That(error.Message, Does.Contain("WithQuery"));
    Assert.That(await StoredIds(), Is.EqualTo(new[] { 1, 2, 3 }));
  }

  [Test]
  public async Task WritingAFilteredItem_WithValidationOff_FailsAsAValue_AndDeletesNothing()
  {
    var result = await RunCopy(c => (c.High, c.High), ValidationDepth.None);

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(await StoredIds(), Is.EqualTo(new[] { 1, 2, 3 }));
  }

  [Test]
  public async Task WritingAnOrderedItem_StillReplacesTheTable()
  {
    var result = await RunCopy(c => (c.All, c.Ordered), ValidationDepth.Hermetic);

    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
    await using var db = await _factory.CreateDbContextAsync();
    Assert.That(
      await db.Items.Select(e => e.Name).Distinct().ToArrayAsync(),
      Is.EqualTo(new[] { "rewritten" })
    );
  }

  // ── ItemFactory items carry the same traits ───────────────────────────

  [Test]
  public void ItemFactoryItems_WithAFilteringQuery_AreReadOnlyBindings()
  {
    var items = new IItem[]
    {
      ItemFactory.Enumerable.EFCore<TestEntity, TestDbContext>(
        "A",
        _factory,
        queryCustomizer: HighOnly
      ),
      ItemFactory.Enumerable.EFCore<TestEntity, TestDbContext>(
        "B",
        _factory.CreateDbContext,
        queryCustomizer: HighOnly
      ),
      ItemFactory.Enumerable.EFCoreQuery<TestEntity, TestDbContext>(
        "C",
        _factory,
        queryCustomizer: HighOnly
      ),
      ItemFactory.Singleton.EFCore<TestSingletonEntity, TestDbContext>(
        "D",
        _factory,
        queryCustomizer: q => q.Where(e => e.Id == 1)
      ),
    };

    foreach (var item in items)
      Assert.That(TraitsOf(item).ReadOnlyReason, Does.Contain("WithQuery"), item.Label);
  }

  [Test]
  public void ItemFactoryItems_WithoutAFilter_StayWritable()
  {
    var ordered = ItemFactory.Enumerable.EFCore<TestEntity, TestDbContext>(
      "A",
      _factory,
      queryCustomizer: q => q.OrderBy(e => e.Id)
    );
    var plain = ItemFactory.Enumerable.EFCore<TestEntity, TestDbContext>("B", _factory);

    Assert.That(TraitsOf(ordered), Is.EqualTo(BindingTraits.Default));
    Assert.That(TraitsOf(plain), Is.EqualTo(BindingTraits.Default));
  }

  private static BindingTraits TraitsOf(IItem item) =>
    item switch
    {
      Item<IEnumerable<TestEntity>> rows => rows.BindingTraits,
      Item<TestSingletonEntity> single => single.BindingTraits,
      _ => throw new ArgumentException($"Unexpected item type {item.GetType()}", nameof(item)),
    };

  public sealed class HandBuiltCatalog(IDbContextFactory<TestDbContext> factory) : CatalogAbstract
  {
    public IItem<IEnumerable<TestEntity>> High { get; } =
      ItemFactory.Enumerable.EFCore<TestEntity, TestDbContext>(
        "High",
        factory,
        queryCustomizer: HighOnly
      );
  }

  [Test]
  public async Task WritingAFilteredItemFactoryItem_FailsHermeticPreFlight()
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new HandBuiltCatalog(_factory));
      b.RegisterFlow<HandBuiltCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>>(
                "rewrite",
                rows => rows.ToList(),
                c.High,
                c.High
              )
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
    Assert.That((error.ItemId, error.StepLabel), Is.EqualTo(("High", "rewrite")));
    Assert.That(await StoredIds(), Is.EqualTo(new[] { 1, 2, 3 }));
  }

  // ── Runtime backstop on each adapter ──────────────────────────────────

  [Test]
  public async Task TableAdapter_RefusesSaveAndStage_WhenTheQueryFilters()
  {
    var adapter = new EFCoreStorageAdapter<TestEntity>(
      _factory.CreateDbContext,
      queryCustomizer: HighOnly
    );

    var save = await adapter.Save([Entity(9, 9.0)]).Run();
    var stage = await adapter.Stage([Entity(9, 9.0)]).Run();

    Assert.That(adapter.Traits.CanWrite, Is.False);
    Assert.That(FailureMessage(save), Does.Contain("WithQuery").And.Contain("read-only"));
    Assert.That(stage, Is.InstanceOf<EffResult<IStagedWrite<IEnumerable<TestEntity>>>.Failure>());
    Assert.That(await StoredIds(), Is.EqualTo(new[] { 1, 2, 3 }));
  }

  [Test]
  public async Task QueryAdapter_RefusesSave_EvenAFusedOne_WhenTheQueryFilters()
  {
    var adapter = new EFCoreQueryStorageAdapter<TestEntity>(
      _factory.CreateDbContext,
      queryCustomizer: HighOnly
    );
    var handle = Value(await adapter.Load().Run());

    var save = await adapter.Save(handle).Run();

    Assert.That(adapter.Traits.CanWrite, Is.False);
    Assert.That(FailureMessage(save), Does.Contain("WithQuery"));
    Assert.That(await StoredIds(), Is.EqualTo(new[] { 1, 2, 3 }));
  }

  [Test]
  public async Task EntityAdapter_RefusesSave_WhenTheQueryFilters()
  {
    await using (var db = await _factory.CreateDbContextAsync())
    {
      db.Singleton.AddRange(
        new TestSingletonEntity { Id = 1, Description = "current" },
        new TestSingletonEntity { Id = 2, Description = "old" }
      );
      await db.SaveChangesAsync();
    }
    var adapter = new EFCoreSingleStorageAdapter<TestSingletonEntity>(
      _factory.CreateDbContext,
      queryCustomizer: q => q.Where(e => e.Id == 1)
    );

    var save = await adapter.Save(new TestSingletonEntity { Id = 3, Description = "new" }).Run();

    Assert.That(FailureMessage(save), Does.Contain("WithQuery"));
    await using var check = await _factory.CreateDbContextAsync();
    Assert.That(await check.Singleton.CountAsync(), Is.EqualTo(2));
  }

  // ── Every read path sees what Load sees ───────────────────────────────

  [Test]
  public async Task TableAdapter_CountsAndProbesTheFilteredRows()
  {
    IStorageAdapter<IEnumerable<TestEntity>> adapter = new EFCoreStorageAdapter<TestEntity>(
      _factory.CreateDbContext,
      queryCustomizer: HighOnly
    );

    Assert.That(Value(await ((IHasEfficientCount)adapter).GetCountAsync().Run()), Is.EqualTo(2));
    Assert.That(Value(await adapter.Exists().Run()), Is.True);
  }

  [Test]
  public async Task AnEmptyFilteredView_ReportsThatItDoesNotExist_AndFailsTheEmptyProbe()
  {
    var table = new EFCoreStorageAdapter<TestEntity>(
      _factory.CreateDbContext,
      queryCustomizer: NoneMatch
    );
    var query = new EFCoreQueryStorageAdapter<TestEntity>(
      _factory.CreateDbContext,
      queryCustomizer: NoneMatch
    );

    Assert.That(Value(await table.Exists().Run()), Is.False);
    Assert.That(Value(await query.Exists().Run()), Is.False);
    Assert.That(Value(await ((IHasEfficientCount)table).GetCountAsync().Run()), Is.EqualTo(0));
    foreach (
      var probe in new[] { await table.ProbeSample(10).Run(), await query.ProbeAllRows().Run() }
    )
    {
      var result = Value(probe);
      Assert.That(result.IsValid, Is.False);
      Assert.That(
        result.Errors.Select(e => e.ErrorType),
        Does.Contain(ValidationErrorType.EmptyDataset)
      );
    }
  }

  [Test]
  public async Task EntityAdapter_ExistsAndProbesThroughTheQuery()
  {
    await using (var db = await _factory.CreateDbContextAsync())
    {
      db.Singleton.AddRange(
        new TestSingletonEntity { Id = 1, Description = "current" },
        new TestSingletonEntity { Id = 2, Description = "old" }
      );
      await db.SaveChangesAsync();
    }
    var adapter = new EFCoreSingleStorageAdapter<TestSingletonEntity>(
      _factory.CreateDbContext,
      queryCustomizer: q => q.Where(e => e.Id == 1)
    );

    Assert.That(Value(await adapter.Exists().Run()), Is.True);
    Assert.That(Value(await adapter.ProbeSample(1).Run()).IsValid, Is.True);
    Assert.That(Value(await adapter.Load().Run()).Description, Is.EqualTo("current"));
  }

  [Test]
  public async Task TheFingerprint_IgnoresRowsTheFilterHides()
  {
    await using (var db = await _factory.CreateDbContextAsync())
    {
      db.TimestampedItems.AddRange(
        new TimestampedEntity
        {
          Id = 1,
          Name = "shown",
          UpdatedAt = new DateTime(2026, 1, 1),
        }
      );
      await db.SaveChangesAsync();
    }
    var adapter = new EFCoreStorageAdapter<TimestampedEntity>(
      _factory.CreateDbContext,
      queryCustomizer: q => q.Where(e => e.Name == "shown")
    ).WithFingerprintColumn(e => e.UpdatedAt);
    var before = Value(await adapter.Fingerprint().Run());

    await using (var db = await _factory.CreateDbContextAsync())
    {
      db.TimestampedItems.Add(
        new TimestampedEntity
        {
          Id = 2,
          Name = "hidden",
          UpdatedAt = new DateTime(2026, 6, 1),
        }
      );
      await db.SaveChangesAsync();
    }

    Assert.That(Value(await adapter.Fingerprint().Run()), Is.EqualTo(before));
  }
}
