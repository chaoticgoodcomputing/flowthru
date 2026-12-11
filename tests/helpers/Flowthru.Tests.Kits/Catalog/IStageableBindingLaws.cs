using System.Reflection;
using Flowthru.Data.Catalog;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="IStageableBinding{TSelf}"/> must satisfy (the
/// capability behind <c>.Staged()</c> with no argument). The staging half is
/// the same kind of half, somewhere else, so configuration addresses it the
/// same way; and deriving it is a description, so it is deterministic and
/// touches nothing.
/// </summary>
/// <remarks>
/// A subclass returns the half (a medium or a store) from
/// <see cref="CreateSubject"/>, describing a place under <see cref="Scratch"/>.
/// The kit reads both halves' <c>Values</c> (the property every medium half
/// and binding has) to compare where they point.
/// </remarks>
[LawsFor(typeof(IStageableBinding<>))]
public abstract class IStageableBindingLaws<TSelf>
  where TSelf : class
{
  /// <summary>An empty directory, fresh per test, that the subject may name.</summary>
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

  /// <summary>The half under test, describing a place under <see cref="Scratch"/>.</summary>
  protected abstract IStageableBinding<TSelf> CreateSubject();

  private static IReadOnlyDictionary<string, string> ValuesOf(object half)
  {
    var property = half.GetType()
      .GetProperty("Values", BindingFlags.Public | BindingFlags.Instance);
    Assert.That(
      property?.PropertyType,
      Is.EqualTo(typeof(IReadOnlyDictionary<string, string>)),
      $"{half.GetType().Name} must expose its Values."
    );
    return (IReadOnlyDictionary<string, string>)property!.GetValue(half)!;
  }

  /// <summary>The staging half has the subject's own type, so it is the same kind of binding.</summary>
  [Test]
  public void DerivesItsOwnTypeLaw()
  {
    var subject = CreateSubject();

    var staging = subject.DeriveStaging();

    Assert.That(staging, Is.Not.Null);
    Assert.That(staging.GetType(), Is.EqualTo(subject.GetType()));
  }

  /// <summary>
  /// The staging half points somewhere else, with the same keys: a write
  /// there stays out of sight, and an environment's configuration addresses
  /// both the same way.
  /// </summary>
  [Test]
  public void StagingIsElsewhereWithTheSameKeysLaw()
  {
    var subject = CreateSubject();

    var values = ValuesOf(subject);
    var staging = ValuesOf(subject.DeriveStaging());

    Assert.That(staging.Keys, Is.EquivalentTo(values.Keys));
    Assert.That(staging, Is.Not.EquivalentTo(values), "The staging half must be elsewhere.");
  }

  /// <summary>Deriving twice gives equal halves: the staging item's binding is a function of the binding.</summary>
  [Test]
  public void DerivingIsDeterministicLaw()
  {
    var subject = CreateSubject();

    var first = subject.DeriveStaging();
    var second = subject.DeriveStaging();

    Assert.That(second, Is.EqualTo(first));
    Assert.That(ValuesOf(second), Is.EquivalentTo(ValuesOf(first)));
  }

  /// <summary>Deriving is a description: it creates nothing.</summary>
  [Test]
  public void DerivingDoesNoIoLaw()
  {
    _ = CreateSubject().DeriveStaging();

    Assert.That(Directory.EnumerateFileSystemEntries(Scratch), Is.Empty);
  }
}
