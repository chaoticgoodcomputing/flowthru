using Flowthru.Data.Schema;
using Flowthru.Prelude;
using Flowthru.Step.Python;
using Flowthru.Step.Python.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Flowthru.Extensions.Python.Tests;

/// <summary>
/// A step opts into Polars by annotating its parameters. These run a real worker to check
/// that every supported column type survives the round trip, and that a result which breaks
/// the C# schema fails by column name instead of reaching C#.
/// </summary>
[TestFixture]
[Category("Python")]
[Category("RequiresPython")]
public class PolarsStepIntegrationTests
{
  [FlowthruSchema]
  public partial record Wide
  {
    public required int Id { get; init; }
    public required long Big { get; init; }
    public required float Ratio { get; init; }
    public double? Score { get; init; }
    public required bool Flag { get; init; }
    public string? Name { get; init; }
    public required DateTime At { get; init; }
    public required DateTimeOffset Offset { get; init; }
    public required TimeSpan Took { get; init; }
    public required Guid Key { get; init; }
    public required decimal Amount { get; init; }
    public required IReadOnlyList<int> Tags { get; init; }
  }

  [FlowthruSchema]
  public partial record Row
  {
    public required int Id { get; init; }
  }

  [FlowthruSchema]
  public partial record Spaced
  {
    [SerializedLabel("not an identifier")]
    public required int Id { get; init; }
  }

  private const string Steps = """
    import pandas as pd
    import polars as pl
    from flowthru import step

    def _is(value, kind):
        assert isinstance(value, kind), type(value)

    @step(inputs=["Wide"], outputs=["Wide"])
    def eager(rows: pl.DataFrame) -> pl.DataFrame:
        _is(rows, pl.DataFrame)
        return rows

    @step(inputs=["Wide"], outputs=["Wide"])
    def lazy(rows: pl.LazyFrame) -> pl.LazyFrame:
        _is(rows, pl.LazyFrame)
        return rows

    @step(inputs=["Row", "Row"], outputs=["Row", "Row"])
    def mixed(a: pl.DataFrame, b: pd.DataFrame):
        _is(a, pl.DataFrame)
        _is(b, pd.DataFrame)
        return a, b

    @step(inputs=["Row"], outputs=["Row"])
    def unannotated(rows):
        _is(rows, pd.DataFrame)
        return rows

    @step(inputs=["Row"], outputs=["Row"])
    def chunked(rows: pl.DataFrame):
        return pl.concat([rows, rows, rows], rechunk=False)

    @step(inputs=["Row"], outputs=["Row"])
    def nothing(rows: pl.DataFrame):
        return rows.clear()

    @step(inputs=["Row"], outputs=["Row"])
    def missing(rows: pl.DataFrame):
        return rows.rename({"Id": "Identifier"})

    @step(inputs=["Row"], outputs=["Row"])
    def overflow(rows: pl.DataFrame):
        return rows.select(pl.lit(2**40).alias("Id"))

    @step(inputs=["Row"], outputs=["Row"])
    def nulls(rows: pl.DataFrame):
        return rows.select(pl.lit(None, dtype=pl.Int32).alias("Id"))
    """;

  private const string AnnotatedSteps = """
    from __future__ import annotations
    from typing import TYPE_CHECKING
    import polars as pl
    from flowthru import step
    from flowthru_schemas import frames, records
    from flowthru_schemas.frames import Row as Renamed
    if TYPE_CHECKING:
        from flowthru_schemas.frames import Wide

    @step()
    def many(a: Renamed, b: records.Row, c: frames.Spaced, sep: str = ",") -> tuple[frames.Row, bytes]:
        return a, b""

    @step(outputs=None)
    def sink(a: frames.Row):
        pass

    @step()
    def bare(a) -> frames.Row:
        return a

    @step()
    def no_return(a: frames.Row):
        return a

    @step()
    def unresolved(a: Wide) -> frames.Row:
        return a
    """;

  private HermeticVenv _venv = null!;
  private SubprocessPythonExecutor _executor = null!;

  [OneTimeSetUp]
  public void Provision()
  {
    _venv = PythonHermeticVenv.Provision(
      "flowthru-polars",
      "pandas>=2.0.0",
      "polars>=1.30.0",
      "pyarrow>=18.0.0"
    );
    File.WriteAllText(Path.Combine(_venv.TempProjectDir, "polars_steps.py"), Steps);
    File.WriteAllText(Path.Combine(_venv.TempProjectDir, "annotated_steps.py"), AnnotatedSteps);
    var schemas = Directory.CreateDirectory(Path.Combine(_venv.TempProjectDir, "flowthru_schemas"));
    Type[] types = [typeof(Row), typeof(Spaced), typeof(Wide)];
    File.WriteAllText(Path.Combine(schemas.FullName, "__init__.py"), "");
    File.WriteAllText(
      Path.Combine(schemas.FullName, "frames.py"),
      PythonSchemaExporter.RenderFrames(types, [])
    );
    File.WriteAllText(
      Path.Combine(schemas.FullName, "records.py"),
      PythonSchemaExporter.RenderRecords(types)
    );
    _executor = new SubprocessPythonExecutor(
      Options.Create(
        new PythonRuntimeOptions
        {
          VenvPath = _venv.VenvPath,
          ModuleSearchPaths = [_venv.TempProjectDir],
        }
      ),
      new EmptyFlattener(),
      new DirectPythonLauncher(),
      NullLogger.Instance
    );
  }

  [OneTimeTearDown]
  public void Teardown()
  {
    _executor?.Dispose();
    if (_venv is not null)
      PythonHermeticVenv.TryDelete(_venv.TempProjectDir);
  }

  [TestCase("eager")]
  [TestCase("lazy")]
  public async Task EveryColumnType_RoundTrips(string function)
  {
    var rows = new[]
    {
      new Wide
      {
        Id = 1,
        Big = 1L << 40,
        Ratio = 0.5f,
        Score = null,
        Flag = true,
        Name = "α",
        At = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        Offset = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero),
        Took = TimeSpan.FromMilliseconds(1234),
        Key = Guid.Parse("11111111-2222-3333-4444-555555555555"),
        Amount = 1234.5678m,
        Tags = [1, 2],
      },
      new Wide
      {
        Id = 2,
        Big = -1,
        Ratio = -2f,
        Score = 1.5,
        Flag = false,
        Name = null,
        At = new DateTime(1999, 12, 31, 0, 0, 0, DateTimeKind.Utc),
        Offset = new DateTimeOffset(1999, 12, 31, 0, 0, 0, TimeSpan.Zero),
        Took = TimeSpan.Zero,
        Key = Guid.Empty,
        Amount = -0.01m,
        Tags = [],
      },
    };

    var output = (await Run<IEnumerable<Wide>, IEnumerable<Wide>>(function, rows)).ToList();

    Assert.That(output, Has.Count.EqualTo(2));
    for (var i = 0; i < rows.Length; i++)
    {
      Assert.That(output[i].Tags, Is.EqualTo(rows[i].Tags));
      Assert.That(output[i] with { Tags = rows[i].Tags }, Is.EqualTo(rows[i]));
    }
  }

  [Test]
  public async Task EachParameter_GetsTheLibraryItsAnnotationNames()
  {
    var output = await Run<
      (IEnumerable<Row>, IEnumerable<Row>),
      (IEnumerable<Row>, IEnumerable<Row>)
    >("mixed", (Rows(1), Rows(2)));
    Assert.That(output.Item1.Single().Id, Is.EqualTo(1));
    Assert.That(output.Item2.Single().Id, Is.EqualTo(2));
  }

  [Test]
  public async Task NoAnnotation_StaysPandas() =>
    Assert.That((await Table("unannotated", 7)).Single().Id, Is.EqualTo(7));

  [Test]
  public async Task MultiChunkResult_KeepsEveryRow() =>
    Assert.That(
      (await Table("chunked", 1, 2)).Select(r => r.Id),
      Is.EqualTo(new[] { 1, 2, 1, 2, 1, 2 })
    );

  [Test]
  public async Task EmptyResult_IsAnEmptyTable() =>
    Assert.That(await Table("nothing", 1), Is.Empty);

  [TestCase("missing", "missing column(s) ['Id']")]
  [TestCase("overflow", "Cannot convert column 'Id'")]
  [TestCase("nulls", "Column 'Id' contains 1 null(s)")]
  public async Task ResultThatBreaksTheSchema_FailsNamingTheColumn(string function, string expected)
  {
    var result = await _executor
      .Invoke<IEnumerable<Row>, IEnumerable<Row>>("polars_steps", function, Rows(1))
      .Run();
    Assert.That(result, Is.InstanceOf<EffResult<IEnumerable<Row>>.Failure>());
    var failure = (EffResult<IEnumerable<Row>>.Failure)result;
    Assert.That(failure.Error.Message, Does.Contain(expected));
  }

  [Test]
  public async Task OmittedSchemaNames_ComeFromTheAnnotations()
  {
    var many = await Validate("many");
    Assert.That(many.Inputs, Is.EqualTo(new[] { "Row", "Row", "Spaced" }));
    Assert.That(many.Outputs, Is.EqualTo(new[] { "Row", "bytes" }));

    var sink = await Validate("sink");
    Assert.That(sink.Inputs, Is.EqualTo(new[] { "Row" }));
    Assert.That(sink.Outputs, Is.Empty);
  }

  [TestCase("bare", "parameter 'a' has no type annotation")]
  [TestCase("no_return", "it has no return annotation")]
  [TestCase("unresolved", "name 'Wide' is not defined")]
  public async Task SchemaNamedNowhere_FailsPreFlightSayingWhy(string function, string expected)
  {
    var result = await _executor.ValidateStep("annotated_steps", function).Run();
    Assert.That(
      ((EffResult<PythonStepMetadata>.Failure)result).Error.Message,
      Does.Contain(expected)
    );
  }

  private async Task<PythonStepMetadata> Validate(string function)
  {
    var result = await _executor.ValidateStep("annotated_steps", function).Run();
    if (result is EffResult<PythonStepMetadata>.Failure failure)
      Assert.Fail(failure.Error.Message);
    return ((EffResult<PythonStepMetadata>.Success)result).Value;
  }

  private static Row[] Rows(params int[] ids) => ids.Select(id => new Row { Id = id }).ToArray();

  private Task<IEnumerable<Row>> Table(string function, params int[] ids) =>
    Run<IEnumerable<Row>, IEnumerable<Row>>(function, Rows(ids));

  private async Task<TOut> Run<TIn, TOut>(string function, TIn input)
    where TIn : notnull
  {
    var result = await _executor.Invoke<TIn, TOut>("polars_steps", function, input).Run();
    if (result is EffResult<TOut>.Failure failure)
      Assert.Fail(failure.Error.Message);
    return ((EffResult<TOut>.Success)result).Value;
  }

  private sealed class EmptyFlattener : IPythonConfigurationFlattener
  {
    public IReadOnlyDictionary<string, string> Flatten() => new Dictionary<string, string>();
  }
}
