using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Data.Catalog.Configuration;
using Flowthru.Data.Quality;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Quality;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Core.Tests.Laws;

/// <summary>
/// The shared shape of Core's built-in check laws: a declared JSON item, or a
/// view Core makes from it, over a fresh directory.
/// </summary>
public abstract class DeclaredJsonBuiltinLaws : IHasBuiltinChecksLaws
{
  private string _dir = null!;

  /// <summary>The declared item the subject was made from.</summary>
  protected IItem<IEnumerable<TestRow>> Origin { get; private set; } = null!;

  [SetUp]
  public void SetUp() => _dir = LawFixtures.FreshDirectory();

  [TearDown]
  public void TearDown() => LawFixtures.Delete(_dir);

  protected sealed override IHasBuiltinChecks CreateSubject()
  {
    Origin = LawFixtures.DeclaredJson(_dir);
    return ViewOf(Origin);
  }

  /// <summary>The subject made from <paramref name="origin"/>.</summary>
  protected abstract IHasBuiltinChecks ViewOf(IItem<IEnumerable<TestRow>> origin);

  protected override async Task StoreWellFormed(IHasBuiltinChecks subject) =>
    await Origin.Save(LawFixtures.Rows).Run();

  protected override IReadOnlyList<string> DeclaredBuiltins => LawFixtures.DeclaredBuiltins;
}

/// <summary>Runs <see cref="IHasBuiltinChecksLaws"/> against a declared <see cref="Item{T}"/>.</summary>
[LawsSubject(typeof(Item<>))]
[TestFixture]
public class ItemBuiltinCheckLaws : DeclaredJsonBuiltinLaws
{
  protected override IHasBuiltinChecks ViewOf(IItem<IEnumerable<TestRow>> origin) =>
    (IHasBuiltinChecks)origin;
}

/// <summary>Runs <see cref="IHasBuiltinChecksLaws"/> against the streaming view.</summary>
[LawsSubject(typeof(StreamingItem<>))]
[TestFixture]
public class StreamingItemBuiltinCheckLaws : DeclaredJsonBuiltinLaws
{
  protected override IHasBuiltinChecks ViewOf(IItem<IEnumerable<TestRow>> origin) =>
    (IHasBuiltinChecks)origin.AsStream();

  protected override IHasBuiltinChecks? OriginOf(IHasBuiltinChecks subject) =>
    (IHasBuiltinChecks)Origin;
}

/// <summary>Runs <see cref="IHasBuiltinChecksLaws"/> against the in-place view.</summary>
[LawsSubject(typeof(InPlaceView<>))]
[TestFixture]
public class InPlaceViewBuiltinCheckLaws : DeclaredJsonBuiltinLaws
{
  protected override IHasBuiltinChecks ViewOf(IItem<IEnumerable<TestRow>> origin) =>
    origin.InPlace();

  protected override IHasBuiltinChecks? OriginOf(IHasBuiltinChecks subject) =>
    (IHasBuiltinChecks)Origin;
}

/// <summary>Runs <see cref="IHasBuiltinChecksLaws"/> against a bulk transfer's source endpoint.</summary>
[LawsSubject(typeof(BulkTransferSourceItem<>))]
[TestFixture]
public class BulkTransferSourceBuiltinCheckLaws : DeclaredJsonBuiltinLaws
{
  protected override IHasBuiltinChecks ViewOf(IItem<IEnumerable<TestRow>> origin) =>
    new BulkTransferSourceItem<TestRow>(origin, LawFixtures.Streaming());

  protected override IHasBuiltinChecks? OriginOf(IHasBuiltinChecks subject) =>
    (IHasBuiltinChecks)Origin;
}

/// <summary>Runs <see cref="IHasBuiltinChecksLaws"/> against a bulk transfer's target endpoint.</summary>
[LawsSubject(typeof(BulkTransferTargetItem<>))]
[TestFixture]
public class BulkTransferTargetBuiltinCheckLaws : DeclaredJsonBuiltinLaws
{
  protected override IHasBuiltinChecks ViewOf(IItem<IEnumerable<TestRow>> origin) =>
    new BulkTransferTargetItem<TestRow>(origin, origin, LawFixtures.Streaming());

  protected override IHasBuiltinChecks? OriginOf(IHasBuiltinChecks subject) =>
    (IHasBuiltinChecks)Origin;
}

/// <summary>
/// Runs <see cref="IHasBuiltinChecksLaws"/> against a configuration item,
/// which declares no built-ins but probes its section's presence.
/// </summary>
[LawsSubject(typeof(ConfigurationItem<>))]
[TestFixture]
public class ConfigurationItemBuiltinCheckLaws : IHasBuiltinChecksLaws
{
  private IConfigurationRoot _root = null!;

  protected override IHasBuiltinChecks CreateSubject()
  {
    _root = LawFixtures.Configuration();
    return LawFixtures.ConfigurationItem(_root);
  }

  protected override Task StoreWellFormed(IHasBuiltinChecks subject)
  {
    LawFixtures.StoreSettings(_root);
    return Task.CompletedTask;
  }

  protected override IReadOnlyList<string> DeclaredBuiltins => [];
}
