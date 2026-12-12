using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Step;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Tests.Kits.Step;

/// <summary>
/// Laws every <see cref="IStepNode"/> must satisfy: the flow label is
/// stamped once and never overwritten, the cache identity it declares is
/// deterministic and never mixed with an opt-out, its inputs and outputs are
/// lists the engine can walk, and <see cref="IStepNode.Execute"/> writes its
/// outputs.
/// </summary>
/// <remarks>
/// <para>
/// A subclass builds a fresh step with <see cref="CreateStep"/>, the same way
/// each call (the determinism laws build two). A typed step derives from
/// <see cref="IStepNodeLaws{TIn, TOut}"/>, which adds the transform laws.
/// </para>
/// <para>
/// To run the execution law, a subclass stores the step's inputs in
/// <see cref="PrepareInputs"/>. A step that can't run in a test (it needs an
/// interpreter or a service the test lacks) overrides
/// <see cref="CanExecute"/>.
/// </para>
/// </remarks>
[LawsFor(typeof(IStepNode))]
public abstract class IStepNodeLaws : INodeLaws
{
  /// <inheritdoc/>
  protected sealed override INode CreateNode() => CreateStep();

  /// <summary>Build the step under test, with no flow label of its own unless it carries one by design.</summary>
  protected abstract IStepNode CreateStep();

  /// <summary>Store what <paramref name="step"/> reads, before the execution law runs it.</summary>
  protected virtual Task PrepareInputs(IStepNode step) => Task.CompletedTask;

  /// <summary><c>false</c> when the step can't run in this test.</summary>
  protected virtual bool CanExecute => true;

  /// <summary>
  /// <c>false</c> when the step's outputs don't report what it wrote
  /// through <see cref="IItem.Exists"/> (a write-through sink).
  /// </summary>
  protected virtual bool OutputsExistAfterExecute => true;

  /// <summary>The flow label is never null; empty until a flow stamps it.</summary>
  [Test]
  public void FlowLabelIsNeverNullLaw()
  {
    Assert.That(CreateStep().FlowLabel, Is.Not.Null);
  }

  /// <summary>
  /// <see cref="IStepNode.OnAddedToFlow"/> stamps the flow's label only
  /// when the step carries none, and is idempotent: a second flow never
  /// overwrites the first.
  /// </summary>
  [Test]
  public void OnAddedToFlowStampsAnEmptyLabelOnceLaw()
  {
    var step = CreateStep();
    var before = step.FlowLabel;

    step.OnAddedToFlow("kit-flow");
    var stamped = step.FlowLabel;
    step.OnAddedToFlow("another-flow");

    Assert.That(stamped, Is.EqualTo(string.IsNullOrEmpty(before) ? "kit-flow" : before));
    Assert.That(step.FlowLabel, Is.EqualTo(stamped));
  }

  /// <summary>
  /// <see cref="IStepNode.CodeVersion"/> is <c>null</c> (unknown, which the
  /// cache treats as a miss) or a non-blank token that's the same for two
  /// steps built the same way. A token that changed between builds would
  /// make every run a miss; one shared by different logic would serve stale
  /// output.
  /// </summary>
  [Test]
  public void CodeVersionIsDeterministicLaw()
  {
    var first = CreateStep().CodeVersion;
    var second = CreateStep().CodeVersion;

    Assert.That(second, Is.EqualTo(first));
    if (first is not null)
      Assert.That(first, Is.Not.Empty.And.Not.WhiteSpace);
  }

  /// <summary>
  /// A step declares at most one of a cache identity and an uncacheable
  /// reason, and its declared identity is the same for two steps built the
  /// same way.
  /// </summary>
  [Test]
  public void CacheDeclarationsAreDeterministicAndExclusiveLaw()
  {
    var first = CreateStep();
    var second = CreateStep();

    Assert.That(
      first.DeclaredCacheIdentity is not null && first.DeclaredUncacheableReason is not null,
      Is.False,
      "A step that can't be cached has no cache identity to declare."
    );
    Assert.That(second.DeclaredCacheIdentity, Is.EqualTo(first.DeclaredCacheIdentity));
    Assert.That(second.DeclaredUncacheableReason, Is.EqualTo(first.DeclaredUncacheableReason));
    if (first.DeclaredCacheIdentity is { } identity)
      Assert.That(identity, Is.Not.Empty.And.Not.WhiteSpace);
  }

  /// <summary>
  /// <see cref="IStepNode.SourceLanguage"/> is <c>null</c> (a C# step) or
  /// a non-blank language name, the same on every read.
  /// </summary>
  [Test]
  public void SourceLanguageIsNullOrANameLaw()
  {
    var step = CreateStep();

    Assert.That(step.SourceLanguage, Is.EqualTo(step.SourceLanguage));
    if (step.SourceLanguage is { } language)
      Assert.That(language, Is.Not.Empty.And.Not.WhiteSpace);
  }

  /// <summary>
  /// <see cref="IStepNode.Inputs"/> and <see cref="IStepNode.Outputs"/> are
  /// lists without nulls (empty for a source or sink step), and no two
  /// outputs share a label: the DAG keys producers by label.
  /// </summary>
  [Test]
  public void InputsAndOutputsAreItemListsLaw()
  {
    var step = CreateStep();

    Assert.That(step.Inputs, Is.Not.Null.And.None.Null);
    Assert.That(step.Outputs, Is.Not.Null.And.None.Null);
    Assert.That(step.Outputs.Select(o => o.Label), Is.Unique);
  }

  /// <summary>
  /// With its inputs stored, <see cref="IStepNode.Execute"/> succeeds and
  /// every output then exists.
  /// </summary>
  [Test]
  public async Task ExecuteWritesEveryOutputLaw()
  {
    if (!CanExecute)
      Assert.Pass("The step can't run in this test.");
    var step = CreateStep();
    await PrepareInputs(step);

    await Ok(step.Execute(StepRun.Detached(step)));

    if (OutputsExistAfterExecute)
      foreach (var output in step.Outputs)
        Assert.That(await Ok(output.Exists()), Is.True, output.Label);
  }
}

/// <summary>
/// <see cref="IStepNodeLaws"/> for a typed <see cref="IStepNode{TIn, TOut}"/>:
/// its transform is present and, unless the step opts out, deterministic.
/// </summary>
/// <typeparam name="TIn">The step's input value type.</typeparam>
/// <typeparam name="TOut">The step's output value type.</typeparam>
/// <remarks>
/// A step is a Kleisli arrow over <see cref="FlowIO{A}"/>. Determinism
/// (re-running <c>Transform</c> with the same input gives equal output) is
/// opt-out via <see cref="IsDeterministic"/>, for steps that consume time,
/// randomness or service state.
/// </remarks>
[LawsFor(typeof(IStepNode<,>))]
public abstract class IStepNodeLaws<TIn, TOut> : IStepNodeLaws
{
  /// <inheritdoc/>
  protected abstract override IStepNode<TIn, TOut> CreateStep();

  /// <summary>Build a sample <typeparamref name="TIn"/> the determinism law can drive.</summary>
  protected abstract TIn SampleInput { get; }

  /// <summary>Optional comparer for the determinism law.</summary>
  protected virtual IEqualityComparer<TOut>? Comparer => null;

  /// <summary>
  /// True if running the transform twice with the same input must
  /// produce equal outputs.
  /// </summary>
  protected virtual bool IsDeterministic => true;

  /// <summary>The step's <see cref="IStepNode{TIn, TOut}.Transform"/> is not null.</summary>
  [Test]
  public void TransformPresentLaw()
  {
    Assert.That(
      CreateStep().Transform,
      Is.Not.Null,
      "Transform delegate must be non-null — the engine cannot dispatch a null arrow."
    );
  }

  /// <summary>
  /// Re-running the transform with the same input produces equal
  /// output (when <see cref="IsDeterministic"/> holds).
  /// </summary>
  [Test]
  public async Task TransformDeterminismLaw()
  {
    if (!IsDeterministic)
      Assert.Pass("Step opted out of the determinism law via IsDeterministic = false.");

    var step = CreateStep();

    var v1 = await Ok(step.Transform(SampleInput));
    var v2 = await Ok(step.Transform(SampleInput));

    if (Comparer is not null)
      Assert.That(Comparer.Equals(v1, v2), Is.True, "Determinism under the supplied comparer.");
    else
      Assert.That(v2, Is.EqualTo(v1), "Determinism: two calls with the same input compare equal.");
  }
}
