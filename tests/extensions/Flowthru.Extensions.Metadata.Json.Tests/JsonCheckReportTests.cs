using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Diagnostics;
using Flowthru.Diagnostics.Json;
using Flowthru.Flow;
using Flowthru.Validation.Runtime;
using SysIO = System.IO;

namespace Flowthru.Extensions.Metadata.Json.Tests;

/// <summary>
/// ADR 0012: the JSON metadata reports each item's pre-flight checks, built-in
/// checks like any other, and each resource's checks once with the items they
/// affect.
/// </summary>
[TestFixture]
[Category("Metadata.Json")]
public class JsonCheckReportTests
{
  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = SysIO.Path.Combine(
      SysIO.Path.GetTempPath(),
      $"flowthru-json-checks-{Guid.NewGuid():N}"
    );
    SysIO.Directory.CreateDirectory(_root);
  }

  [TearDown]
  public void TearDown()
  {
    if (SysIO.Directory.Exists(_root))
      SysIO.Directory.Delete(_root, recursive: true);
  }

  private sealed class Warehouse;

  [Test]
  public async Task CheckReports_AppearOnTheirItems_AndResourcesOnceEach()
  {
    var input = ItemFactory.Singleton.Memory<int>("Orders");
    var output = ItemFactory.Singleton.Memory<int>("Copy");
    var flow = FlowBuilder.CreateFlow(
      "checks",
      b => b.AddStep<int, int>("copy", x => x, input, output)
    );
    var context = FlowMetadataContext.Unsliced(flow) with
    {
      CheckReports =
      [
        new ItemReport(
          "Orders",
          [
            Result(BuiltinChecks.ShouldExist, CheckOutcome.Passed, null),
            Result("orders should be positive", CheckOutcome.Failed, "the value fails"),
          ]
        ),
      ],
      ResourceReports =
      [
        new ResourceReport(
          ServiceDependency.Of<Warehouse>(),
          [Result("warehouse should be reachable", CheckOutcome.Passed, null)],
          ["Orders"]
        ),
      ],
    };
    var provider = new JsonMetadataProviderBuilder()
      .WithOutputDirectory(_root)
      .WithFilenameTemplate("dag")
      .Build();

    await ((IMetadataProvider)provider).Emit(context).Run();

    using var document = JsonDocument.Parse(
      SysIO.File.ReadAllText(SysIO.Path.Combine(_root, "dag.json"))
    );
    var items = document.RootElement.GetProperty("catalogItems").EnumerateArray().ToList();
    var orders = items.Single(i => i.GetProperty("label").GetString() == "Orders");
    Assert.That(
      Normalize(orders.GetProperty("checks").GetRawText()),
      Is.EqualTo(
        Normalize(
          """
          [
            {"id":"should-exist","label":"should exist","severity":"error","outcome":"passed"},
            {"id":"orders-should-be-positive","label":"orders should be positive","severity":"error","outcome":"failed","detail":"the value fails"}
          ]
          """
        )
      )
    );
    var copy = items.Single(i => i.GetProperty("label").GetString() == "Copy");
    Assert.That(copy.TryGetProperty("checks", out _), Is.False);
    Assert.That(
      Normalize(document.RootElement.GetProperty("resources").GetRawText()),
      Is.EqualTo(
        Normalize(
          """
          [
            {
              "resource":"Warehouse",
              "affectedItems":["Orders"],
              "checks":[{"id":"warehouse-should-be-reachable","label":"warehouse should be reachable","severity":"error","outcome":"passed"}]
            }
          ]
          """
        )
      )
    );
  }

  [Test]
  public async Task RunMetadata_ReportsEachObservedValue()
  {
    var input = ItemFactory.Singleton.Memory<int>("Orders");
    var output = ItemFactory.Singleton.Memory<int>("Copy");
    var flow = FlowBuilder.CreateFlow(
      "observed",
      b => b.AddStep<int, int>("copy", x => x, input, output)
    );
    var recordedAt = new DateTimeOffset(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);
    var result = new FlowResult([]) with
    {
      Observations =
      [
        new ObservationResult("Orders", "mean-total", "mean total", 0.76m, "0.76", recordedAt),
        new ObservationResult(
          "Orders",
          "totals-by-region",
          "totals by region",
          null,
          """{"north":2}""",
          recordedAt
        )
        {
          Reused = true,
        },
      ],
    };
    var provider = new JsonMetadataProviderBuilder()
      .WithOutputDirectory(_root)
      .WithRunFilenameTemplate("run")
      .Build();

    await ((IPostRunMetadataProvider)provider)
      .Emit(
        new FlowRunMetadataContext { Static = FlowMetadataContext.Unsliced(flow), Result = result }
      )
      .Run();

    using var document = JsonDocument.Parse(
      SysIO.File.ReadAllText(SysIO.Path.Combine(_root, "run.json"))
    );
    var observations = document.RootElement.GetProperty("result").GetProperty("observations");
    Assert.That(observations.GetArrayLength(), Is.EqualTo(2));
    var mean = observations[0];
    Assert.That(mean.GetProperty("item").GetString(), Is.EqualTo("Orders"));
    Assert.That(mean.GetProperty("label").GetString(), Is.EqualTo("mean total"));
    Assert.That(mean.GetProperty("value").GetDecimal(), Is.EqualTo(0.76m));
    Assert.That(mean.GetProperty("recordedAt").GetDateTimeOffset(), Is.EqualTo(recordedAt));
    Assert.That(mean.GetProperty("cached").GetBoolean(), Is.False);
    var byRegion = observations[1];
    Assert.That(byRegion.GetProperty("value").GetProperty("north").GetInt32(), Is.EqualTo(2));
    Assert.That(byRegion.GetProperty("cached").GetBoolean(), Is.True);
  }

  private static CheckResult Result(string label, CheckOutcome outcome, string? detail) =>
    new(string.Join('-', label.Split(' ')), label, CheckSeverity.Error, outcome, detail, "", []);

  private static string Normalize(string json) =>
    JsonSerializer.Serialize(JsonDocument.Parse(json).RootElement);
}
