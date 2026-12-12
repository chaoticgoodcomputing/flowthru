using Flowthru.Data.Catalog;
using Flowthru.Extensions.Csv.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.Csv.Tests;

/// <summary>
/// A local CSV file binding reads <c>Root</c>, <c>Path</c> and <c>NullValues</c>: configuring
/// an option the code never set is an override that reaches something, and
/// a key no CSV file reads fails pre-flight (FT3017).
/// </summary>
[TestFixture]
[Category("Csv")]
public class CsvOverridePreFlightTests
{
  public sealed class RowsCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<NullableRow>> Rows =>
      Declare(
        Item.Of<IEnumerable<NullableRow>>("Rows")
          .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("rows.csv"))
      );

    public IItem<int> Count => Declare(Item.Of<int>("Count"));
  }

  private string _root = null!;

  [SetUp]
  public void SetUp()
  {
    _root = Path.Combine(Path.GetTempPath(), $"flowthru-csv-overrides-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_root);
    File.WriteAllText(
      Path.Combine(_root, "rows.csv"),
      "id,nullable_name,non_nullable_name,nullable_value\n1,NA,x,\n"
    );
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_root))
      Directory.Delete(_root, recursive: true);
  }

  private async Task<FlowResult> Run(Dictionary<string, string?> configuration)
  {
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.UseConfiguration(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
      b.BindRoot(LocalRoot.Data, _root);
      b.RegisterCatalog<RowsCatalog>();
      b.RegisterFlow<RowsCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<IEnumerable<NullableRow>, int>("count", r => r.Count(), c.Rows, c.Count)
          )
      );
    });
    await using var sp = services.BuildServiceProvider();
    return await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.None });
  }

  [Test]
  public async Task AnOptionTheCodeNeverSet_IsAnOverrideThatReachesTheBinding()
  {
    var result = await Run(new() { ["Flowthru:Catalog:Rows:NullValues:0"] = "NA" });

    Assert.That(result.IsSuccess, Is.True, () => $"{result.FirstFailure?.Error}");
  }

  [Test]
  public async Task AKeyNoCsvFileReads_FailsPreFlight_ListingTheKeysItReads()
  {
    var result = await Run(new() { ["Flowthru:Catalog:Rows:Sheet"] = "Sheet1" });

    Assert.That(result.IsSuccess, Is.False);
    var cause = (PreFlightError.OverrideReachesNothing)
      ((RuntimeError.PreFlightFailed)result.FirstFailure!.Error).Cause;
    Assert.That(cause.Key, Is.EqualTo("Flowthru:Catalog:Rows:Sheet"));
    Assert.That(cause.Binding, Is.EqualTo("csv on local"));
    Assert.That(cause.AcceptedKeys, Is.EqualTo(new[] { "Root", "Path", "NullValues" }));
  }
}
