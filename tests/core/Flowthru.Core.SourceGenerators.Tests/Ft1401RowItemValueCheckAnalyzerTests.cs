using Flowthru.Core.SourceGenerators.Catalog;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="RowItemValueCheckAnalyzer"/>, the <c>FT1401</c>
/// analyzer. ADR 0012: a row item's <c>.Check</c> must build through the
/// ODCS metric builder, but C# also binds the single-value
/// <c>Check(Func&lt;T, bool&gt;)</c> there, which would let plain LINQ over
/// every row in memory slip through.
/// </summary>
[TestFixture]
public class Ft1401RowItemValueCheckAnalyzerTests
{
  // The analyzer keys on ItemAnchor<T, TEnv>'s instance Check; the dataset
  // overload is an extension method, as in Core.
  private const string Stubs = """
    using System;
    using System.Collections.Generic;

    namespace Flowthru.Data.Quality
    {
      public sealed class DatasetMetrics<TRow> { public DatasetMetric<TRow> RowCount() => new(); }
      public sealed class DatasetMetric<TRow> { public DatasetCondition<TRow> MustBeGreaterThan(double v) => new(); }
      public sealed class DatasetCondition<TRow> { }
    }

    namespace Flowthru.Data.Catalog
    {
      using Flowthru.Data.Quality;

      public sealed class SingleEnvironment { }

      public sealed class ItemAnchor<T, TEnv>
      {
        public ItemAnchor<T, TEnv> Check(Func<T, bool> condition, string label) => this;
      }

      public static class Item
      {
        public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
      }

      public static class ItemAnchorCheckExtensions
      {
        public static ItemAnchor<IEnumerable<TRow>, TEnv> CheckEach<TRow, TEnv>(
          this ItemAnchor<IEnumerable<TRow>, TEnv> item, Func<TRow, bool> condition, string label) => item;

        public static ItemAnchor<IEnumerable<TRow>, TEnv> Check<TRow, TEnv>(
          this ItemAnchor<IEnumerable<TRow>, TEnv> item,
          Func<DatasetMetrics<TRow>, DatasetCondition<TRow>> condition,
          string label) => item;
      }
    }
    """;

  private static async Task<List<Microsoft.CodeAnalysis.Diagnostic>> Ft1401(string consumer)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new RowItemValueCheckAnalyzer(),
      new[] { Stubs, consumer }
    );
    Assert.That(
      diags.Where(d =>
        d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error && d.Id.StartsWith("CS")
      ),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where("FT1401").ToList();
  }

  [Test]
  public async Task LinqOverRows_InACheck_FiresFt1401()
  {
    var diags = await Ft1401(
      """
      using System.Collections.Generic;
      using System.Linq;
      using Flowthru.Data.Catalog;

      public sealed record Company(string Id);

      public class Catalog
      {
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .Check(condition: rows => rows.Count() > 0, label: "should not be empty");
      }
      """
    );

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].GetMessage(), Does.Contain("Companies").Or.Contain("row item"));
    Assert.That(diags[0].GetMessage(), Does.Contain("CheckEach").And.Contain("RowCount"));
  }

  [Test]
  public async Task MetricBuilderAndCheckEach_OnARowItem_AreSilent()
  {
    var diags = await Ft1401(
      """
      using System.Collections.Generic;
      using Flowthru.Data.Catalog;

      public sealed record Company(string Id);

      public class Catalog
      {
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank")
            .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty");
      }
      """
    );

    Assert.That(diags, Is.Empty);
  }

  [Test]
  public async Task ValueCheck_OnASingleValueItem_IsSilent()
  {
    var diags = await Ft1401(
      """
      using Flowthru.Data.Catalog;

      public sealed record Metrics(decimal R2Score);

      public class Catalog
      {
        public object ModelMetrics =>
          Item.Of<Metrics>("ModelMetrics")
            .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1");
      }
      """
    );

    Assert.That(diags, Is.Empty);
  }
}
