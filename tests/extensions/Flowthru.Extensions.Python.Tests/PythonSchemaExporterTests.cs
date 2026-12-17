using System.Text.Json.Serialization;
using Flowthru.Data.Schema;
using Flowthru.Step.Python.Internal;

namespace Flowthru.Extensions.Python.Tests;

/// <summary>
/// The generated Python must name columns and keys exactly as the worker's two wire formats
/// do: <c>[SerializedLabel]</c> for tables, <c>System.Text.Json</c> names for records.
/// </summary>
[TestFixture]
public class PythonSchemaExporterTests
{
  public enum Grade
  {
    Low,
    High,
  }

  [FlowthruSchema]
  public partial record Labelled
  {
    [SerializedLabel("shuttle_id")]
    public required int ShuttleId { get; init; }

    [JsonPropertyName("seen")]
    public required DateTime SeenAt { get; init; }
    public double? Score { get; init; }
    public string? Note { get; init; }
    public required Grade Grade { get; init; }
  }

  [FlowthruSchema]
  public partial record WithList
  {
    public required int Id { get; init; }
    public required IReadOnlyList<double> Weights { get; init; }
    public required Labelled Nested { get; init; }
  }

  [FlowthruSchema]
  public partial record WithDecimal
  {
    public required decimal Amount { get; init; }
  }

  [FlowthruSchema]
  public partial record AwkwardNames
  {
    [SerializedLabel("total price")]
    [JsonPropertyName("total price")]
    public required int Price { get; init; }
  }

  [Test]
  public void Frames_NameColumnsBySerializedLabel_WithArrowDerivedTypes()
  {
    var notices = new List<string>();
    var python = PythonSchemaExporter.RenderFrames([typeof(Labelled)], notices);

    Assert.That(
      python,
      Does.Contain(
        "class _Labelled:\n"
          + "    shuttle_id: pl.Int32\n"
          + "    SeenAt: pl.Datetime\n"
          + "    Score: pl.Float64\n"
          + "    Note: pl.String\n"
          + "    Grade: pl.String\n"
      )
    );
    Assert.That(python, Does.Contain("Labelled = Annotated[pl.DataFrame, _Labelled]"));
    Assert.That(notices, Is.Empty);
  }

  [Test]
  public void Records_NameKeysAsJson_AndMarkNullables()
  {
    var python = PythonSchemaExporter.RenderRecords([typeof(Labelled), typeof(WithList)]);

    Assert.That(
      python,
      Does.Contain(
        "class Labelled(TypedDict):\n"
          + "    ShuttleId: int\n"
          + "    seen: str\n"
          + "    Score: float | None\n"
          + "    Note: str | None\n"
          + "    Grade: int\n"
      )
    );
    Assert.That(python, Does.Contain("    Weights: list[float]\n    Nested: Labelled\n"));
  }

  [Test]
  public void Frames_ColumnPyreflyCannotRead_IsReportedByName()
  {
    var notices = new List<string>();
    PythonSchemaExporter.RenderFrames([typeof(WithDecimal)], notices);

    Assert.That(notices, Has.Count.EqualTo(1));
    Assert.That(notices[0], Does.Contain("WithDecimal").And.Contain("Amount"));
  }

  [Test]
  public void Frames_TypeWithNoArrowForm_IsLeftOutWithoutFailing()
  {
    var notices = new List<string>();
    var python = PythonSchemaExporter.RenderFrames([typeof(WithList), typeof(Labelled)], notices);

    Assert.That(python, Does.Not.Contain("class _WithList"));
    Assert.That(python, Does.Contain("class _Labelled"));
  }

  [Test]
  public void NamesThatAreNotIdentifiers_StillProduceValidPython()
  {
    var notices = new List<string>();
    var frames = PythonSchemaExporter.RenderFrames([typeof(AwkwardNames)], notices);
    var records = PythonSchemaExporter.RenderRecords([typeof(AwkwardNames)]);

    Assert.That(frames, Does.Contain("AwkwardNames = Annotated[pl.DataFrame, \"AwkwardNames\"]\n"));
    Assert.That(notices, Has.Count.EqualTo(1));
    Assert.That(records, Does.Contain("\"total price\": \"int\","));
  }
}
