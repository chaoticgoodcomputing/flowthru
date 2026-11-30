using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="CheckTimingAnalyzer"/>. ADR 0013: an explicit
/// <c>at:</c> never forces an impossible cell, and the requests the engine
/// can't honor are reported at build time: a dataset check on a pre-flight
/// sample (FT1402), a write timing on an item constrained
/// <c>CanWrite = false</c> (FT1403), a resource check outside pre-flight
/// and on-demand (FT1404), and a built-in check at a timing it can't run at
/// (FT1407).
/// </summary>
[TestFixture]
public class CheckTimingAnalyzerTests
{
  private const string Stubs = """
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    namespace Flowthru.Data.Quality
    {
      [Flags]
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

    namespace Flowthru.Data.Storage
    {
      public record StorageTraits { public bool CanWrite { get; init; } = true; }
    }

    namespace Flowthru.Data.Catalog
    {
      using Flowthru.Data.Quality;
      using Flowthru.Data.Storage;

      public sealed class SingleEnvironment { }

      public sealed class ItemAnchor<T, TEnv>
      {
        public ItemAnchor<T, TEnv> Check(Func<T, bool> condition, string label, CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> CheckGroup(
          CheckAt at, Func<ItemAnchor<T, SingleEnvironment>, ItemAnchor<T, SingleEnvironment>> group) => this;
        public ItemAnchor<T, TEnv> Constrain(Func<StorageTraits, StorageTraits> constrain) => this;
        public ItemAnchor<T, TEnv> CheckExists(CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> CheckConformsToSchema(CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> CheckEveryRowDeserializes(CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> CheckWriteTarget(CheckAt at = CheckAt.Auto) => this;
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

  private static async Task<List<Diagnostic>> Analyze(string consumer)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new CheckTimingAnalyzer(),
      new[] { Stubs, consumer }
    );
    Assert.That(
      diags.Where(d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("CS")),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where(d => d.Id.StartsWith("FT14")).ToList();
  }

  private static string Catalog(string body) =>
    $$"""
      using System.Collections.Generic;
      using System.Threading.Tasks;
      using Flowthru.Data.Catalog;
      using Flowthru.Data.Quality;

      public sealed record Company(string Id);
      public sealed class Warehouse { }

      public class Catalog
      {
        {{body}}
      }
      """;

  // ── FT1402 ────────────────────────────────────────────────────────────

  [Test]
  public async Task ADatasetCheckOnAPreFlightSample_FiresFt1402()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .Check(
              condition: r => r.RowCount().MustBe(1),
              label: "should hold one company",
              at: CheckAt.PreFlightSample | CheckAt.BeforeRead);
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1402" }));
    Assert.That(
      diags[0].GetMessage(),
      Does.Contain("should hold one company").And.Contain("PreFlightFull")
    );
  }

  [Test]
  public async Task ADatasetCheckInASampledGroup_FiresFt1402()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckGroup(at: CheckAt.PreFlightSample, group: g => g
              .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank")
              .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one company"));
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1402" }));
  }

  [Test]
  public async Task SampledRowChecksAndFullDatasetChecks_AreSilent()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank", at: CheckAt.PreFlightSample)
            .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one company", at: CheckAt.PreFlightFull)
            .CheckGroup(at: CheckAt.PreFlightSample, group: g => g
              .Check(condition: r => r.RowCount().MustBe(1), label: "should hold just one", at: CheckAt.OnDemand));
        """
      )
    );

    Assert.That(diags, Is.Empty);
  }

  // ── FT1403 ────────────────────────────────────────────────────────────

  [TestCase("CheckAt.BeforeWrite")]
  [TestCase("CheckAt.Promise")]
  [TestCase("CheckAt.AfterWrite | CheckAt.OnDemand")]
  public async Task AWriteTimingOnAReadOnlyItem_FiresFt1403(string at)
  {
    var diags = await Analyze(
      Catalog(
        $$"""
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .Constrain(t => t with { CanWrite = false })
            .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank", at: {{at}});
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1403" }));
    Assert.That(diags[0].GetMessage(), Does.Contain("id should not be blank"));
  }

  [Test]
  public async Task AWriteTimingBeforeALaterConstraint_FiresFt1403()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckGroup(at: CheckAt.BeforeWrite, group: g => g
              .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank"))
            .Constrain(t => t with { CanWrite = false });
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1403" }));
  }

  [Test]
  public async Task WriteTimingsOnAWritableItem_AndReadTimingsOnAReadOnlyItem_AreSilent()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Written =>
          Item.Of<IEnumerable<Company>>("Written")
            .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank", at: CheckAt.Promise);

        public object Raw =>
          Item.Of<IEnumerable<Company>>("Raw")
            .Constrain(t => t with { CanWrite = false })
            .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank",
              at: CheckAt.PreFlightSample | CheckAt.BeforeRead);
        """
      )
    );

    Assert.That(diags, Is.Empty);
  }

  // ── FT1404 ────────────────────────────────────────────────────────────

  [TestCase("CheckAt.BeforeWrite")]
  [TestCase("CheckAt.PreFlightSample | CheckAt.BeforeRead")]
  public async Task AResourceCheckOutsidePreFlightAndOnDemand_FiresFt1404(string at)
  {
    var diags = await Analyze(
      Catalog(
        $$"""
        public object Checks(ResourceChecks<Warehouse> r) =>
          r.Check(condition: (w, _) => Task.FromResult(true), label: "warehouse should be reachable", at: {{at}});
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1404" }));
    Assert.That(diags[0].GetMessage(), Does.Contain("warehouse should be reachable"));
  }

  [Test]
  public async Task AResourceCheckAtPreFlightOrOnDemand_IsSilent()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Checks(ResourceChecks<Warehouse> r) =>
          r.Check(condition: (w, _) => Task.FromResult(true), label: "warehouse should be reachable",
              at: CheckAt.PreFlightFull | CheckAt.OnDemand)
            .Check(condition: (w, _) => Task.FromResult(true), label: "warehouse should answer");
        """
      )
    );

    Assert.That(diags, Is.Empty);
  }

  // ── FT1407 ────────────────────────────────────────────────────────────

  [TestCase("CheckExists", "CheckAt.BeforeRead")]
  [TestCase("CheckConformsToSchema", "CheckAt.Promise")]
  [TestCase("CheckWriteTarget", "CheckAt.AfterWrite | CheckAt.OnDemand")]
  [TestCase("CheckEveryRowDeserializes", "CheckAt.PreFlightSample")]
  public async Task ABuiltinAtATimingItCantRunAt_FiresFt1407(string method, string at)
  {
    var diags = await Analyze(
      Catalog(
        $$"""
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies").{{method}}(at: {{at}});
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1407" }));
  }

  [Test]
  public async Task Deserializes_OnTheSample_SaysToUseTheFullTier()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckEveryRowDeserializes(at: CheckAt.PreFlightSample | CheckAt.OnDemand);
        """
      )
    );

    Assert.That(
      diags.Single().GetMessage(),
      Does.Contain("every row should deserialize").And.Contain("PreFlightFull")
    );
    Assert.That(diags.Single().Properties["Keep"], Is.EqualTo("32"));
  }

  [Test]
  public async Task ABuiltinInAGroupWithAStepTiming_FiresFt1407()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckGroup(at: CheckAt.BeforeRead, group: g => g.CheckExists());
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1407" }));
  }

  [Test]
  public async Task AWriteTargetOnAReadOnlyItem_FiresFt1407()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .Constrain(t => t with { CanWrite = false })
            .CheckWriteTarget();
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1407" }));
    Assert.That(diags[0].GetMessage(), Does.Contain("CanWrite = false"));
    Assert.That(diags[0].Properties["Fix"], Is.EqualTo("Remove"));
  }

  [Test]
  public async Task BuiltinsAtPreFlightOrOnDemand_AreSilent()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckExists()
            .CheckConformsToSchema(at: CheckAt.PreFlightSample | CheckAt.OnDemand)
            .CheckEveryRowDeserializes(at: CheckAt.PreFlightFull)
            .CheckWriteTarget(at: CheckAt.OnDemand)
            .CheckGroup(at: CheckAt.PreFlightFull | CheckAt.BeforeRead, group: g => g
              .CheckEveryRowDeserializes(at: CheckAt.PreFlightFull));
        """
      )
    );

    Assert.That(diags, Is.Empty);
  }
}
