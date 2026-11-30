using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for <see cref="CheckTimingNarrowFix"/>: an <c>at:</c> the engine
/// can't honor keeps only what it can (FT1402 swaps the sample for the full
/// tier, FT1403 drops write timings on a read-only item, FT1404 keeps
/// pre-flight and on-demand, FT1408 does both for an observation), and a
/// grouped check sharing nothing with its group drops its own <c>at:</c>
/// (FT1409).
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class CheckTimingNarrowFixTests
{
  private const string Stubs = """
    namespace Flowthru.Data.Quality
    {
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        [System.Flags]
        public enum CheckAt
        {
            Auto = 0, PreFlightSample = 1, PreFlightFull = 2, BeforeWrite = 4,
            AfterWrite = 8, BeforeRead = 16, OnDemand = 32, Promise = BeforeWrite | AfterWrite,
        }

        public sealed class DatasetMetrics<TRow> { public DatasetMetric<TRow> RowCount() => new(); }
        public sealed class DatasetMetric<TRow> { public DatasetCondition<TRow> MustBe(double v) => new(); }
        public sealed class DatasetCondition<TRow> { }

        public sealed class ResourceChecks<THandle>
        {
            public ResourceChecks<THandle> Check(
                Func<THandle, CancellationToken, Task<bool>> condition, string label,
                CheckAt at = CheckAt.Auto) => this;
        }
    }

    namespace System.Runtime.CompilerServices
    {
        internal static class IsExternalInit { }
    }

    namespace Flowthru.Data.Storage
    {
        public record StorageTraits { public bool CanWrite { get; init; } = true; }
    }

    namespace Flowthru.Data.Catalog
    {
        using System;
        using System.Collections.Generic;
        using Flowthru.Data.Quality;
        using Flowthru.Data.Storage;

        public sealed class SingleEnvironment { }

        public sealed class ItemAnchor<T, TEnv>
        {
            public ItemAnchor<T, TEnv> CheckGroup(
                CheckAt at, Func<ItemAnchor<T, SingleEnvironment>, ItemAnchor<T, SingleEnvironment>> group) => this;
            public ItemAnchor<T, TEnv> Constrain(Func<StorageTraits, StorageTraits> constrain) => this;
            public ItemAnchor<T, TEnv> CheckExists(CheckAt at = CheckAt.Auto) => this;
            public ItemAnchor<T, TEnv> Observe<TValue>(
                Func<T, TValue> metric, string label, CheckAt at = CheckAt.Auto) => this;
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

  private static string Consumer(string member) =>
    Stubs
    + $$"""

      namespace TestProject
      {
          using System.Collections.Generic;
          using System.Threading.Tasks;
          using Flowthru.Data.Catalog;
          using Flowthru.Data.Quality;

          public sealed class Warehouse { }

          public class Catalog
          {
              {{member}}
          }
      }
      """;

  private static Task Verify(string source, string fixedSource) =>
    new CSharpCodeFixTest<CheckTimingAnalyzer, CheckTimingNarrowFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  [Test]
  public async Task Ft1402_SwapsTheSampleForTheFullTier()
  {
    await Verify(
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one",
                        {|FT1402:at: CheckAt.PreFlightSample | CheckAt.BeforeRead|});
        """
      ),
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one",
                        at: CheckAt.PreFlightFull | CheckAt.BeforeRead);
        """
      )
    );
  }

  [Test]
  public async Task Ft1403_DropsTheWriteTimings()
  {
    await Verify(
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Constrain(t => t with { CanWrite = false })
                    .CheckEach(condition: r => r > 0, label: "should be positive",
                        {|FT1403:at: CheckAt.BeforeWrite | CheckAt.BeforeRead|});
        """
      ),
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Constrain(t => t with { CanWrite = false })
                    .CheckEach(condition: r => r > 0, label: "should be positive",
                        at: CheckAt.BeforeRead);
        """
      )
    );
  }

  [Test]
  public async Task Ft1403_NothingLeft_RemovesAt()
  {
    await Verify(
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Constrain(t => t with { CanWrite = false })
                    .CheckEach(condition: r => r > 0, label: "should be positive", {|FT1403:at: CheckAt.Promise|});
        """
      ),
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Constrain(t => t with { CanWrite = false })
                    .CheckEach(condition: r => r > 0, label: "should be positive");
        """
      )
    );
  }

  [Test]
  public async Task Ft1403_OnAGroup_NothingLeft_WritesAuto()
  {
    await Verify(
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Constrain(t => t with { CanWrite = false })
                    .CheckGroup({|FT1403:at: CheckAt.AfterWrite|}, group: g => g
                        .CheckEach(condition: r => r > 0, label: "should be positive"));
        """
      ),
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Constrain(t => t with { CanWrite = false })
                    .CheckGroup(at: CheckAt.Auto, group: g => g
                        .CheckEach(condition: r => r > 0, label: "should be positive"));
        """
      )
    );
  }

  [Test]
  public async Task Ft1404_KeepsPreFlightAndOnDemand()
  {
    await Verify(
      Consumer(
        """
        public object Reachable(ResourceChecks<Warehouse> r) =>
                    r.Check(condition: (w, ct) => Task.FromResult(true), label: "should answer",
                        {|FT1404:at: CheckAt.PreFlightFull | CheckAt.BeforeRead|});
        """
      ),
      Consumer(
        """
        public object Reachable(ResourceChecks<Warehouse> r) =>
                    r.Check(condition: (w, ct) => Task.FromResult(true), label: "should answer",
                        at: CheckAt.PreFlightFull);
        """
      )
    );
  }

  [Test]
  public async Task Ft1408_SwapsTheSampleAndDropsWritesOnAReadOnlyItem()
  {
    await Verify(
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Constrain(t => t with { CanWrite = false })
                    .Observe(metric: r => 1, label: "row count",
                        {|FT1408:at: CheckAt.PreFlightSample | CheckAt.AfterWrite | CheckAt.OnDemand|});
        """
      ),
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .Constrain(t => t with { CanWrite = false })
                    .Observe(metric: r => 1, label: "row count",
                        at: CheckAt.PreFlightFull | CheckAt.OnDemand);
        """
      )
    );
  }

  [Test]
  public async Task Ft1409_DropsTheGroupedChecksOwnAt()
  {
    await Verify(
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .CheckGroup(at: CheckAt.PreFlightFull, group: g => g
                        .CheckEach(condition: r => r > 0, label: "should be positive", {|FT1409:at: CheckAt.AfterWrite|})
                        .CheckExists({|FT1409:at: CheckAt.OnDemand|}));
        """
      ),
      Consumer(
        """
        public object Rows => Item.Of<IEnumerable<int>>("Rows")
                    .CheckGroup(at: CheckAt.PreFlightFull, group: g => g
                        .CheckEach(condition: r => r > 0, label: "should be positive")
                        .CheckExists());
        """
      )
    );
  }
}
