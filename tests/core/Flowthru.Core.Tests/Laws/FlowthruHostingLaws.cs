using Flowthru.Hosting;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Laws;

/// <summary>Runs <see cref="IFlowthruServiceLaws"/> against Core's <see cref="FlowthruService"/>.</summary>
[LawsSubject(typeof(FlowthruService))]
[TestFixture]
public class FlowthruServiceLaws : IFlowthruServiceLaws
{
  protected override IServiceProvider CreateHost(Action<IFlowthruBuilder> configure) =>
    new ServiceCollection().AddFlowthru(configure).BuildServiceProvider();
}

/// <summary>
/// Runs <see cref="IFlowthruBuilderLaws"/> against Core's
/// <see cref="FlowthruServiceBuilder"/> and the registrations it returns.
/// </summary>
[LawsSubject(typeof(FlowthruServiceBuilder))]
[TestFixture]
public class FlowthruServiceBuilderLaws : IFlowthruBuilderLaws
{
  protected override IServiceProvider CreateHost(Action<IFlowthruBuilder> configure) =>
    new ServiceCollection().AddFlowthru(configure).BuildServiceProvider();
}
