using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.DuckDB.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Step;
using Flowthru.Step.DuckDb;
using Flowthru.Step.DuckDb.Internal;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Step;

namespace Flowthru.Extensions.DuckDB.Tests.Laws;

/// <summary>
/// Runs <see cref="IStepNodeLaws"/> against <see cref="DuckDbTransformStep{TOut}"/>,
/// sorting a Parquet file into another on an in-process engine.
/// </summary>
[LawsSubject(typeof(DuckDbTransformStep<>))]
[TestFixture]
public class DuckDbTransformStepLaws : IStepNodeLaws
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-duckdb-laws-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  private IItem<IEnumerable<EventRow>> Events() =>
    TestItems.Bind(
      Item.Of<IEnumerable<EventRow>>("events")
        .ByteAddressable()
        .Bind(b => b.Parquet().AtPath(Path.Combine(_root, "events.parquet")))
    );

  protected override IStepNode CreateStep() =>
    FlowBuilder
      .CreateFlow(
        "laws",
        f =>
          f.AddDuckDbTransform(
            label: "sort_events",
            input: Events().InPlace(),
            output: TestItems
              .Bind(
                Item.Of<IEnumerable<EventRow>>("sorted")
                  .ByteAddressable()
                  .Bind(b => b.Parquet().AtPath(Path.Combine(_root, "sorted.parquet")))
              )
              .InPlace(),
            sql: "SELECT * FROM events ORDER BY Id",
            engine: new InProcessDuckDbEngine()
          )
      )
      .Steps.Single();

  protected override async Task PrepareInputs(IStepNode step) =>
    await Ok(
      Events()
        .Save(
          [
            new EventRow
            {
              Id = 2,
              Country = "NZ",
              OccurredAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
              Value = 20.0,
            },
            new EventRow
            {
              Id = 1,
              Country = "AU",
              OccurredAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
              Value = 10.0,
            },
          ]
        )
    );
}
