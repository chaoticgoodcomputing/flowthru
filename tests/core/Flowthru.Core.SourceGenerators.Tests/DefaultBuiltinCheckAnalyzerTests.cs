using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="DefaultBuiltinCheckAnalyzer"/> (FT1427): every item
/// runs "should exist" without declaring it, so a <c>.CheckExists()</c> at
/// <c>Auto</c> restates the default.
/// </summary>
[TestFixture]
public class DefaultBuiltinCheckAnalyzerTests
{
  private static async Task<List<Diagnostic>> Analyze(string body)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new DefaultBuiltinCheckAnalyzer(),
      new[] { CheckTimingAnalyzerTests.Stubs, CheckTimingAnalyzerTests.Catalog(body) }
    );
    Assert.That(
      diags.Where(d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("CS")),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where(d => d.Id == "FT1427").ToList();
  }

  [Test]
  public async Task CheckExists_WithoutAt_OrAtAuto_Fires()
  {
    var diags = await Analyze(
      """
      public object Companies =>
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckExists()
          .Bind(b => b.Json());
      public object Orders =>
        Item.Of<IEnumerable<Company>>("Orders")
          .CheckExists(at: CheckAt.Auto)
          .Bind(b => b.Json());
      """
    );

    Assert.That(diags, Has.Count.EqualTo(2));
    Assert.That(diags[0].Severity, Is.EqualTo(DiagnosticSeverity.Warning));
    Assert.That(diags[0].GetMessage(), Does.Contain("'Companies'"));
    Assert.That(
      diags[0].Location.SourceTree!.ToString().Substring(
        diags[0].Location.SourceSpan.Start,
        diags[0].Location.SourceSpan.Length
      ),
      Is.EqualTo("CheckExists()")
    );
  }

  [Test]
  public async Task CheckExists_WithOtherTimings_IsSilent()
  {
    var diags = await Analyze(
      """
      public object Companies =>
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckExists(at: CheckAt.Auto | CheckAt.OnDemand)
          .Bind(b => b.Json());
      public object Orders =>
        Item.Of<IEnumerable<Company>>("Orders")
          .CheckExists(at: CheckAt.OnDemand)
          .Bind(b => b.Json());
      """
    );

    Assert.That(diags, Is.Empty);
  }

  [Test]
  public async Task CheckExists_InAGroup_FiresOnlyWhenTheGroupIsAuto()
  {
    var diags = await Analyze(
      """
      public object Companies =>
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckGroup(at: CheckAt.OnDemand, group: g => g.CheckExists())
          .Bind(b => b.Json());
      public object Orders =>
        Item.Of<IEnumerable<Company>>("Orders")
          .CheckGroup(at: CheckAt.Auto, group: g => g.CheckExists())
          .Bind(b => b.Json());
      """
    );

    Assert.That(diags.Select(d => d.GetMessage()), Has.One.Contains("'Orders'"));
    Assert.That(diags, Has.Count.EqualTo(1));
  }
}
