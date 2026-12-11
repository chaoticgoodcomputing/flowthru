using Flowthru.Step.DuckDb;
using Flowthru.Step.DuckDb.Internal;

namespace Flowthru.Extensions.DuckDB.Tests.Laws;

/// <summary>Runs <see cref="IDuckDbEngineLaws"/> against the embedded <see cref="InProcessDuckDbEngine"/>.</summary>
[TestFixture]
[Category("DuckDB")]
public class InProcessDuckDbEngineLaws : IDuckDbEngineLaws
{
  protected override IDuckDbEngine CreateEngine() => new InProcessDuckDbEngine();
}
