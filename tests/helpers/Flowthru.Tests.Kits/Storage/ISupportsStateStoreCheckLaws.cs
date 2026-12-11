using Flowthru.Data.Storage;

namespace Flowthru.Tests.Kits.Storage;

/// <summary>
/// Laws every store implementing <see cref="ISupportsStateStoreCheck"/> must
/// satisfy: a store that can keep Flowthru's state reports nothing; one that
/// can't reports why, each as a sentence; and the answer is the same on every
/// call, since it is decided without I/O.
/// </summary>
/// <remarks>
/// A subclass returns, from <see cref="Usable"/>, a store configured so it
/// can keep state, and from <see cref="Unusable"/>, one configured so it
/// can't (for EF Core, a context whose model doesn't map the state table).
/// Neither needs a reachable database: the check must not touch it.
/// </remarks>
[LawsFor(typeof(ISupportsStateStoreCheck))]
public abstract class ISupportsStateStoreCheckLaws
{
  /// <summary>A store that can keep Flowthru's state here.</summary>
  protected abstract ISupportsStateStoreCheck Usable();

  /// <summary>A store that can't keep Flowthru's state here.</summary>
  protected abstract ISupportsStateStoreCheck Unusable();

  /// <summary>A store that can keep state reports nothing.</summary>
  [Test]
  public void AUsableStoreReportsNothingLaw() => Assert.That(Usable().CheckStateStore(), Is.Empty);

  /// <summary>A store that can't keep state says why, in a sentence that ends.</summary>
  [Test]
  public void AnUnusableStoreSaysWhyLaw()
  {
    var problems = Unusable().CheckStateStore();

    Assert.That(problems, Is.Not.Empty);
    Assert.That(problems, Has.All.Not.Empty.And.Not.Contain("\n"));
    Assert.That(problems.Select(p => p.TrimEnd()[^1]), Has.All.EqualTo('.'));
  }

  /// <summary>Asking twice gives the same answer.</summary>
  [Test]
  public void TheAnswerIsStableLaw()
  {
    var usable = Usable();
    var unusable = Unusable();

    Assert.That(usable.CheckStateStore(), Is.EqualTo(usable.CheckStateStore()));
    Assert.That(unusable.CheckStateStore(), Is.EqualTo(unusable.CheckStateStore()));
  }
}
