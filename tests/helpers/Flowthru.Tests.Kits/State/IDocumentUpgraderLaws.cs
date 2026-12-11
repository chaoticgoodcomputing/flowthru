using System.Text.Json.Nodes;
using Flowthru.State;

namespace Flowthru.Tests.Kits.State;

/// <summary>
/// Laws every <see cref="IDocumentUpgrader"/> must satisfy: it names the
/// document and the step it takes, so <c>flowthru migrate</c> can plan; it
/// upgrades the raw JSON of its version deterministically, depending on
/// nothing but the document; and it throws, rather than returning something
/// half-done, on a document it can't upgrade.
/// </summary>
[LawsFor(typeof(IDocumentUpgrader))]
public abstract class IDocumentUpgraderLaws
{
  /// <summary>A fresh upgrader.</summary>
  protected abstract IDocumentUpgrader CreateUpgrader();

  /// <summary>
  /// A document at the upgrader's <see cref="IDocumentUpgrader.FromVersion"/>
  /// that it can upgrade. Each read returns a fresh copy.
  /// </summary>
  protected abstract JsonObject SampleDocument { get; }

  /// <summary>
  /// A document at <see cref="IDocumentUpgrader.FromVersion"/> the upgrader
  /// can't upgrade, or <c>null</c> when it upgrades any document of its
  /// version.
  /// </summary>
  protected virtual JsonObject? UnupgradableDocument => null;

  /// <summary>The upgrader names its document and describes its step.</summary>
  [Test]
  public void TheStepIsNamedAndDescribedLaw()
  {
    var upgrader = CreateUpgrader();

    Assert.That(upgrader.Document, Is.Not.Null.And.Not.Empty.And.Not.WhiteSpace);
    Assert.That(upgrader.Description, Is.Not.Null.And.Not.Empty.And.Not.WhiteSpace);
  }

  /// <summary>Versions start at one, so the step starts from one or later.</summary>
  [Test]
  public void TheStepStartsFromAVersionLaw() =>
    Assert.That(CreateUpgrader().FromVersion, Is.GreaterThanOrEqualTo(1));

  /// <summary>Upgrading gives a document.</summary>
  [Test]
  public void UpgradingGivesADocumentLaw() =>
    Assert.That(CreateUpgrader().Upgrade(SampleDocument), Is.Not.Null);

  /// <summary>
  /// Upgrading the same document twice, with two upgraders, gives the same
  /// result: the step depends on the document alone.
  /// </summary>
  [Test]
  public void UpgradingIsDeterministicLaw()
  {
    var first = CreateUpgrader().Upgrade(SampleDocument);
    var second = CreateUpgrader().Upgrade(SampleDocument);

    Assert.That(JsonNode.DeepEquals(first, second), Is.True, () => $"{first} vs {second}");
  }

  /// <summary>A document the upgrader can't upgrade makes it throw.</summary>
  [Test]
  public void AnUnupgradableDocumentThrowsLaw()
  {
    if (UnupgradableDocument is not { } unupgradable)
    {
      Assert.Pass("This upgrader upgrades any document of its version.");
      return;
    }

    Assert.That(() => CreateUpgrader().Upgrade(unupgradable), Throws.Exception);
  }
}
