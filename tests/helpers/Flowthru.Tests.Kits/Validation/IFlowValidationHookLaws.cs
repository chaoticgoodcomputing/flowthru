using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using static Flowthru.Tests.Kits.Validation.PreFlightVerdicts;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws every <see cref="IFlowValidationHook"/> must satisfy: a stable,
/// diagnostic-friendly <see cref="IFlowValidationHook.HookId"/>, a real
/// <see cref="IFlowValidationHook.MinimumDepth"/>, silence on a flow it has
/// nothing to say about, and findings reported as errors rather than thrown.
/// </summary>
/// <remarks>
/// A subclass builds the hook with <see cref="CreateHook"/> and, when the hook
/// can fail pre-flight, a hook and a flow it rejects with <see cref="Rejection"/>.
/// </remarks>
[LawsFor(typeof(IFlowValidationHook))]
public abstract class IFlowValidationHookLaws
{
  /// <summary>Build the hook under test. Called once per law.</summary>
  protected abstract IFlowValidationHook CreateHook();

  /// <summary>
  /// A hook and a flow it finds something wrong with, or <c>null</c> for a
  /// hook that never fails pre-flight (housekeeping). The hook is built
  /// here, not taken from <see cref="CreateHook"/>, because some hooks judge
  /// the environment they were built with as well as the flow.
  /// </summary>
  protected abstract (IFlowValidationHook Hook, BuiltFlow Flow)? Rejection();

  /// <summary>
  /// A flow of one plain C# step over memory items: nothing an extension's
  /// hook has an opinion on.
  /// </summary>
  protected static BuiltFlow PlainFlow() =>
    FlowBuilder.CreateFlow(
      "laws-plain",
      b =>
        b.AddStep<int, int>(
          "plain",
          x => x + 1,
          TestItems.Memory<int>("laws-plain-input"),
          TestItems.Memory<int>("laws-plain-output")
        )
    );

  /// <summary>
  /// The id is non-blank, has no whitespace (it's printed in diagnostics and
  /// matched on), and is the same for every instance of the hook.
  /// </summary>
  [Test]
  public void HookIdIsStableAndPrintableLaw()
  {
    var id = CreateHook().HookId;

    Assert.That(id, Is.Not.Null.And.Not.Empty);
    Assert.That(id.Any(char.IsWhiteSpace), Is.False, $"HookId '{id}' must not contain whitespace.");
    Assert.That(CreateHook().HookId, Is.EqualTo(id), "HookId must not change between instances.");
  }

  /// <summary>
  /// The minimum depth is a real level of the I/O ladder, at least
  /// <see cref="ValidationDepth.Hermetic"/>: a hook at <c>None</c> would run
  /// in a run that asked for no validation at all.
  /// </summary>
  [Test]
  public void MinimumDepthIsAValidationLevelLaw()
  {
    var depth = CreateHook().MinimumDepth;

    Assert.That(Enum.IsDefined(depth), Is.True, $"{depth} is not a ValidationDepth.");
    Assert.That(depth, Is.GreaterThanOrEqualTo(ValidationDepth.Hermetic));
  }

  /// <summary>A flow with nothing for the hook passes it.</summary>
  [Test]
  public async Task PassesAFlowWithNothingForItLaw()
  {
    var hook = CreateHook();
    var flow = PlainFlow();

    var verdict = await VerdictOf(() => hook.Validate(flow), hook.HookId);

    Assert.That(ErrorsOf(verdict), Is.Empty);
  }

  /// <summary>
  /// What the hook finds wrong comes back as errors in an invalid verdict,
  /// never as an exception or a failed effect, and each error has a message.
  /// </summary>
  [Test]
  public async Task ReportsFindingsAsErrorsLaw()
  {
    if (Rejection() is not var (hook, flow))
    {
      Assert.Pass("The hook never fails pre-flight.");
      return;
    }

    var verdict = await VerdictOf(() => hook.Validate(flow), hook.HookId);

    Assert.That(verdict.IsValid, Is.False, "The hook should reject the flow it was given.");
    Assert.That(
      ErrorsOf(verdict),
      Has.All.Matches<PreFlightError>(e => !string.IsNullOrWhiteSpace(e.Message))
    );
  }

  /// <summary>Validating the same flow twice gives the same verdict.</summary>
  [Test]
  public async Task VerdictIsRepeatableLaw()
  {
    var (hook, flow) = Rejection() ?? (CreateHook(), PlainFlow());

    var first = await VerdictOf(() => hook.Validate(flow), hook.HookId);
    var second = await VerdictOf(() => hook.Validate(flow), hook.HookId);

    Assert.That(second.IsValid, Is.EqualTo(first.IsValid));
    Assert.That(
      ErrorsOf(second).Select(e => e.Message),
      Is.EqualTo(ErrorsOf(first).Select(e => e.Message))
    );
  }
}
