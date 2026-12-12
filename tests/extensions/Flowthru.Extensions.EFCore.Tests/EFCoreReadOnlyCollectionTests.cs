using System.Collections.Immutable;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Prelude;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// The read-only collection shapes FT1005 steers item schemas to, stored
/// through the EF Core adapters. Each shape either round-trips or is
/// rejected when the adapter is built; none may load back with data
/// missing.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreReadOnlyCollectionTests
{
  // ── Shapes ──────────────────────────────────────────────────────────

  public record ListOfPrimitives
  {
    public int Id { get; init; }
    public IReadOnlyList<int> Tags { get; init; } = [];
  }

  public record ImmutableArrayOfPrimitives
  {
    public int Id { get; init; }
    public ImmutableArray<int> Tags { get; init; } = [];
  }

  public record DictionaryOfPrimitives
  {
    public int Id { get; init; }
    public IReadOnlyDictionary<string, int> Counts { get; init; } = new Dictionary<string, int>();
  }

  /// <summary>A nested record with a key, so EF Core maps it to its own table by convention.</summary>
  public record KeyedChild
  {
    public int Id { get; init; }
    public string Label { get; init; } = "";
  }

  public record ListOfKeyedRecords
  {
    public int Id { get; init; }
    public IReadOnlyList<KeyedChild> Children { get; init; } = [];
  }

  public record Child
  {
    public string Label { get; init; } = "";
    public int Score { get; init; }
  }

  /// <summary>An owned collection with no initializer, so EF Core creates the list on load.</summary>
  public record OwnedChildren
  {
    public int Id { get; init; }
    public required IReadOnlyList<Child> Children { get; init; }
  }

  /// <summary>An owned collection whose <c>[]</c> initializer is fixed-size, which EF Core can't add to on load.</summary>
  public record OwnedChildrenWithInitializer
  {
    public int Id { get; init; }
    public IReadOnlyList<Child> Children { get; init; } = [];
  }

  public record OwnedChildWithImmutableArray
  {
    public int Id { get; init; }
    public required IReadOnlyList<ChildWithImmutableArray> Children { get; init; }
  }

  public record ChildWithImmutableArray
  {
    public string Label { get; init; } = "";
    public ImmutableArray<int> Scores { get; init; } = [];
  }

  private sealed class ShapeContext<T>(string path, Action<ModelBuilder> configure) : DbContext
    where T : class
  {
    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
      options.UseSqlite($"Data Source={path}");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
      modelBuilder.Entity<T>().HasKey("Id");
      configure(modelBuilder);
    }
  }

  private readonly List<string> _paths = [];

  [TearDown]
  public void TearDown()
  {
    foreach (var path in _paths)
    {
      try
      {
        File.Delete(path);
      }
      catch
      { /* best effort */
      }
    }
  }

  private Func<DbContext> Factory<T>(Action<ModelBuilder>? configure = null)
    where T : class
  {
    var path = Path.Combine(Path.GetTempPath(), $"flowthru-efcore-shape-{Guid.NewGuid():N}.db");
    _paths.Add(path);
    DbContext Create() => new ShapeContext<T>(path, configure ?? (_ => { }));
    try
    {
      using var context = Create();
      context.Database.EnsureCreated();
    }
    catch
    {
      // A model EF Core can't build fails here too; the adapter reports it.
    }
    return Create;
  }

  private static async Task<List<T>> RoundTrip<T>(Func<DbContext> factory, params T[] rows)
    where T : class
  {
    var adapter = new EFCoreStorageAdapter<T>(factory);
    var save = await adapter.Save(rows).Run();
    Assert.That(save, Is.InstanceOf<EffResult<FlowUnit>.Success>(), save.ToString());
    var load = await adapter.Load().Run();
    Assert.That(load, Is.InstanceOf<EffResult<IEnumerable<T>>.Success>(), load.ToString());
    return ((EffResult<IEnumerable<T>>.Success)load).Value.ToList();
  }

  // ── Nested records: the silent-drop case ────────────────────────────

  [Test]
  public void ListOfKeyedRecords_MappedAsRelatedTable_IsRejectedAtConstruction()
  {
    var factory = Factory<ListOfKeyedRecords>();

    var ex = Assert.Throws<InvalidOperationException>(
      () => _ = new EFCoreStorageAdapter<ListOfKeyedRecords>(factory)
    );

    Assert.That(ex!.Message, Does.Contain("ListOfKeyedRecords.Children"));
    Assert.That(ex.Message, Does.Contain("OwnsMany"));
  }

  [Test]
  public void ListOfKeyedRecords_IsRejectedBySingleAdapterToo()
  {
    var factory = Factory<ListOfKeyedRecords>();

    var ex = Assert.Throws<InvalidOperationException>(
      () => _ = new EFCoreSingleStorageAdapter<ListOfKeyedRecords>(factory)
    );

    Assert.That(ex!.Message, Does.Contain("ListOfKeyedRecords.Children"));
  }

  [Test]
  public void ListOfKeyedRecords_IsRejectedByQueryAdapterToo()
  {
    var factory = Factory<ListOfKeyedRecords>();

    var ex = Assert.Throws<InvalidOperationException>(
      () => _ = new EFCoreQueryStorageAdapter<ListOfKeyedRecords>(factory)
    );

    Assert.That(ex!.Message, Does.Contain("ListOfKeyedRecords.Children"));
  }

  [Test]
  public void ListOfKeyedRecords_IncludedByTheQuery_IsAccepted()
  {
    var factory = Factory<ListOfKeyedRecords>();

    Assert.DoesNotThrow(
      () =>
        _ = new EFCoreStorageAdapter<ListOfKeyedRecords>(
          factory,
          queryCustomizer: q => q.Include(e => e.Children).OrderBy(e => e.Id)
        )
    );
    Assert.DoesNotThrow(
      () =>
        _ = new EFCoreStorageAdapter<ListOfKeyedRecords>(
          factory,
          queryCustomizer: q => q.Include("Children")
        )
    );
  }

  [Test]
  public void ListOfKeyedRecords_QueryWithoutInclude_IsRejected()
  {
    var factory = Factory<ListOfKeyedRecords>();

    Assert.Throws<InvalidOperationException>(
      () =>
        _ = new EFCoreStorageAdapter<ListOfKeyedRecords>(
          factory,
          queryCustomizer: q => q.Where(e => e.Id > 0)
        )
    );
  }

  public record Parent
  {
    public int Id { get; init; }
    public string Name { get; init; } = "";
  }

  public record ChildWithParent
  {
    public int Id { get; init; }
    public int ParentId { get; init; }
    public Parent? Parent { get; init; }
  }

  [Test]
  public void ReferenceNavigation_OnTheDependentSide_IsRejectedAtConstruction()
  {
    var factory = Factory<ChildWithParent>();

    var ex = Assert.Throws<InvalidOperationException>(
      () => _ = new EFCoreStorageAdapter<ChildWithParent>(factory)
    );

    Assert.That(ex!.Message, Does.Contain("ChildWithParent.Parent"));
  }

  [Test]
  public async Task ListOfRecords_OwnedAsJson_RoundTrips()
  {
    var factory = Factory<OwnedChildren>(m =>
      m.Entity<OwnedChildren>().OwnsMany(e => e.Children, o => o.ToJson())
    );

    var rows = await RoundTrip(
      factory,
      new OwnedChildren
      {
        Id = 1,
        Children = [new Child { Label = "a", Score = 1 }, new Child { Label = "b", Score = 2 }],
      }
    );

    Assert.That(
      rows.Single().Children,
      Is.EqualTo(
        new[]
        {
          new Child { Label = "a", Score = 1 },
          new Child { Label = "b", Score = 2 },
        }
      )
    );
  }

  [Test]
  public async Task ListOfRecords_OwnedAsTable_RoundTrips()
  {
    var factory = Factory<OwnedChildren>(m => m.Entity<OwnedChildren>().OwnsMany(e => e.Children));

    var rows = await RoundTrip(
      factory,
      new OwnedChildren { Id = 1, Children = [new Child { Label = "a", Score = 1 }] }
    );

    Assert.That(
      rows.Single().Children,
      Is.EqualTo(
        new[]
        {
          new Child { Label = "a", Score = 1 },
        }
      )
    );
  }

  [Test]
  public void OwnedCollection_WithFixedSizeInitializer_IsRejectedAtConstruction()
  {
    var factory = Factory<OwnedChildrenWithInitializer>(m =>
      m.Entity<OwnedChildrenWithInitializer>().OwnsMany(e => e.Children, o => o.ToJson())
    );

    var ex = Assert.Throws<InvalidOperationException>(
      () => _ = new EFCoreStorageAdapter<OwnedChildrenWithInitializer>(factory)
    );

    Assert.That(ex!.Message, Does.Contain("OwnedChildrenWithInitializer.Children"));
    Assert.That(ex.Message, Does.Contain("initializer"));
  }

  // ── Primitive collections ───────────────────────────────────────────

  [Test]
  public async Task ListOfPrimitives_RoundTrips()
  {
    var rows = await RoundTrip(
      Factory<ListOfPrimitives>(),
      new ListOfPrimitives { Id = 1, Tags = [3, 1, 2] }
    );

    Assert.That(rows.Single().Tags, Is.EqualTo(new[] { 3, 1, 2 }));
  }

  [Test]
  public void ImmutableArray_IsRejectedAtConstruction()
  {
    var factory = Factory<ImmutableArrayOfPrimitives>();

    var ex = Assert.Throws<InvalidOperationException>(
      () => _ = new EFCoreStorageAdapter<ImmutableArrayOfPrimitives>(factory)
    );

    Assert.That(ex!.Message, Does.Contain("ImmutableArrayOfPrimitives.Tags"));
    Assert.That(ex.Message, Does.Contain("IReadOnlyList<Int32>"));
  }

  [Test]
  public void ImmutableArray_InsideAnOwnedType_IsRejectedAtConstruction()
  {
    var factory = Factory<OwnedChildWithImmutableArray>(m =>
      m.Entity<OwnedChildWithImmutableArray>().OwnsMany(e => e.Children, o => o.ToJson())
    );

    var ex = Assert.Throws<InvalidOperationException>(
      () => _ = new EFCoreStorageAdapter<OwnedChildWithImmutableArray>(factory)
    );

    Assert.That(ex!.Message, Does.Contain("ChildWithImmutableArray.Scores"));
  }

  [Test]
  public void ReadOnlyDictionary_IsRejectedAtConstruction()
  {
    var factory = Factory<DictionaryOfPrimitives>();

    var ex = Assert.Throws<InvalidOperationException>(
      () => _ = new EFCoreStorageAdapter<DictionaryOfPrimitives>(factory)
    );

    Assert.That(ex!.Message, Does.Contain("DictionaryOfPrimitives.Counts"));
  }
}
