using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Extensions.EFCore.Tests.Laws;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// Verifies the <see cref="EFCoreStorageAdapter{T}.WithFingerprintColumn"/>
/// opt-in. Adapters without a fingerprint column remain
/// uncacheable; adapters with one expose
/// <see cref="ISupportsFingerprint"/> and produce a stable digest
/// derived from <c>SELECT COUNT(*), MAX(&lt;column&gt;) FROM &lt;table&gt;</c>.
/// A catalog item opts in on its binding, <c>EFCoreTable().WithFingerprintColumn(…)</c>.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreStorageAdapterFingerprintTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  [SetUp]
  public void SetUp()
  {
    (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();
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

  private EFCoreStorageAdapter<TimestampedEntity> BareAdapter() =>
    new(() => _factory.CreateDbContext());

  // ── Opt-in shape ──────────────────────────────────────────────────────

  [Test]
  public void BareAdapter_DoesNotImplement_ISupportsFingerprint()
  {
    var adapter = BareAdapter();
    Assert.That(
      adapter,
      Is.Not.InstanceOf<ISupportsFingerprint>(),
      "EF Core adapters without WithFingerprintColumn(...) remain uncacheable — "
        + "the cache plan must not silently observe a fingerprint on tables the "
        + "catalog author didn't opt in."
    );
  }

  [Test]
  public void WithFingerprintColumn_ReturnsFingerprintingAdapter()
  {
    var fp = BareAdapter().WithFingerprintColumn(e => e.UpdatedAt);
    Assert.That(
      fp,
      Is.InstanceOf<ISupportsFingerprint>(),
      "The configurator returns an adapter that opts into ISupportsFingerprint."
    );
    Assert.That(fp.FingerprintColumnName, Is.EqualTo(nameof(TimestampedEntity.UpdatedAt)));
  }

  [Test]
  public void WithFingerprintColumn_RejectsNonPropertyExpression()
  {
    Assert.That(
      () => BareAdapter().WithFingerprintColumn(e => DateTime.UtcNow),
      Throws.InstanceOf<ArgumentException>(),
      "Computed/non-property selectors fail fast — the framework reflects the column name."
    );
  }

  // ── Fingerprint behaviour ─────────────────────────────────────────────

  [Test]
  public async Task Fingerprint_EmptyTable_ReturnsStableValue()
  {
    var fp = BareAdapter().WithFingerprintColumn(e => e.UpdatedAt);
    var first = await fp.Fingerprint().Run();
    var second = await fp.Fingerprint().Run();
    Assert.That(first, Is.InstanceOf<EffResult<string>.Success>());
    Assert.That(
      ((EffResult<string>.Success)second).Value,
      Is.EqualTo(((EffResult<string>.Success)first).Value),
      "Empty table fingerprint must be stable across calls."
    );
  }

  [Test]
  public async Task Fingerprint_ChangesWhenRowAdded()
  {
    var adapter = BareAdapter();
    var fp = adapter.WithFingerprintColumn(e => e.UpdatedAt);
    var before = ((EffResult<string>.Success)await fp.Fingerprint().Run()).Value;

    await adapter
      .Save(
        new[]
        {
          new TimestampedEntity
          {
            Id = 1,
            Name = "a",
            UpdatedAt = DateTime.UtcNow,
          },
        }
      )
      .Run();
    var after = ((EffResult<string>.Success)await fp.Fingerprint().Run()).Value;

    Assert.That(
      after,
      Is.Not.EqualTo(before),
      "Adding a row must change the fingerprint (COUNT increases)."
    );
  }

  [Test]
  public async Task Fingerprint_ChangesWhenMaxUpdatedAtAdvances()
  {
    var adapter = BareAdapter();
    var fp = adapter.WithFingerprintColumn(e => e.UpdatedAt);

    var t0 = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    await adapter
      .Save(
        new[]
        {
          new TimestampedEntity
          {
            Id = 1,
            Name = "a",
            UpdatedAt = t0,
          },
        }
      )
      .Run();
    var before = ((EffResult<string>.Success)await fp.Fingerprint().Run()).Value;

    // Replace the row with a newer UpdatedAt — count stays at 1, but MAX advances.
    await adapter
      .Save(
        new[]
        {
          new TimestampedEntity
          {
            Id = 1,
            Name = "a",
            UpdatedAt = t0.AddDays(1),
          },
        }
      )
      .Run();
    var after = ((EffResult<string>.Success)await fp.Fingerprint().Run()).Value;

    Assert.That(
      after,
      Is.Not.EqualTo(before),
      "Bumping MAX(UpdatedAt) must change the fingerprint even when COUNT is constant."
    );
  }

  [Test]
  public async Task Fingerprint_StableAcrossRepeatCalls_NoMutationBetween()
  {
    var adapter = BareAdapter();
    var fp = adapter.WithFingerprintColumn(e => e.UpdatedAt);
    await adapter
      .Save(
        new[]
        {
          new TimestampedEntity
          {
            Id = 1,
            Name = "x",
            UpdatedAt = DateTime.UtcNow,
          },
          new TimestampedEntity
          {
            Id = 2,
            Name = "y",
            UpdatedAt = DateTime.UtcNow,
          },
        }
      )
      .Run();

    var first = ((EffResult<string>.Success)await fp.Fingerprint().Run()).Value;
    var second = ((EffResult<string>.Success)await fp.Fingerprint().Run()).Value;
    var third = ((EffResult<string>.Success)await fp.Fingerprint().Run()).Value;

    Assert.That(second, Is.EqualTo(first));
    Assert.That(third, Is.EqualTo(first));
  }

  // ── Declared items ──────────────────────────────────────────────────

  private static ItemAnchor<IEnumerable<TimestampedEntity>, SingleEnvironment> Stamped() =>
    Item.Of<IEnumerable<TimestampedEntity>>("ts");

  private IItem<IEnumerable<TimestampedEntity>> Declared(
    Func<
      EFCoreTableBinding<TimestampedEntity, TestDbContext>,
      EFCoreTableBinding<TimestampedEntity, TestDbContext>
    >? configure = null
  ) => BoundEFCoreItem.Table<TimestampedEntity, TestDbContext>("ts", _factory, configure);

  [Test]
  public async Task AnItemDeclaredWithAFingerprintColumn_IsFingerprinted_AndTracksTheColumn()
  {
    var item = Declared(t => t.WithFingerprintColumn(e => e.UpdatedAt));
    var before = await Fingerprint(item);

    await item.Save([Timestamped.Row(1, "a", 5)]).Run();
    var afterSave = await Fingerprint(item);
    await item.Save([Timestamped.Row(1, "a", 9)]).Run();
    var afterLaterRow = await Fingerprint(item);

    Assert.That(afterSave, Is.Not.EqualTo(before), "a new row changes the fingerprint");
    Assert.That(afterLaterRow, Is.Not.EqualTo(afterSave), "a later timestamp changes it");
  }

  [Test]
  public void AnItemDeclaredWithoutAFingerprintColumn_IsNotFingerprinted()
  {
    Assert.That(
      Declared().TryGetFingerprint(),
      Is.Null,
      "Without WithFingerprintColumn(...), the EF Core item is uncacheable; "
        + "TryGetFingerprint must return null so the cache plan downgrades dependents."
    );
  }

  [Test]
  public void TheBinding_ReportsItsFingerprintColumn_OnlyWhenDeclared()
  {
    var stamped = Stamped()
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithFingerprintColumn(e => e.UpdatedAt))
      .Binding!;
    var plain = Stamped().Bind(b => b.Using<TestDbContext>().EFCoreTable()).Binding!;

    Assert.That(
      stamped.Values[EFCoreTableBinding<TimestampedEntity, TestDbContext>.FingerprintColumnKey],
      Is.EqualTo(nameof(TimestampedEntity.UpdatedAt))
    );
    Assert.That(
      plain.Values.ContainsKey(
        EFCoreTableBinding<TimestampedEntity, TestDbContext>.FingerprintColumnKey
      ),
      Is.False
    );
  }

  [Test]
  public async Task TheNullableOverload_FingerprintsTheSameColumn()
  {
    var item = Declared(t => t.WithFingerprintColumn(e => (DateTime?)e.UpdatedAt));
    await item.Save([Timestamped.Row(1, "a", 5)]).Run();

    Assert.That(await Fingerprint(item), Is.Not.Null);
    Assert.That(
      Stamped()
        .Bind(b =>
          b.Using<TestDbContext>().EFCoreTable().WithFingerprintColumn(e => (DateTime?)e.UpdatedAt)
        )
        .Binding!.Values[EFCoreTableBinding<TimestampedEntity, TestDbContext>.FingerprintColumnKey],
      Is.EqualTo(nameof(TimestampedEntity.UpdatedAt))
    );
  }

  [Test]
  public void AFingerprintSelectorThatIsNotAProperty_IsRefusedWhenDeclared()
  {
    Assert.That(
      () =>
        Stamped()
          .Bind(b =>
            b.Using<TestDbContext>().EFCoreTable().WithFingerprintColumn(_ => DateTime.UtcNow)
          ),
      Throws.ArgumentException.With.Message.Contains("simple property selector")
    );
  }

  // ── Query and entity items ──────────────────────────────────────────

  [Test]
  public async Task AQueryItemDeclaredWithAFingerprintColumn_IsFingerprinted_AndTracksTheColumn()
  {
    var item = BoundEFCoreItem.Query<TimestampedEntity, TestDbContext>(
      "ts",
      _factory,
      q => q.WithFingerprintColumn(e => e.UpdatedAt)
    );
    var before = await Fingerprint(item);

    await item.Save([Timestamped.Row(1, "a", 5)]).Run();
    var afterSave = await Fingerprint(item);
    await item.Save([Timestamped.Row(1, "a", 9)]).Run();

    Assert.That(afterSave, Is.Not.EqualTo(before), "a new row changes the fingerprint");
    Assert.That(await Fingerprint(item), Is.Not.EqualTo(afterSave), "a later timestamp changes it");
  }

  [Test]
  public async Task AFilteredQueryItemsFingerprint_IgnoresRowsTheFilterHides()
  {
    var all = Declared();
    var named = BoundEFCoreItem.Query<TimestampedEntity, TestDbContext>(
      "named-a",
      _factory,
      q =>
        q.WithQuery(rows => rows.Where(r => r.Name == "a")).WithFingerprintColumn(e => e.UpdatedAt)
    );
    await all.Save([Timestamped.Row(1, "a", 5)]).Run();
    var before = await Fingerprint(named);

    await all.Save([Timestamped.Row(1, "a", 5), Timestamped.Row(2, "b", 30)]).Run();

    Assert.That(
      await Fingerprint(named),
      Is.EqualTo(before),
      "a row the filter hides neither counts nor moves the latest value"
    );
  }

  [Test]
  public async Task AnEntityItemDeclaredWithAFingerprintColumn_IsFingerprinted_AndTracksTheColumn()
  {
    var item = BoundEFCoreItem.Entity<TimestampedEntity, TestDbContext>(
      "stamp",
      _factory,
      e => e.WithFingerprintColumn(x => x.UpdatedAt)
    );
    var before = await Fingerprint(item);

    await item.Save(Timestamped.Row(1, "a", 5)).Run();
    var afterSave = await Fingerprint(item);
    await item.Save(Timestamped.Row(1, "a", 9)).Run();

    Assert.That(afterSave, Is.Not.EqualTo(before));
    Assert.That(await Fingerprint(item), Is.Not.EqualTo(afterSave));
  }

  [Test]
  public void QueryAndEntityItemsDeclaredWithoutAFingerprintColumn_AreNotFingerprinted()
  {
    Assert.That(
      BoundEFCoreItem.Query<TimestampedEntity, TestDbContext>("ts", _factory).TryGetFingerprint(),
      Is.Null
    );
    Assert.That(
      BoundEFCoreItem
        .Entity<TimestampedEntity, TestDbContext>("stamp", _factory)
        .TryGetFingerprint(),
      Is.Null
    );
  }

  [Test]
  public void EveryEFCoreBinding_ReportsItsFingerprintColumn()
  {
    const string key = EFCoreTableBinding<TimestampedEntity, TestDbContext>.FingerprintColumnKey;
    var query = Stamped()
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery().WithFingerprintColumn(e => e.UpdatedAt))
      .Binding!;
    var entity = Item.Of<TimestampedEntity>("stamp")
      .Bind(b =>
        b.Using<TestDbContext>().EFCoreEntity().WithFingerprintColumn(e => (DateTime?)e.UpdatedAt)
      )
      .Binding!;

    Assert.That(query.Values[key], Is.EqualTo(nameof(TimestampedEntity.UpdatedAt)));
    Assert.That(entity.Values[key], Is.EqualTo(nameof(TimestampedEntity.UpdatedAt)));
  }

  [Test]
  public async Task AFingerprintedQueryItem_KeepsTheAdaptersOtherFacets()
  {
    var item = BoundEFCoreItem.Query<TimestampedEntity, TestDbContext>(
      "ts",
      _factory,
      q => q.WithFingerprintColumn(e => e.UpdatedAt)
    );
    await item.Save([Timestamped.Row(1, "a", 5), Timestamped.Row(2, "b", 6)]).Run();

    var loaded = ((EffResult<IEnumerable<TimestampedEntity>>.Success)await item.Load().Run()).Value;

    Assert.That(loaded, Is.InstanceOf<DbQuery<TimestampedEntity>>(), "still a deferred query");
    Assert.That(item.HasEfficientCount(), Is.True, "still counts without loading");
  }

  private static async Task<string> Fingerprint(IItem item)
  {
    var probe = item.TryGetFingerprint();
    Assert.That(probe, Is.Not.Null, "the item should be fingerprinted");
    var result = await probe!.Run();
    return ((EffResult<string>.Success)result).Value;
  }
}
