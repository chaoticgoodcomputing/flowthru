using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Extensions.DuckDB.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Step.DuckDb;
using Flowthru.Step.DuckDb.Internal;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.DuckDb;
using Flowthru.Validation.Runtime;
using Flowthru.Validation.Runtime.DuckDb;
using SysIO = System.IO;

namespace Flowthru.Extensions.DuckDB.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowValidationHookLaws"/> against the hermetic SQL schema
/// hook; it rejects a transform whose SQL drops the output's columns.
/// </summary>
[LawsSubject(typeof(DuckDbTransformValidationHook))]
[TestFixture]
[Category("DuckDB")]
public class DuckDbTransformValidationHookLaws : IFlowValidationHookLaws
{
  // Never created: the hook is hermetic.
  private readonly string _root = SysIO.Path.Combine(
    SysIO.Path.GetTempPath(),
    $"flowthru-duckdb-hook-laws-{Guid.NewGuid():N}"
  );

  protected override IFlowValidationHook CreateHook() => new DuckDbTransformValidationHook();

  protected override (IFlowValidationHook Hook, BuiltFlow Flow)? Rejection() =>
    (
      CreateHook(),
      FlowBuilder.CreateFlow(
        "laws-duckdb",
        f =>
          f.AddDuckDbTransform(
            label: "bad_projection",
            input: Events("events").InPlace(),
            output: Events("projected").InPlace(),
            sql: "SELECT Id, 1 AS Extra FROM events",
            engine: new InProcessDuckDbEngine()
          )
      )
    );

  private IItem<IEnumerable<EventRow>> Events(string label) =>
    TestItems.Bind(
      Item.Of<IEnumerable<EventRow>>(label)
        .ByteAddressable()
        .Bind(b => b.Parquet().AtPath(SysIO.Path.Combine(_root, $"{label}.parquet")))
    );
}

/// <summary>Runs <see cref="IExtensionPreFlightErrorLaws"/> against every <see cref="DuckDbPreFlightError"/>.</summary>
[LawsSubject(typeof(DuckDbPreFlightError))]
[TestFixture]
[Category("DuckDB")]
public class DuckDbPreFlightErrorLaws : IExtensionPreFlightErrorLaws
{
  protected override IEnumerable<IExtensionPreFlightError> Variants =>
    [
      new DuckDbPreFlightError.SqlPreparationFailed("step", ["events"], "syntax error"),
      new DuckDbPreFlightError.SqlPreparationFailed("other", [], "unknown table"),
      new DuckDbPreFlightError.ResultSchemaMismatch("step", "out", "EventRow", "missing Id"),
      new DuckDbPreFlightError.InputSchemaUnsupported("step", "events", "Events", "nested column"),
      new DuckDbPreFlightError.EndpointNotParquet(
        "step",
        "input relation 'events'",
        "Events",
        new ByteEncoding.Csv()
      ),
      new DuckDbPreFlightError.EndpointNotParquet(
        "step",
        "output",
        "Report",
        new ByteEncoding.Opaque("excel")
      ),
    ];
}

/// <summary>Runs <see cref="IExtensionRuntimeErrorLaws"/> against every <see cref="DuckDbRuntimeError"/>.</summary>
[LawsSubject(typeof(DuckDbRuntimeError))]
[TestFixture]
[Category("DuckDB")]
public class DuckDbRuntimeErrorLaws : IExtensionRuntimeErrorLaws
{
  protected override IEnumerable<IExtensionRuntimeError> Variants =>
    [
      new DuckDbRuntimeError.RemoteBytesUnsupported(
        "events",
        new Uri("https://example.com/e.parquet")
      ),
      new DuckDbRuntimeError.EngineFailed("step", "out of memory"),
      new DuckDbRuntimeError.EngineFailed("other", "disk full"),
      new DuckDbRuntimeError.HttpfsUnavailable("step", "INSTALL httpfs failed"),
      new DuckDbRuntimeError.EndpointNotParquet(
        "step",
        "output",
        "Sorted",
        new ByteEncoding.Json()
      ),
    ];
}

/// <summary>
/// Runs <see cref="IServiceProfileContributorLaws"/> against the engine's
/// profile contributor, which speaks for the <see cref="IDuckDbEngine"/> service.
/// </summary>
[LawsSubject(typeof(DuckDbEngineProfileContributor))]
[TestFixture]
[Category("DuckDB")]
public class DuckDbEngineProfileContributorLaws : IServiceProfileContributorLaws
{
  protected override IServiceProfileContributor CreateContributor() =>
    new DuckDbEngineProfileContributor(new InProcessDuckDbEngine());

  protected override ServiceDependency OwnDependency() => ServiceDependency.Of<IDuckDbEngine>();
}
