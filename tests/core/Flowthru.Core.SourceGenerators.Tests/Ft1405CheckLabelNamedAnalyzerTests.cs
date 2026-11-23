using Flowthru.Core.SourceGenerators.Catalog;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="CheckLabelNamedAnalyzer"/>, the <c>FT1405</c>
/// analyzer. ADR 0012: every check argument is named at the call site, and an
/// analyzer enforces at least <c>label:</c>, so a check reads as
/// <c>condition</c> then the "should" sentence.
/// </summary>
[TestFixture]
public class Ft1405CheckLabelNamedAnalyzerTests
{
  private const string Stubs = """
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    namespace Flowthru.Data.Quality
    {
      public sealed class ResourceChecks<THandle>
      {
        public ResourceChecks<THandle> Check(
          Func<THandle, CancellationToken, Task<bool>> condition, string label) => this;
      }
    }

    namespace Flowthru.Data.Catalog
    {
      public sealed class SingleEnvironment { }

      public sealed class ItemAnchor<T, TEnv>
      {
        public ItemAnchor<T, TEnv> Check(Func<T, bool> condition, string label) => this;
        public ItemAnchor<T, TEnv> Observe<TValue>(Func<T, TValue> metric, string label) => this;
        public ItemAnchor<T, TEnv> Describe(string label) => this;
      }

      public static class Item
      {
        public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
      }

      public static class ItemAnchorCheckExtensions
      {
        public static ItemAnchor<IEnumerable<TRow>, TEnv> CheckEach<TRow, TEnv>(
          this ItemAnchor<IEnumerable<TRow>, TEnv> item, Func<TRow, bool> condition, string label) => item;
      }
    }
    """;

  private static async Task<List<Microsoft.CodeAnalysis.Diagnostic>> Ft1405(string body)
  {
    var consumer = $$"""
      using System.Collections.Generic;
      using System.Threading.Tasks;
      using Flowthru.Data.Catalog;
      using Flowthru.Data.Quality;

      public sealed record Company(string Id);

      public class Catalog
      {
        public object Declared => {{body}};
      }
      """;
    var diags = await AnalyzerTestHarness.RunAsync(
      new CheckLabelNamedAnalyzer(),
      new[] { Stubs, consumer }
    );
    Assert.That(
      diags.Where(d =>
        d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error && d.Id.StartsWith("CS")
      ),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where("FT1405").ToList();
  }

  [TestCase("""Item.Of<int>("Count").Check(value => value > 0, "count should be positive")""")]
  [TestCase(
    """Item.Of<int>("Count").Check(condition: value => value > 0, "count should be positive")"""
  )]
  [TestCase(
    """Item.Of<IEnumerable<Company>>("Companies").CheckEach(c => c.Id != "", "ids should not be blank")"""
  )]
  [TestCase("""Item.Of<int>("Count").Observe(value => value * 2, "double count")""")]
  [TestCase(
    """new ResourceChecks<string>().Check((s, _) => Task.FromResult(true), "db should be reachable")"""
  )]
  public async Task APositionalLabel_FiresFt1405(string body)
  {
    var diags = await Ft1405(body);

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].GetMessage(), Does.Contain("label:"));
  }

  [TestCase(
    """Item.Of<int>("Count").Check(value => value > 0, label: "count should be positive")"""
  )]
  [TestCase(
    """Item.Of<int>("Count").Check(label: "count should be positive", condition: value => value > 0)"""
  )]
  [TestCase(
    """Item.Of<IEnumerable<Company>>("Companies").CheckEach(condition: c => c.Id != "", label: "ids should not be blank")"""
  )]
  [TestCase("""Item.Of<int>("Count").Observe(metric: value => value * 2, label: "double count")""")]
  public async Task ANamedLabel_IsQuiet(string body)
  {
    Assert.That(await Ft1405(body), Is.Empty);
  }

  [Test]
  public async Task ALabelOutsideACheck_IsQuiet()
  {
    Assert.That(await Ft1405("""Item.Of<int>("Count").Describe("not a check")"""), Is.Empty);
  }
}
