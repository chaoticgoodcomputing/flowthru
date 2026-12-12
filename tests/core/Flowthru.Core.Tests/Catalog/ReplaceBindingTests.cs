using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// A binding replaced for a test (how FUnit binds an item to a fixture)
/// behaves like the item's own binding where it can: it reaches the attached
/// context's services and stages when its halves can.
/// </summary>
[TestFixture]
public class ReplaceBindingTests
{
  public sealed class RowCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<ReplacedRow>> Rows =>
      Declare(Item.Of<IEnumerable<ReplacedRow>>("Rows").Bind(b => b.Memory()));
  }

  [Test]
  public void AReplacementBinding_ReachesTheAttachedContextsServices()
  {
    var services = new ServiceCollection().AddSingleton(new Marker()).BuildServiceProvider();
    var catalog = new RowCatalog();
    catalog.AttachBindingContext(new BindingContext(services: services));
    catalog.ReplaceBinding(nameof(RowCatalog.Rows), BindingReplacement.To(new ServiceFixture()));

    Assert.DoesNotThrow(() => _ = catalog.Rows);
  }

  [Test]
  public void AReplacementBinding_StagesWhenItsHalvesCan()
  {
    var catalog = new RowCatalog();
    catalog.ReplaceBinding(
      nameof(RowCatalog.Rows),
      BindingReplacement.To(new JsonFixtureAttribute(Path.Combine(Path.GetTempPath(), "rows.json")))
    );

    var item = (Item<IEnumerable<ReplacedRow>>)catalog.Rows;

    Assert.That(item.Staging.Write, Is.Not.Null, "a JSON file stages, replaced or not");
  }

  private sealed class Marker;

  private sealed class ServiceFixture() : FixtureAttribute("unused", "")
  {
    public override IBinding<T> CreateBinding<T>() => new ServiceBinding<T>();
  }

  // A binding whose adapter needs a host service, like a store's.
  private sealed record ServiceBinding<T> : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<ResourceCheck> ResourceChecks => [];
    public IReadOnlyList<ServiceDependency> ServiceDependencies => [];
    public StructuralChecks<T> StructuralChecks => StructuralChecks<T>.Standard;
    public BindingTraits Traits => BindingTraits.Default;
    public string Format => "service";
    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context)
    {
      _ =
        context.Services?.GetRequiredService<Marker>()
        ?? throw new InvalidOperationException("no services");
      return new MemoryStorageAdapter<T>();
    }
  }
}

/// <summary>A row a JSON fixture can hold.</summary>
[FlowthruSchema]
public partial record ReplacedRow
{
  /// <summary>The row's id.</summary>
  public required string Id { get; init; }
}
