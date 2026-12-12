using Flowthru.Data.Quality;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.Core.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowSinkLaws{T}"/> against <see cref="CheckingSink{T}"/>
/// judging a row check every sample row passes, over an in-memory sink that
/// publishes on complete.
/// </summary>
[LawsSubject(typeof(CheckingSink<>))]
[TestFixture]
public class CheckingSinkLaws : IFlowSinkLaws<int>
{
  private readonly List<int> _published = [];

  [SetUp]
  public void ForgetPublished() => _published.Clear();

  protected override IFlowSink<int> CreateSink()
  {
    var checks = ItemChecks<IEnumerable<int>>
      .Empty.Add(
        new RowCheck<int>(
          condition: x => x >= 0,
          label: "row should not be negative",
          id: null,
          severity: CheckSeverity.Error,
          conditionSource: "x => x >= 0"
        )
      )
      .BeginStream("rows", _ => true);
    return new CheckingSink<int>(new PublishingSink(_published), checks, _ => { });
  }

  protected override IReadOnlyList<int> SampleRows => [1, 2, 3, 4, 5, 6, 7];

  protected override Task<IReadOnlyList<int>> ReadPublishedAsync() =>
    Task.FromResult<IReadOnlyList<int>>([.. _published]);

  /// <summary>Holds what it's given and publishes it on complete.</summary>
  private sealed class PublishingSink(List<int> published) : IFlowSink<int>
  {
    private readonly List<int> _pending = [];

    public int BatchSize => 3;

    public FlowIO<FlowUnit> Open() => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<int> batch) =>
      FlowIO.Lift(() =>
      {
        _pending.AddRange(batch);
        return FlowUnit.Default;
      });

    public FlowIO<FlowUnit> Complete() =>
      FlowIO.Lift(() =>
      {
        published.AddRange(_pending);
        _pending.Clear();
        return FlowUnit.Default;
      });

    public ValueTask DisposeAsync()
    {
      _pending.Clear();
      return ValueTask.CompletedTask;
    }
  }
}
