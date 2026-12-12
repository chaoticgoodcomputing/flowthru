using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Validation.Laws;

/// <summary>
/// Runs <see cref="IFlowValidationHookLaws"/> against the staged-leftover
/// cleanup hook, which never fails pre-flight.
/// </summary>
[LawsSubject(typeof(StagedLeftoverCleanupHook))]
[TestFixture]
public class StagedLeftoverCleanupHookLaws : IFlowValidationHookLaws
{
  protected override IFlowValidationHook CreateHook() =>
    new StagedLeftoverCleanupHook(
      DateTimeOffset.MaxValue,
      Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance
    );

  protected override (IFlowValidationHook Hook, BuiltFlow Flow)? Rejection() => null;
}

/// <summary>
/// Runs <see cref="IRegistrationValidationHookLaws"/> against the hook
/// <see cref="IFlowthruBuilder.RegisterValidationHook(string, Func{IServiceProvider, FlowIO{Validated{PreFlightError, FlowUnit}}}, ValidationDepth)"/>
/// builds from a delegate, here one that needs a marker service registered.
/// </summary>
[LawsSubject(typeof(FlowthruServiceBuilder))]
[TestFixture]
public class FunctionRegistrationValidationHookLaws : IRegistrationValidationHookLaws
{
  private sealed class RequiredService;

  protected override IRegistrationValidationHook CreateHook()
  {
    FlowthruServiceBuilder? builder = null;
    new ServiceCollection().AddFlowthru(b =>
    {
      builder = (FlowthruServiceBuilder)b;
      b.RegisterValidationHook(
        "laws.required-service",
        services =>
          FlowIO.Pure(
            services.GetService<RequiredService>() is null
              ? Validated<PreFlightError, FlowUnit>.Fail(
                new PreFlightError.RegistrationCheckFailed(
                  HookId: "laws.required-service",
                  CheckMessage: "RequiredService is not registered",
                  Details: "Register it before AddFlowthru."
                )
              )
              : Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default)
          ),
        ValidationDepth.Hermetic
      );
    });
    return builder!.RegistrationHooks.Single();
  }

  protected override IServiceProvider ServicesItAccepts() =>
    new ServiceCollection().AddSingleton(new RequiredService()).BuildServiceProvider();

  protected override IServiceProvider? ServicesItRejects() =>
    new ServiceCollection().BuildServiceProvider();
}
