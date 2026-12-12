using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// Each check runs at a set of timings (<see cref="CheckAt"/>),
/// declared with <c>at:</c> or derived (<c>Auto</c>) from the item's role in
/// the run and its binding's traits.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class CheckTimingTests
{
  public sealed record Company(string Id, decimal Rating);

  public sealed record Metrics(decimal R2Score);

  private static readonly BindingTraits Overwrites = BindingTraits.Default;

  // ── Declaring timings ─────────────────────────────────────────────────

  [Test]
  public void ACheckWithoutAt_IsAuto()
  {
    var anchor = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1");

    Assert.That(anchor.Checks.Single().At, Is.EqualTo(CheckAt.Auto));
  }

  [Test]
  public void EveryCheckKind_TakesAnExplicitSet()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(
        condition: c => c.Rating >= 0m,
        label: "rating should not be negative",
        at: CheckAt.PreFlightSample | CheckAt.BeforeRead
      )
      .Check(
        condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
        label: "ids should be unique",
        at: CheckAt.AfterWrite | CheckAt.OnDemand
      );
    var metrics = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m.R2Score <= 1m, label: "r2 should be at most 1", at: CheckAt.Promise);

    Assert.That(
      anchor.Checks.Select(c => (c.Kind, c.At)),
      Is.EqualTo(
        new[]
        {
          (CheckKind.Row, CheckAt.PreFlightSample | CheckAt.BeforeRead),
          (CheckKind.Dataset, CheckAt.AfterWrite | CheckAt.OnDemand),
        }
      )
    );
    Assert.That(metrics.Checks.Single().Kind, Is.EqualTo(CheckKind.Value));
    Assert.That(metrics.Checks.Single().At, Is.EqualTo(CheckAt.BeforeWrite | CheckAt.AfterWrite));
  }

  [Test]
  public void AGroup_GivesItsSetToEveryCheckInside()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
      .CheckGroup(
        at: CheckAt.PreFlightFull | CheckAt.BeforeRead,
        group: g =>
          g.Check(
              condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
              label: "ids should be unique"
            )
            .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
      );

    Assert.That(
      anchor.Checks.Select(c => (c.Label, c.At)),
      Is.EqualTo(
        new[]
        {
          ("rating should not be negative", CheckAt.Auto),
          ("ids should be unique", CheckAt.PreFlightFull | CheckAt.BeforeRead),
          ("should not be empty", CheckAt.PreFlightFull | CheckAt.BeforeRead),
        }
      )
    );
  }

  [Test]
  public void AnExplicitSetInsideAGroup_NarrowsTheGroupsSet()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckGroup(
        at: CheckAt.PreFlightFull | CheckAt.BeforeRead,
        group: g =>
          g.Check(
            condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
            label: "ids should be unique",
            at: CheckAt.BeforeRead | CheckAt.OnDemand
          )
      );

    Assert.That(anchor.Checks.Single().At, Is.EqualTo(CheckAt.BeforeRead));
  }

  [Test]
  public void AnExplicitSetDisjointFromItsGroup_IsRejectedAtDeclaration()
  {
    // An explicit set never widens. The two sets share no timing,
    // so the check could run nowhere; it must not fall back to Auto.
    // FT1409 reports this at build time; the runtime guard still has to hold.
    var anchor = Item.Of<IEnumerable<Company>>("Companies");

#pragma warning disable FT1409
    var thrown = Assert.Throws<ArgumentException>(
      () =>
        anchor.CheckGroup(
          at: CheckAt.PreFlightFull,
          group: g =>
            g.Check(
              condition: r => r.RowCount().MustBeGreaterThan(0),
              label: "should not be empty",
              at: CheckAt.OnDemand
            )
        )
    );
#pragma warning restore FT1409
    Assert.That(thrown!.Message, Does.Contain("should not be empty"));
  }

  [Test]
  public void AnObservationInsideAGroup_IsRejectedAtDeclaration()
  {
    // A group keeps only checks and built-ins; an observation declared in it
    // would otherwise vanish without a word.
    var anchor = Item.Of<IEnumerable<Company>>("Companies");

    var thrown = Assert.Throws<InvalidOperationException>(
      () =>
        anchor.CheckGroup(
          at: CheckAt.PreFlightFull,
          group: g => g.Observe(metric: r => r.Count(), label: "row count")
        )
    );
    Assert.That(thrown!.Message, Does.Contain("row count").And.Contain("Observe"));
  }

  [Test]
  public void AConstraintOrBindingInsideAGroup_IsRejectedAtDeclaration()
  {
    // Like an observation, a constraint or binding declared in a group would
    // otherwise vanish without a word.
    var anchor = Item.Of<IEnumerable<Company>>("Companies");

    var thrown = Assert.Throws<InvalidOperationException>(
      () =>
        anchor.CheckGroup(
          at: CheckAt.PreFlightFull,
          group: g => g.ReadOnly().MaxWriters(1).Bind(b => b.Memory())
        )
    );
    // An opt-in (.Transient(), .Streamable(), …) changes the anchor's type, so
    // a group that declares one doesn't compile.
    Assert.That(
      thrown!.Message,
      Does.Contain("ReadOnly()").And.Contain("MaxWriters(1)").And.Contain("Bind(…)")
    );
  }

  [Test]
  public void AnAutoGroup_KeepsAnExplicitSetInside()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckGroup(
        at: CheckAt.Auto,
        group: g =>
          g.Check(
            condition: r => r.RowCount().MustBeGreaterThan(0),
            label: "should not be empty",
            at: CheckAt.OnDemand
          )
      );

    Assert.That(anchor.Checks.Single().At, Is.EqualTo(CheckAt.OnDemand));
  }

  [Test]
  public void AGroupsChecks_AreValidatedAgainstTheItemsOtherChecks()
  {
    var anchor = Item.Of<Metrics>("Metrics")
      .Check(condition: m => m.R2Score <= 1m, label: "r2 should be at most 1");

    Assert.Throws<ArgumentException>(
      () =>
        anchor.CheckGroup(
          at: CheckAt.OnDemand,
          group: g => g.Check(condition: m => true, label: "r2 should be at most 1")
        )
    );
  }

  [Test]
  public void AutoInsideAnAutoGroup_KeepsAutoAndTheSharedTimings()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckGroup(
        at: CheckAt.Auto | CheckAt.OnDemand | CheckAt.AfterWrite,
        group: g =>
          g.Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
            .Check(
              condition: r => r.RowCount().MustBeGreaterThan(1),
              label: "should hold two rows",
              at: CheckAt.Auto | CheckAt.OnDemand
            )
      );

    Assert.That(
      anchor.Checks.Select(c => c.At),
      Is.EqualTo(
        new[]
        {
          CheckAt.Auto | CheckAt.OnDemand | CheckAt.AfterWrite,
          CheckAt.Auto | CheckAt.OnDemand,
        }
      )
    );
  }

  [Test]
  public void AnExplicitSetInsideAnAutoAndGroup_KeepsWhatTheGroupNames()
  {
    var anchor = Item.Of<IEnumerable<Company>>("Companies")
      .CheckGroup(
        at: CheckAt.Auto | CheckAt.OnDemand,
        group: g =>
          g.Check(
            condition: r => r.RowCount().MustBeGreaterThan(0),
            label: "should not be empty",
            at: CheckAt.OnDemand
          )
      );

    Assert.That(anchor.Checks.Single().At, Is.EqualTo(CheckAt.OnDemand));
  }

  [Test]
  public void AutoOnOneSideOnly_AgainstATimingOutsideTheOther_IsRejected()
  {
    // Whether Auto covers PreFlightFull depends on the item's role, so no
    // single set can be declared. FT1409 reports it at build time.
    var anchor = Item.Of<IEnumerable<Company>>("Companies");

#pragma warning disable FT1409
    var thrown = Assert.Throws<ArgumentException>(
      () =>
        anchor.CheckGroup(
          at: CheckAt.Auto | CheckAt.OnDemand,
          group: g =>
            g.Check(
              condition: r => r.RowCount().MustBeGreaterThan(0),
              label: "should not be empty",
              at: CheckAt.PreFlightFull
            )
        )
    );
#pragma warning restore FT1409
    Assert.That(thrown!.Message, Does.Contain("should not be empty"));
  }

  [Test]
  public void AutoAndOnDemand_IsTheDerivedTimingsPlusOnDemand()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Dataset,
      CheckAt.Auto | CheckAt.OnDemand,
      new ItemRole.Unwritten(),
      Overwrites
    );

    Assert.That(
      resolved,
      Is.EqualTo(
        new ResolvedTimings(
          CheckAt.PreFlightFull | CheckAt.BeforeRead | CheckAt.OnDemand,
          CheckTimings.None
        )
      )
    );
  }

  [Test]
  public void AutoAndATimingTheRoleCantHonor_ReportsOnlyThatTiming()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Row,
      CheckAt.Auto | CheckAt.AfterWrite,
      new ItemRole.Unwritten(),
      Overwrites
    );

    Assert.That(
      resolved,
      Is.EqualTo(
        new ResolvedTimings(CheckAt.PreFlightSample | CheckAt.BeforeRead, CheckAt.AfterWrite)
      )
    );
  }

  [Test]
  public void TheEmptySet_RunsNowhere()
  {
    Assert.That(
      CheckTimings.Resolve(CheckKind.Row, CheckTimings.None, new ItemRole.Unwritten(), Overwrites),
      Is.EqualTo(new ResolvedTimings(CheckTimings.None, CheckTimings.None))
    );
  }

  [TestCase(CheckAt.Auto, true, CheckTimings.None)]
  [TestCase(CheckAt.Auto | CheckAt.OnDemand, true, CheckAt.OnDemand)]
  [TestCase(CheckAt.OnDemand, false, CheckAt.OnDemand)]
  public void DerivesAndExplicit_SplitASet(CheckAt at, bool derives, CheckAt named)
  {
    Assert.That(CheckTimings.Derives(at), Is.EqualTo(derives));
    Assert.That(CheckTimings.Explicit(at), Is.EqualTo(named));
  }

  // ── Auto, per role and binding ────────────────────────────────────────

  [TestCase(CheckKind.Value, CheckAt.PreFlightSample)]
  [TestCase(CheckKind.Row, CheckAt.PreFlightSample)]
  [TestCase(CheckKind.Dataset, CheckAt.PreFlightFull)]
  public void Auto_OnAConfigurationItem_IsPreFlight(CheckKind kind, CheckAt expected)
  {
    var resolved = CheckTimings.Resolve(
      kind,
      CheckAt.Auto,
      new ItemRole.Configuration(),
      Overwrites
    );

    Assert.That(resolved.At, Is.EqualTo(expected));
    Assert.That(resolved.Unhonored, Is.EqualTo(CheckTimings.None));
  }

  [TestCase(CheckKind.Value, CheckAt.PreFlightSample | CheckAt.BeforeRead)]
  [TestCase(CheckKind.Row, CheckAt.PreFlightSample | CheckAt.BeforeRead)]
  [TestCase(CheckKind.Dataset, CheckAt.PreFlightFull | CheckAt.BeforeRead)]
  public void Auto_OnAnItemTheRunDoesNotWrite_IsPreFlightPlusBeforeRead(
    CheckKind kind,
    CheckAt expected
  )
  {
    var resolved = CheckTimings.Resolve(kind, CheckAt.Auto, new ItemRole.Unwritten(), Overwrites);

    Assert.That(resolved.At, Is.EqualTo(expected));
  }

  [Test]
  public void Auto_OnAWrittenItemThatOverwritesLosslessly_IsBeforeWrite()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Dataset,
      CheckAt.Auto,
      new ItemRole.Written(),
      Overwrites
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.BeforeWrite));
  }

  [TestCase(WriteMode.Append, false)]
  [TestCase(WriteMode.Merge, false)]
  [TestCase(WriteMode.Overwrite, true)]
  public void Auto_OnAWrittenItemThatAppendsMergesOrLoses_AddsAfterWrite(WriteMode mode, bool lossy)
  {
    var traits = new BindingTraits { WriteMode = mode, LossyRoundTrip = lossy };

    var resolved = CheckTimings.Resolve(
      CheckKind.Row,
      CheckAt.Auto,
      new ItemRole.Written(),
      traits
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.Promise));
  }

  [Test]
  public void Auto_OnAMemoryBoundItem_IsBeforeWriteOnly()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Row,
      CheckAt.Auto,
      new ItemRole.Memory(),
      BindingTraits.Memory
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.BeforeWrite));
  }

  // ── Explicit sets narrow ──────────────────────────────────────────────

  [Test]
  public void AnExplicitSet_KeepsOnlyThePossibleCells_AndReportsTheRest()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Row,
      CheckAt.PreFlightSample | CheckAt.BeforeWrite | CheckAt.BeforeRead,
      new ItemRole.Unwritten(),
      Overwrites
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.PreFlightSample | CheckAt.BeforeRead));
    Assert.That(resolved.Unhonored, Is.EqualTo(CheckAt.BeforeWrite));
  }

  [Test]
  public void ADatasetCheck_CannotRunOnASample()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Dataset,
      CheckAt.PreFlightSample | CheckAt.OnDemand,
      new ItemRole.Unwritten(),
      Overwrites
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.OnDemand));
    Assert.That(resolved.Unhonored, Is.EqualTo(CheckAt.PreFlightSample));
  }

  [Test]
  public void AWrittenItem_IsNotCheckedAtPreFlight()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Row,
      CheckAt.PreFlightSample | CheckAt.AfterWrite,
      new ItemRole.Written(),
      Overwrites
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(resolved.Unhonored, Is.EqualTo(CheckAt.PreFlightSample));
  }

  [Test]
  public void OnAMemoryBinding_AfterWrite_CollapsesIntoBeforeWrite()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Row,
      CheckAt.AfterWrite,
      new ItemRole.Memory(),
      BindingTraits.Memory
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(resolved.Unhonored, Is.EqualTo(CheckTimings.None));
  }

  /// <summary>
  /// Timing resolution collapses only <c>AfterWrite</c> on a memory binding; an explicit
  /// <c>BeforeRead</c> can't happen there and is reported, not rewritten.
  /// </summary>
  [Test]
  public void OnAMemoryBinding_AnExplicitBeforeRead_IsUnhonored()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Row,
      CheckAt.AfterWrite | CheckAt.BeforeRead,
      new ItemRole.Memory(),
      BindingTraits.Memory
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.BeforeWrite));
    Assert.That(resolved.Unhonored, Is.EqualTo(CheckAt.BeforeRead));
  }

  [Test]
  public void AnExplicitSet_NeverAddsACell()
  {
    var resolved = CheckTimings.Resolve(
      CheckKind.Row,
      CheckAt.OnDemand,
      new ItemRole.Written(),
      new BindingTraits { WriteMode = WriteMode.Append }
    );

    Assert.That(resolved.At, Is.EqualTo(CheckAt.OnDemand));
  }
}
