using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Core.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowResourceLaws"/> against a
/// <see cref="FlowResource{TScope}"/> made with <see cref="FlowResource.Make"/>
/// that holds a temporary directory for the run.
/// </summary>
[LawsSubject(typeof(FlowResource<>))]
[TestFixture]
public class FlowResourceLaws : IFlowResourceLaws
{
  protected override IFlowResource CreateResource() =>
    FlowResource.Make(
      acquire: FlowIO.Lift(
        () =>
          Directory
            .CreateDirectory(
              Path.Combine(Path.GetTempPath(), $"flowthru-resource-{Guid.NewGuid():N}")
            )
            .FullName
      ),
      release: (string dir, Flowthru.Validation.Runtime.RuntimeError? _) =>
        FlowIO.Lift(() =>
        {
          Directory.Delete(dir, recursive: true);
          return FlowUnit.Default;
        })
    );
}

/// <summary>Runs <see cref="IFlowResourceLaws"/> against <see cref="FlowResource.Empty"/>.</summary>
[LawsSubject(typeof(FlowResource<>))]
[TestFixture]
public class EmptyFlowResourceLaws : IFlowResourceLaws
{
  protected override IFlowResource CreateResource() => FlowResource.Empty;
}
