using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IInPlacePublishBinding"/> must satisfy. The binding
/// builds its store's in-place publish without I/O, and, when it also derives
/// its staging item's binding, the two pair: Core's first rung for
/// publishing a derived staging item is a move, not a copy.
/// </summary>
/// <remarks>
/// A subclass builds the binding with <see cref="CreateBinding"/>, describing
/// a place under <see cref="Scratch"/>. A binding that needs services
/// overrides <see cref="Context"/>. The data-moving behavior is
/// <see cref="ISupportsInPlacePublish"/>'s, covered by its own kit.
/// </remarks>
[LawsFor(typeof(IInPlacePublishBinding))]
public abstract class IInPlacePublishBindingLaws
{
  /// <summary>An empty directory, fresh per test, that the binding may name.</summary>
  protected string Scratch { get; private set; } = null!;

  [SetUp]
  public void CreateScratch()
  {
    Scratch = Path.Combine(Path.GetTempPath(), $"flowthru-inplace-binding-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Scratch);
  }

  [TearDown]
  public void DeleteScratch()
  {
    if (Directory.Exists(Scratch))
      Directory.Delete(Scratch, recursive: true);
  }

  /// <summary>The binding under test, describing a place under <see cref="Scratch"/>.</summary>
  protected abstract IInPlacePublishBinding CreateBinding();

  /// <summary>The resolved context Core hands the binding.</summary>
  protected virtual BindingContext Context => BindingContext.Empty.ForItem("Published");

  /// <summary>Building the in-place publish, and asking whether it pairs, touch nothing.</summary>
  [Test]
  public void BuildsItsPublishWithoutIoLaw()
  {
    var publish = CreateBinding().CreateInPlacePublish(Context);

    Assert.That(publish, Is.Not.Null);
    _ = publish.CanPublishInPlaceFrom(publish);
    Assert.That(Directory.EnumerateFileSystemEntries(Scratch), Is.Empty);
  }

  /// <summary>A store never publishes in place from itself: that would be no publish at all.</summary>
  [Test]
  public void DoesNotPairWithItselfLaw()
  {
    var binding = CreateBinding();

    var publish = binding.CreateInPlacePublish(Context);

    Assert.That(publish.CanPublishInPlaceFrom(publish), Is.False);
    Assert.That(publish.CanPublishInPlaceFrom(binding.CreateInPlacePublish(Context)), Is.False);
  }

  /// <summary>
  /// When the binding derives its staging binding, the staging binding
  /// publishes in place too, and the binding can take its data: a derived
  /// staging item is published by a move.
  /// </summary>
  [Test]
  public void PairsWithItsDerivedStagingLaw()
  {
    var binding = CreateBinding();
    if (binding is not IStageableBinding<object> stageable)
    {
      Assert.Pass("The binding doesn't derive a staging binding.");
      return;
    }

    var staging = stageable.DeriveStaging();

    Assert.That(staging, Is.InstanceOf<IInPlacePublishBinding>());
    var target = binding.CreateInPlacePublish(Context);
    var source = ((IInPlacePublishBinding)staging).CreateInPlacePublish(Context);
    Assert.That(target.CanPublishInPlaceFrom(source), Is.True);
  }
}
