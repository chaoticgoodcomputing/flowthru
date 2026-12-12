using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for <see cref="CheckTimingNarrowFix"/> on FT1428: an explicit
/// <c>at:</c> that spells out what <c>Auto</c> derives is written as
/// <c>CheckAt.Auto</c> beside the timings it doesn't derive.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1428Tests
{
  private const string Stubs = """
    namespace Flowthru.Data.Quality
    {
        [System.Flags]
        public enum CheckAt
        {
            PreFlightSample = 1, PreFlightFull = 2, BeforeWrite = 4,
            AfterWrite = 8, BeforeRead = 16, OnDemand = 32, Auto = 64,
        }

        public sealed class DatasetMetrics<TRow> { public DatasetMetric<TRow> RowCount() => new(); }
        public sealed class DatasetMetric<TRow> { public DatasetCondition<TRow> MustBe(double v) => new(); }
        public sealed class DatasetCondition<TRow> { }
    }

    namespace Flowthru.Data.Catalog
    {
        using System;
        using System.Collections.Generic;
        using Flowthru.Data.Quality;

        public sealed class SingleEnvironment { }

        public sealed class BindingBuilder { public object Json() => new(); }

        public sealed class ItemAnchor<T, TEnv>
        {
            public ItemAnchor<T, TEnv> CheckGroup(
                CheckAt at, Func<ItemAnchor<T, SingleEnvironment>, ItemAnchor<T, SingleEnvironment>> group) => this;
            public ItemAnchor<T, TEnv> ReadOnly() => this;
            public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder, object> bind) => this;
        }

        public static class Item
        {
            public static ItemAnchor<T, SingleEnvironment> Of<T>(string label) => new();
        }

        public static class ItemAnchorCheckExtensions
        {
            public static ItemAnchor<IEnumerable<TRow>, TEnv> CheckEach<TRow, TEnv>(
                this ItemAnchor<IEnumerable<TRow>, TEnv> item, Func<TRow, bool> condition, string label,
                CheckAt at = CheckAt.Auto) => item;

            public static ItemAnchor<IEnumerable<TRow>, TEnv> Check<TRow, TEnv>(
                this ItemAnchor<IEnumerable<TRow>, TEnv> item,
                Func<DatasetMetrics<TRow>, DatasetCondition<TRow>> condition,
                string label, CheckAt at = CheckAt.Auto) => item;
        }
    }
    """;

  private static string Catalog(string member) =>
    $$"""
      namespace TestProject
      {
          using System.Collections.Generic;
          using Flowthru.Data.Catalog;
          using Flowthru.Data.Quality;

          public class Catalog
          {
              {{member}}
          }
      }
      """;

  private static Task Verify(string before, string after)
  {
    var test =
      new CSharpCodeFixTest<RestatedAutoTimingAnalyzer, CheckTimingNarrowFix, NUnit4Verifier>();
    test.TestState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.TestState.Sources.Add(("/0/Catalog.cs", Catalog(before)));
    test.FixedState.Sources.Add(("/0/Stubs.cs", Stubs));
    test.FixedState.Sources.Add(("/0/Catalog.cs", Catalog(after)));
    return test.RunAsync();
  }

  [Test]
  public async Task NothingBesideTheDerivedSet_RemovesAt() =>
    await Verify(
      """
      public object Rows => Item.Of<IEnumerable<int>>("Rows")
                  .ReadOnly()
                  .CheckEach(condition: r => r > 0, label: "should be positive",
                      {|FT1428:at: CheckAt.PreFlightSample | CheckAt.BeforeRead|})
                  .Bind(b => b.Json());
      """,
      """
      public object Rows => Item.Of<IEnumerable<int>>("Rows")
                  .ReadOnly()
                  .CheckEach(condition: r => r > 0, label: "should be positive")
                  .Bind(b => b.Json());
      """
    );

  [Test]
  public async Task OnAGroup_KeepsAutoBesideWhatItDoesNotDerive() =>
    await Verify(
      """
      public object Rows => Item.Of<IEnumerable<int>>("Rows")
                  .ReadOnly()
                  .CheckGroup({|FT1428:at: CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand|}, group: g => g
                      .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one"))
                  .Bind(b => b.Json());
      """,
      """
      public object Rows => Item.Of<IEnumerable<int>>("Rows")
                  .ReadOnly()
                  .CheckGroup(at: CheckAt.Auto | CheckAt.OnDemand, group: g => g
                      .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one"))
                  .Bind(b => b.Json());
      """
    );
}
