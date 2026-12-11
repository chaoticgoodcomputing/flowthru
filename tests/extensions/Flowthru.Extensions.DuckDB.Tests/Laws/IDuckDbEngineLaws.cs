using Flowthru.Data.Storage;
using Flowthru.Prelude;
using Flowthru.Step.DuckDb;
using Flowthru.Tests.Kits;
using Flowthru.Validation.Runtime;
using SysIO = System.IO;

namespace Flowthru.Extensions.DuckDB.Tests.Laws;

/// <summary>
/// Laws every <see cref="IDuckDbEngine"/> must satisfy: a positive
/// <see cref="IDuckDbEngine.MaxConcurrency"/> the scheduler can gate on, a
/// stable <see cref="IDuckDbEngine.EngineVersion"/> for cache identity, and a
/// <see cref="IDuckDbEngine.ExecuteTransform"/> that writes the SQL's result
/// where it's told, reads relations from where they're bound, runs nothing
/// until its effect runs, and reports every failure as a value.
/// </summary>
/// <remarks>
/// The laws write Parquet under a fresh local directory per test, using SQL
/// that needs no input file of its own.
/// </remarks>
[LawsFor(typeof(IDuckDbEngine))]
public abstract class IDuckDbEngineLaws
{
  /// <summary>Build the engine under test.</summary>
  protected abstract IDuckDbEngine CreateEngine();

  private string _root = null!;

  [SetUp]
  public void CreateRoot()
  {
    _root = SysIO.Path.Combine(
      SysIO.Path.GetTempPath(),
      $"flowthru-duckdb-laws-{Guid.NewGuid():N}"
    );
    SysIO.Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void DeleteRoot()
  {
    if (SysIO.Directory.Exists(_root))
      SysIO.Directory.Delete(_root, recursive: true);
  }

  private ByteLocation.LocalFile At(string name) => new(SysIO.Path.Combine(_root, name));

  private static readonly DuckDbExpectedColumn[] IdColumn = [new("Id", typeof(long), false)];

  private static DuckDbTransformRequest Request(
    string sql,
    ByteLocation output,
    IReadOnlyList<DuckDbBoundRelation>? relations = null,
    IReadOnlyList<DuckDbExpectedColumn>? expected = null
  ) =>
    new("laws", relations ?? [], sql, output, expected ?? IdColumn, DuckDbTransformOptions.Default);

  private static async Task<DuckDbTransformResult> Ok(FlowIO<DuckDbTransformResult> io)
  {
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<DuckDbTransformResult>.Success>(),
      () => $"Expected success, got {result}."
    );
    return ((EffResult<DuckDbTransformResult>.Success)result).Value;
  }

  private static async Task<RuntimeError> Failed(Func<FlowIO<DuckDbTransformResult>> transform)
  {
    FlowIO<DuckDbTransformResult> io = null!;
    Assert.That(() => io = transform(), Throws.Nothing, "Building the transform must not throw.");
    var result = await io.Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<DuckDbTransformResult>.Failure>(),
      () => $"Expected a failure, got {result}."
    );
    return ((EffResult<DuckDbTransformResult>.Failure)result).Error;
  }

  /// <summary>The engine runs at least one transform at a time.</summary>
  [Test]
  public void MaxConcurrencyIsPositiveLaw() =>
    Assert.That(CreateEngine().MaxConcurrency, Is.GreaterThanOrEqualTo(1));

  /// <summary>The version is non-blank and the same on every read and every instance.</summary>
  [Test]
  public void EngineVersionIsStableLaw()
  {
    var engine = CreateEngine();
    var version = engine.EngineVersion;

    Assert.That(version, Is.Not.Null.And.Not.Empty);
    Assert.That(engine.EngineVersion, Is.EqualTo(version));
    Assert.That(CreateEngine().EngineVersion, Is.EqualTo(version));
  }

  /// <summary>Nothing is written until the returned effect runs.</summary>
  [Test]
  public void NothingRunsUntilTheEffectRunsLaw()
  {
    var output = At("lazy.parquet");

    _ = CreateEngine().ExecuteTransform(Request("SELECT 1::BIGINT AS Id", output));

    Assert.That(SysIO.File.Exists(output.Path), Is.False);
  }

  /// <summary>The SQL's result is written to the output location, and its rows are counted.</summary>
  [Test]
  public async Task WritesTheResultLaw()
  {
    var output = At("out.parquet");

    var result = await Ok(
      CreateEngine().ExecuteTransform(Request("SELECT * FROM range(3) t(Id)", output))
    );

    Assert.That(result.RowsCopied, Is.EqualTo(3));
    Assert.That(result.ResultColumns.Select(c => c.Name), Is.EqualTo(new[] { "Id" }));
    Assert.That(SysIO.File.Exists(output.Path), Is.True);
  }

  /// <summary>A relation reads the bytes it is bound to: one transform's output feeds the next.</summary>
  [Test]
  public async Task RelationsReadTheirBoundBytesLaw()
  {
    var engine = CreateEngine();
    var first = At("first.parquet");
    await Ok(engine.ExecuteTransform(Request("SELECT * FROM range(5) t(Id)", first)));

    var result = await Ok(
      engine.ExecuteTransform(
        Request("SELECT Id FROM src WHERE Id >= 3", At("second.parquet"), [new("src", first)])
      )
    );

    Assert.That(result.RowsCopied, Is.EqualTo(2));
  }

  /// <summary>A result that doesn't match the expected columns fails as a schema mismatch.</summary>
  [Test]
  public async Task SchemaMismatchFailsAsAValueLaw()
  {
    var output = At("mismatch.parquet");

    var error = await Failed(
      () => CreateEngine().ExecuteTransform(Request("SELECT 1::BIGINT AS Other", output))
    );

    Assert.That(error, Is.InstanceOf<RuntimeError.SchemaMismatch>());
  }

  /// <summary>SQL the engine can't run fails as a value, not an exception.</summary>
  [Test]
  public async Task BrokenSqlFailsAsAValueLaw()
  {
    var error = await Failed(
      () => CreateEngine().ExecuteTransform(Request("SELEC nonsense", At("broken.parquet")))
    );

    Assert.That(error.Message, Is.Not.Null.And.Not.Empty);
  }
}
