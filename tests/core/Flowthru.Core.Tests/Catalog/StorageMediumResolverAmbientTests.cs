using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Prelude;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Local JSON schemas shared by the catalog tests. Inline here so
/// the test project remains self-contained — the kits' fixture schemas
/// are excluded from the FP rewrite phase.
/// </summary>
[FlowthruSchema]
public partial record JsonExtSingletonRow
{
  [SerializedLabel("id")]
  public required int Id { get; init; }

  [SerializedLabel("name")]
  public required string Name { get; init; }
}

[FlowthruSchema]
public partial record JsonExtArrayRow
{
  [SerializedLabel("id")]
  public required int Id { get; init; }

  [SerializedLabel("value")]
  public required string Value { get; init; }
}

/// <summary>
/// Scope semantics of the ambient <see cref="StorageMediumResolver.Current"/>
/// slot that bindings consult when their context carries no resolver.
/// </summary>
[TestFixture]
public class StorageMediumResolverAmbientTests
{
  [Test]
  public void PushAmbient_ScopeUnwinds_OnDispose()
  {
    Assert.That(
      StorageMediumResolver.Current,
      Is.Null,
      "No ambient resolver should leak across tests."
    );

    var inner = new StorageMediumResolver(Array.Empty<IStorageMediumProvider>());
    using (StorageMediumResolver.PushAmbient(inner))
    {
      Assert.That(
        StorageMediumResolver.Current,
        Is.SameAs(inner),
        "Current should reflect the most-recent push inside the scope."
      );
    }

    Assert.That(
      StorageMediumResolver.Current,
      Is.Null,
      "Disposing the scope must clear the ambient slot."
    );
  }

  [Test]
  public void PushAmbient_NestedScopes_RestorePreviousOnInnerDispose()
  {
    var outer = new StorageMediumResolver(Array.Empty<IStorageMediumProvider>());
    var inner = new StorageMediumResolver(Array.Empty<IStorageMediumProvider>());

    using (StorageMediumResolver.PushAmbient(outer))
    {
      Assert.That(StorageMediumResolver.Current, Is.SameAs(outer));
      using (StorageMediumResolver.PushAmbient(inner))
      {
        Assert.That(StorageMediumResolver.Current, Is.SameAs(inner));
      }
      Assert.That(
        StorageMediumResolver.Current,
        Is.SameAs(outer),
        "Disposing the inner scope must restore the previous ambient resolver."
      );
    }
    Assert.That(StorageMediumResolver.Current, Is.Null);
  }
}
