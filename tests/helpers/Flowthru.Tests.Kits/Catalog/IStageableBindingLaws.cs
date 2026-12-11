using Flowthru.Data.Catalog;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IStageableBinding"/> must satisfy (the capability
/// behind <c>.Staged()</c> with no argument). The staging binding is
/// somewhere other than the item; deriving it is a description, so it is
/// deterministic, touches nothing, and leaves the item's binding as it was;
/// and when the item's binding publishes in place or natively, its staging
/// binding pairs with it, so a derived staging item publishes on the best
/// rung the binding offers.
/// </summary>
/// <remarks>
/// A subclass returns the item's binding from <see cref="CreateBinding"/>,
/// describing a place under <see cref="Scratch"/>; its medium half (or the
/// store itself) is the subject. The staging binding may be of any type.
/// A binding that needs services to build its publish capabilities
/// overrides <see cref="Context"/>.
/// </remarks>
/// <typeparam name="T">The item's container type.</typeparam>
[LawsFor(typeof(IStageableBinding))]
public abstract class IStageableBindingLaws<T>
  where T : notnull
{
  /// <summary>An empty directory, fresh per test, that the binding may name.</summary>
  protected string Scratch { get; private set; } = null!;

  [SetUp]
  public void CreateScratch()
  {
    Scratch = Path.Combine(Path.GetTempPath(), $"flowthru-stageable-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(Scratch);
  }

  [TearDown]
  public void DeleteScratch()
  {
    if (Directory.Exists(Scratch))
      Directory.Delete(Scratch, recursive: true);
  }

  /// <summary>
  /// The item's binding, describing a place under <see cref="Scratch"/>.
  /// Its medium half (or the store) is an <see cref="IStageableBinding"/>.
  /// </summary>
  protected abstract IBinding<T> CreateBinding();

  /// <summary>The resolved context Core hands the bindings' publish capabilities.</summary>
  protected virtual BindingContext Context => BindingContext.Empty.ForItem("Orders");

  /// <summary>
  /// <c>true</c> when <paramref name="staging"/> describes a place other than
  /// <paramref name="item"/>. By default: another type of binding, or the same
  /// type with other values.
  /// </summary>
  protected virtual bool IsElsewhere(IBinding<T> item, IBinding<T> staging) =>
    staging.GetType() != item.GetType() || !SameValues(item, staging);

  private static bool SameValues(IBinding<T> a, IBinding<T> b) =>
    a.Values.Count == b.Values.Count && !a.Values.Except(b.Values).Any();

  private static IStageableBinding Subject(IBinding<T> binding)
  {
    Assert.That(
      binding,
      Is.InstanceOf<IBinding<T, object, object>>(),
      "The binding must expose its halves (IBinding<T, TFormat, TMedium>)."
    );
    var medium = ((IBinding<T, object, object>)binding).MediumPart;
    Assert.That(
      medium,
      Is.InstanceOf<IStageableBinding>(),
      "The binding's medium half (or the store) must be an IStageableBinding."
    );
    return (IStageableBinding)medium;
  }

  private static IBinding<T> Derive(IBinding<T> binding) =>
    Subject(binding).DeriveStaging(new StagingRequest<T>("Orders", binding));

  /// <summary>The binding derives a staging binding for the item.</summary>
  [Test]
  public void DerivesAStagingBindingLaw()
  {
    Assert.That(Derive(CreateBinding()), Is.Not.Null);
  }

  /// <summary>The staging binding is somewhere else: a write there stays out of sight.</summary>
  [Test]
  public void StagingIsElsewhereLaw()
  {
    var binding = CreateBinding();

    var staging = Derive(binding);

    Assert.That(IsElsewhere(binding, staging), Is.True, "The staging binding must be elsewhere.");
  }

  /// <summary>Deriving twice gives equal bindings: the staging binding is a function of the binding.</summary>
  [Test]
  public void DerivingIsDeterministicLaw()
  {
    var binding = CreateBinding();

    var first = Derive(binding);
    var second = Derive(binding);

    Assert.That(second.GetType(), Is.EqualTo(first.GetType()));
    Assert.That(second.Format, Is.EqualTo(first.Format));
    Assert.That(second.Values, Is.EquivalentTo(first.Values));
  }

  /// <summary>Deriving is a description: it creates nothing.</summary>
  [Test]
  public void DerivingDoesNoIoLaw()
  {
    _ = Derive(CreateBinding());

    Assert.That(Directory.EnumerateFileSystemEntries(Scratch), Is.Empty);
  }

  /// <summary>Deriving leaves the item's binding where it was.</summary>
  [Test]
  public void DerivingLeavesTheItemAloneLaw()
  {
    var binding = CreateBinding();
    var before = binding.Values.ToDictionary();

    _ = Derive(binding);

    Assert.That(binding.Values, Is.EquivalentTo(before));
  }

  /// <summary>
  /// When the item's binding publishes in place and its staging binding is
  /// of the same kind, the two pair: a derived staging item is published by
  /// a move, not a copy.
  /// </summary>
  [Test]
  public void PairsInPlaceWithItsStagingLaw()
  {
    var binding = CreateBinding();
    var staging = Derive(binding);
    if (
      Subject(binding) is not IInPlacePublishBinding target
      || staging is not IBinding<T, object, object> { MediumPart: IInPlacePublishBinding source }
    )
    {
      Assert.Pass("The item or its staging binding doesn't publish in place.");
      return;
    }

    Assert.That(
      target
        .CreateInPlacePublish(Context)
        .CanPublishInPlaceFrom(source.CreateInPlacePublish(Context.ForItem("Orders.Staging"))),
      Is.True
    );
  }

  /// <summary>
  /// When the item's binding publishes natively and its staging binding does
  /// too, the two pair: a derived staging item is copied by the store.
  /// </summary>
  [Test]
  public void PairsNativelyWithItsStagingLaw()
  {
    var binding = CreateBinding();
    var staging = Derive(binding);
    if (
      Subject(binding) is not INativePublishBinding target
      || staging is not IBinding<T, object, object> { MediumPart: INativePublishBinding source }
    )
    {
      Assert.Pass("The item or its staging binding doesn't publish natively.");
      return;
    }

    Assert.That(
      target
        .CreateNativePublish(Context)
        .CanPublishNativelyFrom(source.CreateNativePublish(Context.ForItem("Orders.Staging"))),
      Is.True
    );
  }
}
