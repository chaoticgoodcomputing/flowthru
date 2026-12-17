using System.Text.Json;
using System.Text.Json.Nodes;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Step.Python.Internal;

namespace Flowthru.Extensions.Python.Tests;

/// <summary>
/// How a record a Python step returns as a <c>dict</c> becomes a C# record:
/// its keys may be serialized labels or property names, and a key that is
/// neither fails the step instead of being dropped. No subprocess is spawned.
/// </summary>
[TestFixture]
[Category("Python")]
public class RecordDecodingTests
{
  [FlowthruSchema]
  public partial record Report
  {
    [SerializedLabel("accuracy")]
    public double Accuracy { get; init; }

    [SerializedLabel("total_samples")]
    public int TotalSamples { get; init; }
  }

  [FlowthruSchema]
  public partial record StrictReport
  {
    [SerializedLabel("total_samples")]
    public required int TotalSamples { get; init; }
  }

  [FlowthruSchema]
  public partial record Summary
  {
    [SerializedLabel("best_report")]
    public Report? Best { get; init; }

    [SerializedLabel("all_reports")]
    public IReadOnlyList<Report> All { get; init; } = [];

    [SerializedLabel("by_name")]
    public IReadOnlyDictionary<string, Report> ByName { get; init; } =
      new Dictionary<string, Report>();
  }

  // One property's label is the other property's name.
  [FlowthruSchema]
  public partial record Swapped
  {
    [SerializedLabel("Second")]
    public int First { get; init; }

    [SerializedLabel("third")]
    public int Second { get; init; }
  }

  private static T Decode<T>(string json) =>
    SubprocessPythonExecutor.DecodeValue<T>(json, typeof(T), "scalar");

  private static readonly Report Expected = new() { Accuracy = 0.9, TotalSamples = 30 };

  [TestCase("""{"accuracy": 0.9, "total_samples": 30}""", TestName = "Labels")]
  [TestCase("""{"Accuracy": 0.9, "TotalSamples": 30}""", TestName = "PropertyNames")]
  [TestCase("""{"accuracy": 0.9, "TotalSamples": 30}""", TestName = "LabelsAndPropertyNames")]
  public void Record_DecodesFrom(string json) =>
    Assert.That(Decode<Report>(json), Is.EqualTo(Expected));

  [Test]
  public void UnknownKey_FailsNamingTheKeyAndWhatIsAccepted()
  {
    var error = Assert.Throws<JsonException>(
      () => Decode<Report>("""{"accuracy": 0.9, "total_smaples": 30}""")
    );
    Assert.That(error!.Message, Does.Contain("'total_smaples'"));
    Assert.That(error.Message, Does.Contain(nameof(Report)));
    Assert.That(error.Message, Does.Contain("total_samples"));
  }

  [Test]
  public void LabelAndPropertyNameOfOneProperty_Fails() =>
    Assert.That(
      () => Decode<Report>("""{"accuracy": 0.9, "Accuracy": 0.1}"""),
      Throws.TypeOf<JsonException>().With.Message.Contains("'Accuracy'")
    );

  [Test]
  public void MissingRequiredProperty_Fails() =>
    Assert.That(
      () => Decode<StrictReport>("{}"),
      Throws.TypeOf<JsonException>().With.Message.Contains("TotalSamples")
    );

  [Test]
  public void LabelThatIsAnotherPropertysName_MeansTheLabelledProperty()
  {
    var swapped = Decode<Swapped>("""{"Second": 1, "third": 2}""");
    Assert.That((swapped.First, swapped.Second), Is.EqualTo((1, 2)));
  }

  [Test]
  public void NestedRecords_DecodeFromLabels()
  {
    const string report = """{"accuracy": 0.9, "total_samples": 30}""";
    var summary = Decode<Summary>(
      $$"""{"best_report": {{report}}, "all_reports": [{{report}}], "by_name": { "any key": {{report}} } }"""
    );
    Assert.That(summary.Best, Is.EqualTo(Expected));
    Assert.That(summary.All, Is.EqualTo(new[] { Expected }));
    Assert.That(summary.ByName["any key"], Is.EqualTo(Expected));
  }

  [Test]
  public void UnknownKeyInNestedRecord_FailsNamingItsPath() =>
    Assert.That(
      () => Decode<Summary>("""{"all_reports": [{"acuracy": 0.9}]}"""),
      Throws.TypeOf<JsonException>().With.Message.Contains("$.all_reports[0]")
    );

  [Test]
  public void RecordInTuple_DecodesFromLabels()
  {
    var payload = new JsonArray(
      new JsonObject { ["kind"] = "scalar", ["value"] = "7" },
      new JsonObject
      {
        ["kind"] = "scalar",
        ["value"] = """{"accuracy": 0.9, "total_samples": 30}""",
      }
    ).ToJsonString();

    var (count, report) = SubprocessPythonExecutor.DecodeValue<(int, Report)>(
      payload,
      typeof((int, Report)),
      "multi"
    );
    Assert.That(count, Is.EqualTo(7));
    Assert.That(report, Is.EqualTo(Expected));
  }

  [Test]
  public void RecordInDirectory_DecodesFromLabels()
  {
    var payload = new JsonObject
    {
      ["inner_kind"] = "scalar",
      ["entries"] = new JsonObject { ["a"] = """{"accuracy": 0.9, "total_samples": 30}""" },
    }.ToJsonString();

    var reports = SubprocessPythonExecutor.DecodeValue<DirectoryOf<Report>>(
      payload,
      typeof(DirectoryOf<Report>),
      "directory"
    );
    Assert.That(reports["a"], Is.EqualTo(Expected));
  }

  // Steps receive records by property name, so a dict passed through unchanged
  // must come back as the same record.
  [Test]
  public void RecordPassedToPythonAndBack_IsUnchanged()
  {
    var encoded = SubprocessPythonExecutor.EncodeValue(
      Expected,
      typeof(Report),
      "scalar",
      transitDir: "",
      filePrefix: "input"
    );
    Assert.That(encoded, Does.Contain("\"TotalSamples\""));
    Assert.That(Decode<Report>(encoded), Is.EqualTo(Expected));
  }
}
