using Flowthru.Core.SourceGenerators.Catalog;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="ItemLabelConfigurationKeyAnalyzer"/>, the
/// <c>FT1406</c> analyzer. ADR 0011: an item's label is the configuration key
/// its overrides live under (<c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c>),
/// so it must be a valid configuration key segment.
/// </summary>
[TestFixture]
public class Ft1406ItemLabelConfigurationKeyAnalyzerTests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
      public sealed class SingleEnvironment { }
      public sealed class Deployment { }

      public sealed class ItemAnchor<T, TEnv> { }

      public static class Item
      {
        public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
      }

      public sealed class EnvironmentItem<TEnv>
      {
        public static EnvironmentItem<TEnv> Instance { get; } = new();
        public ItemAnchor<T, TEnv> Of<T>(string label) => new();
      }
    }

    namespace Other
    {
      public static class Item
      {
        public static object Of<T>(string label) => new();
      }
    }
    """;

  private static async Task<List<Microsoft.CodeAnalysis.Diagnostic>> Ft1406(string body)
  {
    var consumer = $$"""
      using Flowthru.Data.Catalog;

      public class Catalog
      {
        private const string Prefix = "Raw:";
        public object Declared => {{body}};
      }
      """;
    var diags = await AnalyzerTestHarness.RunAsync(
      new ItemLabelConfigurationKeyAnalyzer(),
      new[] { Stubs, consumer }
    );
    Assert.That(
      diags.Where(d =>
        d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error && d.Id.StartsWith("CS")
      ),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where("FT1406").ToList();
  }

  [TestCase("""Item.Of<int>("Raw:Companies")""")]
  [TestCase("""Item.Of<int>(Prefix + "Companies")""")]
  [TestCase("""EnvironmentItem<Deployment>.Instance.Of<int>("Raw:Companies")""")]
  [TestCase("""Item.Of<int>("Raw__Companies")""")]
  [TestCase("""Item.Of<int>("")""")]
  [TestCase("""Item.Of<int>(" Companies")""")]
  public async Task ALabelThatIsNotAConfigurationKey_FiresFt1406(string body)
  {
    var diags = await Ft1406(body);

    Assert.That(diags, Has.Count.EqualTo(1));
  }

  [TestCase("""Item.Of<int>("Companies")""")]
  [TestCase("""Item.Of<int>("Raw.Companies")""")]
  [TestCase("""Item.Of<int>("raw_companies-2")""")]
  [TestCase("""Other.Item.Of<int>("Raw:Companies")""")]
  public async Task AValidOrUnrelatedLabel_IsQuiet(string body)
  {
    Assert.That(await Ft1406(body), Is.Empty);
  }

  [Test]
  public async Task AColon_IsNamedInTheMessage()
  {
    var diags = await Ft1406("""Item.Of<int>("Raw:Companies")""");

    Assert.That(diags.Single().GetMessage(), Does.Contain("Raw:Companies").And.Contain("':'"));
  }
}
