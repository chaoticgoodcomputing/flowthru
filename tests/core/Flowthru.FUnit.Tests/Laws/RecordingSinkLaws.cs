using Flowthru.Prelude;
using Flowthru.Step.Testing;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;

namespace Flowthru.FUnit.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowSinkLaws{T}"/> against FUnit's
/// <see cref="RecordingSink{T}"/>: what it publishes is what it recorded,
/// once completed.
/// </summary>
[LawsSubject(typeof(RecordingSink<>))]
[TestFixture]
public class RecordingSinkLaws : IFlowSinkLaws<int>
{
  private readonly List<RecordingSink<int>> _sinks = [];

  [SetUp]
  public void ForgetSinks() => _sinks.Clear();

  protected override IFlowSink<int> CreateSink()
  {
    var sink = new RecordingSink<int>(batchSize: 3);
    _sinks.Add(sink);
    return sink;
  }

  protected override IReadOnlyList<int> SampleRows => [1, 2, 3, 4, 5, 6, 7];

  protected override Task<IReadOnlyList<int>> ReadPublishedAsync() =>
    Task.FromResult<IReadOnlyList<int>>(
      [.. _sinks.Where(s => s.Completed).SelectMany(s => s.Written)]
    );
}
