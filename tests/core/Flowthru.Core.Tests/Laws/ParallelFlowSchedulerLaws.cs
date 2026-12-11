using Flowthru.Flow;
using Flowthru.Tests.Kits.Flow;

namespace Flowthru.Core.Tests.Laws;

/// <summary>Runs <see cref="IFlowSchedulerLaws"/> against Core's <see cref="ParallelFlowScheduler"/>.</summary>
[TestFixture]
public class ParallelFlowSchedulerLaws : IFlowSchedulerLaws
{
  protected override IFlowScheduler CreateScheduler() => new ParallelFlowScheduler();
}
