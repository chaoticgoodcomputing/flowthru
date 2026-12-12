using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="RestatedAutoTimingAnalyzer"/> (FT1428): on an item
/// declared <c>.ReadOnly()</c> and bound to a store, an explicit <c>at:</c>
/// that names every timing <c>Auto</c> derives there is written as
/// <c>CheckAt.Auto</c>.
/// </summary>
[TestFixture]
public class RestatedAutoTimingAnalyzerTests
{
  private static async Task<List<Diagnostic>> Analyze(string body)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new RestatedAutoTimingAnalyzer(),
      new[] { CheckTimingAnalyzerTests.Stubs, CheckTimingAnalyzerTests.Catalog(body) }
    );
    Assert.That(
      diags.Where(d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("CS")),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where(d => d.Id == "FT1428").ToList();
  }

  [Test]
  public async Task ARowCheck_SpellingOutTheDerivedSet_Fires_AndKeepsOnlyAuto()
  {
    var diags = await Analyze(
      """
      public object Companies =>
        Item.Of<IEnumerable<Company>>("Companies")
          .ReadOnly()
          .CheckEach(condition: c => c.Id != "", label: "ids should be set",
            at: CheckAt.PreFlightSample | CheckAt.BeforeRead)
          .Bind(b => b.Json());
      """
    );

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].Severity, Is.EqualTo(DiagnosticSeverity.Info));
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("64"));
    Assert.That(diags[0].GetMessage(), Does.Contain("ids should be set").And.Contain("no at:"));
  }

  [Test]
  public async Task ADatasetCheckWithOnDemand_KeepsAutoAndOnDemand()
  {
    var diags = await Analyze(
      """
      public object Companies =>
        Item.Of<IEnumerable<Company>>("Companies")
          .ReadOnly()
          .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one",
            at: CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand)
          .Bind(b => b.Json());
      """
    );

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("96"));
    Assert.That(diags[0].GetMessage(), Does.Contain("CheckAt.Auto | CheckAt.OnDemand"));
  }

  [Test]
  public async Task AGroupWhoseChecksDeriveOneSet_Fires_AndKeepsAtRequired()
  {
    var diags = await Analyze(
      """
      public object Companies =>
        Item.Of<IEnumerable<Company>>("Companies")
          .ReadOnly()
          .CheckGroup(at: CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand, group: g => g
            .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one"))
          .Bind(b => b.Json());
      """
    );

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("96"));
    Assert.That(diags[0].Properties["AtRequired"], Is.EqualTo("true"));
  }

  [Test]
  public async Task NotReadOnly_InMemory_FromConfiguration_Partial_OrMixedGroups_AreSilent()
  {
    var diags = await Analyze(
      """
      public object Written =>
        Item.Of<IEnumerable<Company>>("Written")
          .CheckEach(condition: c => c.Id != "", label: "a",
            at: CheckAt.PreFlightSample | CheckAt.BeforeRead)
          .Bind(b => b.Json());
      public object InMemory =>
        Item.Of<IEnumerable<Company>>("InMemory")
          .ReadOnly()
          .CheckEach(condition: c => c.Id != "", label: "b",
            at: CheckAt.PreFlightSample | CheckAt.BeforeRead)
          .Bind(b => b.Memory());
      public object Configured =>
        Item.Of<IEnumerable<Company>>("Configured")
          .ReadOnly()
          .CheckEach(condition: c => c.Id != "", label: "c",
            at: CheckAt.PreFlightSample | CheckAt.BeforeRead)
          .Bind(b => b.FromConfiguration());
      public object Partial =>
        Item.Of<IEnumerable<Company>>("Partial")
          .ReadOnly()
          .CheckEach(condition: c => c.Id != "", label: "d", at: CheckAt.BeforeRead)
          .Bind(b => b.Json());
      public object Mixed =>
        Item.Of<IEnumerable<Company>>("Mixed")
          .ReadOnly()
          .CheckGroup(at: CheckAt.PreFlightFull | CheckAt.PreFlightSample | CheckAt.BeforeRead,
            group: g => g
              .CheckEach(condition: c => c.Id != "", label: "e")
              .Check(condition: r => r.RowCount().MustBe(1), label: "f"))
          .Bind(b => b.Json());
      """
    );

    Assert.That(diags, Is.Empty);
  }
}
