using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="CheckTimingAnalyzer"/>. An explicit
/// <c>at:</c> never forces an impossible cell, and the requests the engine
/// can't honor are reported at build time: a dataset check on a pre-flight
/// sample (FT1402), a write timing on an item constrained
/// <c>.ReadOnly()</c> (FT1403), a resource check outside pre-flight
/// and on-demand (FT1404), and a built-in check at a timing it can't run at
/// (FT1407).
/// </summary>
[TestFixture]
public class CheckTimingAnalyzerTests
{
  internal const string Stubs = """
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;

    namespace Flowthru.Data.Quality
    {
      [Flags]
      public enum CheckAt
      {
        PreFlightSample = 1, PreFlightFull = 2, BeforeWrite = 4,
        AfterWrite = 8, BeforeRead = 16, OnDemand = 32, Auto = 64, Promise = BeforeWrite | AfterWrite,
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

    namespace Flowthru.Data.Catalog
    {
      using Flowthru.Data.Quality;

      public sealed class SingleEnvironment { }

      public sealed class ItemAnchor<T, TEnv>
      {
        public ItemAnchor<T, TEnv> Check(Func<T, bool> condition, string label, CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> CheckGroup(
          CheckAt at, Func<ItemAnchor<T, SingleEnvironment>, ItemAnchor<T, SingleEnvironment>> group) => this;
        public ItemAnchor<T, TEnv> ReadOnly() => this;
        public ItemAnchor<T, TEnv> MaxWriters(int writers) => this;
        public ItemAnchor<T, TEnv> CheckExists(CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> CheckConformsToSchema(CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> CheckEveryRowDeserializes(CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> CheckWriteTarget(CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> Observe<TValue>(
          Func<T, TValue> metric, string label, CheckAt at = CheckAt.Auto) => this;
        public ItemAnchor<T, TEnv> WithoutCheckExists() => this;
        public ItemAnchor<T, TEnv> Bind(Func<BindingBuilder, object> bind) => this;
      }

      public sealed class BindingBuilder
      {
        public object Json() => new();
        public object Memory() => new();
        public object FromConfiguration() => new();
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
    return diags
      .Where(d => d.Id.StartsWith("FT14"))
      .OrderBy(d => d.Location.SourceSpan.Start)
      .ToList();
  }

  internal static string Catalog(string body) =>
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
            .CheckGroup(at: CheckAt.PreFlightSample | CheckAt.OnDemand, group: g => g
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
            .ReadOnly()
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
            .ReadOnly();
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1403" }));
  }

  [Test]
  public async Task WriteTimingsOnACapacityLimitedItem_AndReadTimingsOnAReadOnlyItem_AreSilent()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Written =>
          Item.Of<IEnumerable<Company>>("Written")
            .MaxWriters(1)
            .CheckEach(condition: c => c.Id.Length > 0, label: "id should not be blank", at: CheckAt.Promise);

        public object Raw =>
          Item.Of<IEnumerable<Company>>("Raw")
            .ReadOnly()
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
            .ReadOnly()
            .CheckWriteTarget();
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1407" }));
    Assert.That(diags[0].GetMessage(), Does.Contain(".ReadOnly()"));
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

  // ── Code-fix properties (Keep: the call's own at: once it's honorable) ──

  [Test]
  public async Task Ft1402_KeepsTheFullTierInsteadOfTheSample()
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

    // PreFlightFull | BeforeRead
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("18"));
  }

  [Test]
  public async Task Ft1402_FromTheGroupOnly_OffersNoKeep()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckGroup(at: CheckAt.PreFlightSample, group: g => g
              .Check(condition: r => r.RowCount().MustBe(1), label: "should hold one company"));
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1402" }));
    Assert.That(diags[0].Properties.ContainsKey("Keep"), Is.False);
  }

  [Test]
  public async Task Ft1403_KeepsTheNonWriteTimings()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .ReadOnly()
            .CheckEach(condition: c => c.Id != "", label: "ids should be set",
              at: CheckAt.BeforeWrite | CheckAt.BeforeRead);
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1403" }));
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("16"));
  }

  [Test]
  public async Task Ft1403_ACheckWithItsOwnWriteTimingInAnAutoGroup_Fires()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .ReadOnly()
            .CheckGroup(at: CheckAt.Auto, group: g => g
              .CheckEach(condition: c => c.Id != "", label: "ids should be set", at: CheckAt.AfterWrite));
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1403" }));
    Assert.That(diags[0].GetMessage(), Does.Contain("ids should be set"));
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("0"));
  }

  [Test]
  public async Task Ft1404_KeepsThePreFlightAndOnDemandTimings()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Reachable(ResourceChecks<Warehouse> r) =>
          r.Check(condition: (w, ct) => Task.FromResult(true), label: "warehouse should answer",
            at: CheckAt.PreFlightFull | CheckAt.BeforeRead);
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1404" }));
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("2"));
  }

  // ── FT1407 inside a group ─────────────────────────────────────────────

  [Test]
  public async Task AWriteTargetInAGroupOnAReadOnlyItem_FiresFt1407()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .ReadOnly()
            .CheckGroup(at: CheckAt.PreFlightFull, group: g => g.CheckExists().CheckWriteTarget());
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1407" }));
    Assert.That(diags[0].Properties["Fix"], Is.EqualTo("Remove"));
  }

  // ── FT1408 ────────────────────────────────────────────────────────────

  [Test]
  public async Task AnObservationOnAPreFlightSample_FiresFt1408()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .Observe(metric: rows => 1, label: "row count",
              at: CheckAt.PreFlightSample | CheckAt.OnDemand);
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1408" }));
    Assert.That(
      diags[0].GetMessage(),
      Does.Contain("row count").And.Contain("PreFlightSample").And.Contain("PreFlightFull")
    );
    // PreFlightFull | OnDemand
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("34"));
  }

  [Test]
  public async Task AnObservationAtAWriteTimingOnAReadOnlyItem_FiresFt1408()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .ReadOnly()
            .Observe(metric: rows => 1, label: "row count", at: CheckAt.AfterWrite);
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1408" }));
    Assert.That(diags[0].GetMessage(), Does.Contain(".ReadOnly()"));
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("0"));
  }

  [Test]
  public async Task ObservationsAtTimingsTheyCanRunAt_AreSilent()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .Observe(metric: rows => 1, label: "row count")
            .Observe(metric: rows => 2, label: "written", at: CheckAt.AfterWrite | CheckAt.OnDemand);

        public object Suppliers =>
          Item.Of<IEnumerable<Company>>("Suppliers")
            .ReadOnly()
            .Observe(metric: rows => 3, label: "read", at: CheckAt.PreFlightFull | CheckAt.BeforeRead);
        """
      )
    );

    Assert.That(diags, Is.Empty);
  }

  // ── FT1409 ────────────────────────────────────────────────────────────

  [Test]
  public async Task AGroupedCheckSharingNoTimingWithItsGroup_FiresFt1409()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckGroup(at: CheckAt.PreFlightFull | CheckAt.BeforeRead, group: g => g
              .CheckEach(condition: c => c.Id != "", label: "ids should be set", at: CheckAt.AfterWrite)
              .CheckExists(at: CheckAt.OnDemand));
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1409", "FT1409" }));
    Assert.That(
      diags[0].GetMessage(),
      Does.Contain("ids should be set")
        .And.Contain("AfterWrite")
        .And.Contain("PreFlightFull | BeforeRead")
    );
    Assert.That(diags[1].GetMessage(), Does.Contain("should exist"));
    Assert.That(diags[0].Properties["Keep"], Is.EqualTo("0"));
  }

  [Test]
  public async Task GroupedChecksSharingATiming_OrInAnAutoGroup_AreSilent()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckGroup(at: CheckAt.PreFlightFull | CheckAt.BeforeRead, group: g => g
              .CheckEach(condition: c => c.Id != "", label: "ids should be set",
                at: CheckAt.BeforeRead | CheckAt.AfterWrite))
            .CheckGroup(at: CheckAt.Auto, group: g => g
              .CheckEach(condition: c => c.Id != "", label: "ids should be short", at: CheckAt.AfterWrite));
        """
      )
    );

    Assert.That(diags, Is.Empty);
  }

  [Test]
  public async Task Ft1409_AutoOnOneSideOnly_AgainstATimingOutsideTheOther_Fires()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckGroup(at: CheckAt.Auto | CheckAt.OnDemand, group: g => g
              .CheckEach(condition: c => c.Id != "", label: "ids should be set",
                at: CheckAt.PreFlightFull));
        """
      )
    );

    Assert.That(diags.Select(d => d.Id), Is.EqualTo(new[] { "FT1409" }));
    Assert.That(
      diags[0].GetMessage(),
      Does.Contain("ids should be set")
        .And.Contain("PreFlightFull")
        .And.Contain("Auto | OnDemand")
        .And.Contain("role")
    );
  }

  [Test]
  public async Task Ft1409_AutoOnOneSide_WithTheOthersTimingsBesideIt_OrOnBoth_IsSilent()
  {
    var diags = await Analyze(
      Catalog(
        """
        public object Companies =>
          Item.Of<IEnumerable<Company>>("Companies")
            .CheckGroup(at: CheckAt.Auto | CheckAt.OnDemand, group: g => g
              .CheckEach(condition: c => c.Id != "", label: "ids should be set", at: CheckAt.OnDemand)
              .CheckEach(condition: c => c.Id != "x", label: "ids should not be x",
                at: CheckAt.Auto | CheckAt.AfterWrite));
        """
      )
    );

    Assert.That(diags, Is.Empty);
  }
}
