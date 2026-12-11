using Flowthru.Flow;
using Flowthru.Validation.PreFlight;
using static Flowthru.Tests.Kits.Validation.PreFlightVerdicts;

namespace Flowthru.Tests.Kits.Validation;

/// <summary>
/// Laws every <see cref="IRegistrationValidationHook"/> must satisfy: a
/// stable, printable <see cref="IRegistrationValidationHook.HookId"/>, a real
/// <see cref="IRegistrationValidationHook.MinimumDepth"/>, a pass on services
/// it is satisfied with, and findings reported as errors rather than thrown.
/// </summary>
/// <remarks>
/// A subclass builds the hook with <see cref="CreateHook"/>, the services it
/// accepts with <see cref="ServicesItAccepts"/>, and, when the hook can fail,
/// services it rejects with <see cref="ServicesItRejects"/>.
/// </remarks>
[LawsFor(typeof(IRegistrationValidationHook))]
public abstract class IRegistrationValidationHookLaws
{
  /// <summary>Build the hook under test. Called once per law.</summary>
  protected abstract IRegistrationValidationHook CreateHook();

  /// <summary>Services the hook is satisfied with.</summary>
  protected abstract IServiceProvider ServicesItAccepts();

  /// <summary>Services the hook finds something wrong with, or <c>null</c> when it never fails.</summary>
  protected abstract IServiceProvider? ServicesItRejects();

  /// <summary>The id is non-blank, has no whitespace, and is the same for every instance.</summary>
  [Test]
  public void HookIdIsStableAndPrintableLaw()
  {
    var id = CreateHook().HookId;

    Assert.That(id, Is.Not.Null.And.Not.Empty);
    Assert.That(id.Any(char.IsWhiteSpace), Is.False, $"HookId '{id}' must not contain whitespace.");
    Assert.That(CreateHook().HookId, Is.EqualTo(id), "HookId must not change between instances.");
  }

  /// <summary>The minimum depth is a real level, at least <see cref="ValidationDepth.Hermetic"/>.</summary>
  [Test]
  public void MinimumDepthIsAValidationLevelLaw()
  {
    var depth = CreateHook().MinimumDepth;

    Assert.That(Enum.IsDefined(depth), Is.True, $"{depth} is not a ValidationDepth.");
    Assert.That(depth, Is.GreaterThanOrEqualTo(ValidationDepth.Hermetic));
  }

  /// <summary>Services the hook is satisfied with pass it.</summary>
  [Test]
  public async Task PassesServicesItAcceptsLaw()
  {
    var hook = CreateHook();
    var services = ServicesItAccepts();

    var verdict = await VerdictOf(() => hook.Validate(services), hook.HookId);

    Assert.That(ErrorsOf(verdict), Is.Empty);
  }

  /// <summary>
  /// What the hook finds wrong comes back as errors in an invalid verdict,
  /// never as an exception or a failed effect, and each error has a message.
  /// </summary>
  [Test]
  public async Task ReportsFindingsAsErrorsLaw()
  {
    if (ServicesItRejects() is not { } services)
    {
      Assert.Pass("The hook never fails.");
      return;
    }
    var hook = CreateHook();

    var verdict = await VerdictOf(() => hook.Validate(services), hook.HookId);

    Assert.That(verdict.IsValid, Is.False, "The hook should reject the services it was given.");
    Assert.That(
      ErrorsOf(verdict),
      Has.All.Matches<PreFlightError>(e => !string.IsNullOrWhiteSpace(e.Message))
    );
  }
}
