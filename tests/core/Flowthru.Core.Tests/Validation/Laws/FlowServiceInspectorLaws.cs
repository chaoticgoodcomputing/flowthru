using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.Runtime;

namespace Flowthru.Core.Tests.Validation.Laws;

/// <summary>
/// Runs <see cref="IFlowServiceInspectorLaws{TService}"/> against a
/// reachability inspector of the shape a Flow Developer writes: no inspector
/// ships in <c>src/</c>, so this pins the contract the kit documents.
/// </summary>
[TestFixture]
public class ReachabilityInspectorLaws
  : IFlowServiceInspectorLaws<ReachabilityInspectorLaws.Endpoint>
{
  public sealed record Endpoint(string Name, bool Up);

  private sealed class ReachabilityInspector : IFlowServiceInspector<Endpoint>
  {
    public Task<InspectionResult> InspectAsync(
      Endpoint service,
      CancellationToken cancellationToken
    ) => Task.FromResult(Inspect.FailIf(!service.Up, $"{service.Name} is down", service.Name));
  }

  protected override IFlowServiceInspector<Endpoint> CreateInspector() =>
    new ReachabilityInspector();

  protected override Endpoint HealthyService() => new("primary", Up: true);

  protected override Endpoint? BrokenService() => new("primary", Up: false);
}
