using Flowthru.Data.Catalog;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="INativePublishBinding"/> must satisfy. The binding
/// builds its store's native publish without touching the store, and that
/// publish never pairs with the binding's own place. Whether it pairs with
/// the binding's derived staging binding is a law of
/// <see cref="IStageableBindingLaws{T}"/>; the data-moving behavior is
/// <see cref="Data.Storage.ISupportsNativePublish"/>'s, covered by its own kit.
/// </summary>
/// <remarks>
/// A subclass builds the binding with <see cref="CreateBinding"/>. A binding
/// that needs services overrides <see cref="Context"/>.
/// </remarks>
[LawsFor(typeof(INativePublishBinding))]
public abstract class INativePublishBindingLaws
{
  /// <summary>The binding under test.</summary>
  protected abstract INativePublishBinding CreateBinding();

  /// <summary>The resolved context Core hands the binding.</summary>
  protected virtual BindingContext Context => BindingContext.Empty.ForItem("Published");

  /// <summary>Building the native publish gives one.</summary>
  [Test]
  public void BuildsItsPublishLaw()
  {
    Assert.That(CreateBinding().CreateNativePublish(Context), Is.Not.Null);
  }

  /// <summary>A store never copies from its own place: that would be no publish at all.</summary>
  [Test]
  public void DoesNotPairWithItselfLaw()
  {
    var binding = CreateBinding();

    var publish = binding.CreateNativePublish(Context);

    Assert.That(publish.CanPublishNativelyFrom(publish), Is.False);
    Assert.That(publish.CanPublishNativelyFrom(binding.CreateNativePublish(Context)), Is.False);
  }
}
