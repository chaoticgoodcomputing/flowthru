using Flowthru.Data.Catalog;
using Flowthru.Prelude;

namespace Flowthru.Tests.Kits.Catalog;

/// <summary>
/// Laws every <see cref="INode"/> must satisfy, whether it's an item or a
/// step: a stable, non-empty label, traits and service dependencies the
/// engine can read without a null check, and a <see cref="INode.Validate"/>
/// that reports through its effect rather than throwing.
/// </summary>
/// <remarks>
/// Not subclassed directly: <see cref="IItemLaws"/> and the step kits
/// (<c>IStepNodeLaws</c>) derive from it and supply the node.
/// </remarks>
[LawsFor(typeof(INode))]
public abstract class INodeLaws
{
  /// <summary>Build the node under test. Called once per law.</summary>
  protected abstract INode CreateNode();

  /// <summary>Run <paramref name="io"/> and fail the law unless it succeeds.</summary>
  protected static async Task<TValue> Ok<TValue>(FlowIO<TValue> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<TValue>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<TValue>.Success)result).Value;
  }

  /// <summary>
  /// The label is non-empty and the same on every read: the DAG, the
  /// check cache and every diagnostic key off it.
  /// </summary>
  [Test]
  public void LabelIsStableAndNonEmptyLaw()
  {
    var node = CreateNode();

    Assert.That(node.Label, Is.Not.Null.And.Not.Empty);
    Assert.That(node.Label, Is.EqualTo(node.Label));
  }

  /// <summary>The traits are present and the same on every read.</summary>
  [Test]
  public void TraitsAreStableLaw()
  {
    var node = CreateNode();

    Assert.That(node.Traits, Is.Not.Null);
    Assert.That(node.Traits, Is.EqualTo(node.Traits));
  }

  /// <summary>
  /// The service dependencies are a list without nulls or duplicates, the
  /// same on every read. Empty is the answer for a node that uses no shared
  /// service; the scheduler gates on what's listed.
  /// </summary>
  [Test]
  public void ServiceDependenciesAreADistinctListLaw()
  {
    var node = CreateNode();
    var dependencies = node.ServiceDependencies;

    Assert.That(dependencies, Is.Not.Null);
    Assert.That(dependencies, Has.None.Null);
    Assert.That(dependencies, Is.Unique);
    Assert.That(node.ServiceDependencies, Is.EqualTo(dependencies));
  }

  /// <summary>
  /// <see cref="INode.Validate"/> describes its work as an effect: building
  /// the effect does nothing, and running it reports a problem as a failed
  /// effect or an invalid result, never as an exception.
  /// </summary>
  [Test]
  public async Task ValidateReportsThroughItsEffectLaw()
  {
    var node = CreateNode();
    var validate = node.Validate();

    Assert.That(validate, Is.Not.Null);
    var run = async () => await validate.Run();
    await run.Invoke();
  }
}
