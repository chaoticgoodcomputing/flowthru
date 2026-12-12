using Flowthru.Misc.DataFrames.Tests.Fixtures;
using Flowthru.Tests.Kits;

namespace Flowthru.Misc.DataFrames.Tests.Laws;

/// <summary>
/// Runs <see cref="IFrameQueryProviderLaws"/> against the recording provider
/// the DataFrames tests use; no backend provider ships in <c>src/</c>.
/// </summary>
[TestFixture]
public class RecordingFrameQueryProviderLaws : IFrameQueryProviderLaws
{
  protected override IFrameQueryProvider CreateProvider() => new RecordingFrameQueryProvider();
}

/// <summary>Runs <see cref="IFrameWindowSpecLaws"/> against <see cref="FrameWindowSpec{TSource}"/>.</summary>
[LawsSubject(typeof(FrameWindowSpec<>))]
[TestFixture]
public class FrameWindowSpecLaws : IFrameWindowSpecLaws
{
  protected override IFrameWindowSpec Unwindowed() => FrameWindowSpec<Row>.Global;

  protected override IFrameWindowSpec PartitionedThenOrdered() =>
    FrameWindowSpec<Row>
      .PartitionBy(r => r.Department)
      .ThenPartitionBy(r => r.Age)
      .OrderBy(r => r.Salary)
      .OrderByDescending(r => r.Name);
}
