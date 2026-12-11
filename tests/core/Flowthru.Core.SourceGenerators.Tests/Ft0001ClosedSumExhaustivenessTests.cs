using Flowthru.Core.SourceGenerators.Algebra;
using Flowthru.Flow;
using Flowthru.Validation.Runtime;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Positive + negative tests for FT0001 — closed-sum exhaustiveness.
/// Phase 6 done-criterion: every active analyzer ID has at least
/// one positive (analyzer fires on bad code) and one negative
/// (analyzer silent on good code) test passing.
/// </summary>
[TestFixture]
public class Ft0001ClosedSumExhaustivenessTests
{
  // Sample sum used as a self-contained closed-sum input. Mirrors the
  // canonical Flowthru shape (abstract umbrella + private ctor + nested
  // sealed records) without dragging the real RuntimeError into the
  // test compilation, which keeps fixtures readable and bounded.
  private const string SampleSumDeclaration = """
    namespace Sample;

    public abstract record Outcome
    {
      private Outcome() { }
      public sealed record Win(int Amount) : Outcome;
      public sealed record Loss(string Reason) : Outcome;
      public sealed record Draw : Outcome;
    }
    """;

  // ── Positive — analyzer fires ──────────────────────────────────────────

  [Test]
  public async Task SwitchExpressionMissingACase_FiresFt0001()
  {
    var source =
      SampleSumDeclaration
      + """

        namespace Sample;

        public static class Consumer
        {
          public static int Score(Outcome o) => o switch
          {
            Outcome.Win w => w.Amount,
            Outcome.Loss l => 0,
            // Outcome.Draw deliberately omitted — FT0001 should fire.
          };
        }
        """;

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    Assert.That(
      diags.Where("FT0001").ToList(),
      Is.Not.Empty,
      "FT0001 should fire when Outcome.Draw is omitted from the switch expression. "
        + "Got: "
        + string.Join(", ", diags.Select(d => d.Id))
    );
  }

  // ── Negative — analyzer silent ─────────────────────────────────────────

  [Test]
  public async Task SwitchExpressionWithEveryCase_NoFt0001()
  {
    var source =
      SampleSumDeclaration
      + """

        namespace Sample;

        public static class Consumer
        {
          public static int Score(Outcome o) => o switch
          {
            Outcome.Win w => w.Amount,
            Outcome.Loss l => 0,
            Outcome.Draw => 1,
          };
        }
        """;

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    Assert.That(
      diags.Where("FT0001").ToList(),
      Is.Empty,
      "FT0001 should be silent when every nested sealed record case has an arm."
    );
  }

  [Test]
  public async Task SwitchExpressionMissingACaseBehindValueDiscardArm_FiresFt0001()
  {
    // ADR 0011: a missing case is an error "with or without a `_` arm".
    // A `_` arm that produces a value hides a forgotten case just as
    // `_ => throw` does, so it covers nothing.
    var source =
      SampleSumDeclaration
      + """

        namespace Sample;

        public static class Consumer
        {
          public static int Score(Outcome o) => o switch
          {
            Outcome.Win w => w.Amount,
            _ => 0,
          };
        }
        """;

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    var missing = diags.Where("FT0001").Select(d => d.GetMessage()).ToList();
    Assert.That(missing, Has.Count.EqualTo(2));
    Assert.That(missing, Has.Some.Contains("'Loss'"));
    Assert.That(missing, Has.Some.Contains("'Draw'"));
  }

  [Test]
  public async Task SwitchExpressionWithEveryCaseAndValueDiscardArm_NoFt0001()
  {
    // A `_` arm is harmless when every case already has an arm.
    var source =
      SampleSumDeclaration
      + """

        namespace Sample;

        public static class Consumer
        {
          public static int Score(Outcome o) => o switch
          {
            Outcome.Win w => w.Amount,
            Outcome.Loss l => 0,
            Outcome.Draw => 1,
            _ => 2,
          };
        }
        """;

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    Assert.That(diags.Where("FT0001").ToList(), Is.Empty);
  }

  [Test]
  public async Task SwitchExpressionWithEveryCaseAndDiscardArm_NoFt0001()
  {
    // A throwing `_` arm does not opt out of FT0001 (ADR 0011), but
    // it is harmless when every case already has an arm.
    var source =
      SampleSumDeclaration
      + """

        namespace Sample;

        public static class Consumer
        {
          public static int Score(Outcome o) => o switch
          {
            Outcome.Win w => w.Amount,
            Outcome.Loss l => 0,
            Outcome.Draw => 1,
            _ => throw new System.InvalidOperationException(),
          };
        }
        """;

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    Assert.That(diags.Where("FT0001").ToList(), Is.Empty);
  }

  [Test]
  public async Task SwitchOverNonClosedSum_NoFt0001()
  {
    // Generic int switch isn't a closed sum — no FT0001 should fire.
    var source = """
      namespace Sample;

      public static class Consumer
      {
        public static string Categorize(int x) => x switch
        {
          0 => "zero",
          > 0 => "positive",
          _ => "negative",
        };
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    Assert.That(diags.Where("FT0001").ToList(), Is.Empty);
  }

  // ── Closed environment types (ADR 0011) ────────────────────────────────

  // The shape a multi-environment catalog declares: abstract record,
  // private constructor, nested sealed cases. Consumers read arms
  // through `using static` so they write `Development =>`.
  private const string DeploymentDeclaration = """
    namespace Sample
    {
      public abstract record Deployment
      {
        private Deployment() { }
        public sealed record Development : Deployment;
        public sealed record Staging : Deployment;
        public sealed record Production : Deployment;
      }
    }
    """;

  private static string DeploymentConsumer(string arms) =>
    DeploymentDeclaration
    + """

      namespace Sample
      {
        using static Sample.Deployment;

        public static class Consumer
        {
          public static string Pick(Deployment env) => env switch
          {
      """
    + arms
    + """

          };
        }
      }
      """;

  [Test]
  public async Task OrPatternCoversBothCases_NoFt0001()
  {
    var source = DeploymentConsumer(
      """
      Development => "parquet",
      Staging or Production => "postgres",
      """
    );

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    Assert.That(
      diags.Where("FT0001").ToList(),
      Is.Empty,
      "An or-pattern arm covers each of its cases. Got: "
        + string.Join(", ", diags.Select(d => d.Id + ": " + d.GetMessage()))
    );
  }

  [Test]
  public async Task EnvironmentSwitchMissingACase_FiresFt0001NamingIt()
  {
    var source = DeploymentConsumer(
      """
      Development => "parquet",
      Production => "postgres",
      """
    );

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    var ft0001 = diags.Where("FT0001").ToList();
    Assert.That(ft0001, Has.Count.EqualTo(1));
    Assert.That(ft0001[0].GetMessage(), Does.Contain("'Staging'"));
    Assert.That(ft0001[0].Severity, Is.EqualTo(DiagnosticSeverity.Error));
  }

  [Test]
  public async Task EnvironmentSwitchMissingACaseBehindDiscard_FiresFt0001()
  {
    // `_ => throw` is the unreachable workaround CS8509 forced on
    // closed sums. ADR 0011: it must not hide a forgotten case.
    var source = DeploymentConsumer(
      """
      Development => "parquet",
      _ => throw new System.InvalidOperationException(),
      """
    );

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    var missing = diags.Where("FT0001").Select(d => d.GetMessage()).ToList();
    Assert.That(missing, Has.Count.EqualTo(2));
    Assert.That(missing, Has.Some.Contains("'Staging'"));
    Assert.That(missing, Has.Some.Contains("'Production'"));
  }

  [Test]
  public async Task GuardedArmDoesNotCoverItsCase_FiresFt0001()
  {
    var source = DeploymentConsumer(
      """
      Development => "parquet",
      Staging when System.DateTime.Now.Year > 2000 => "postgres",
      Production => "postgres",
      """
    );

    var diags = await AnalyzerTestHarness.RunAsync(new ClosedSumExhaustivenessAnalyzer(), source);
    Assert.That(
      diags.Where("FT0001").Select(d => d.GetMessage()).ToList(),
      Has.One.Contains("'Staging'")
    );
  }

  // ── The case set is the runtime's ──────────────────────────────────────

  // SelectEnvironment accepts every non-abstract type nested in the
  // environment type and deriving from it, sealed or not, record or class.
  // The analyzer counts the same set.

  private static async Task<List<string>> MissingCasesAsync(string source)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new ClosedSumExhaustivenessAnalyzer(),
      source,
      typeof(Flowthru.Data.Catalog.CatalogAbstract).Assembly
    );
    var errors = diags
      .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("CS"))
      .ToList();
    Assert.That(errors, Is.Empty, string.Join("\n", errors.Select(d => d.ToString())));
    return diags.Where("FT0001").Select(d => d.GetMessage()).ToList();
  }

  [Test]
  public async Task UnsealedRecordCaseMissingFromTheSwitch_FiresFt0001()
  {
    var missing = await MissingCasesAsync(
      """
      using Flowthru.Data.Catalog;
      using static Sample.Deployment;

      namespace Sample;

      public abstract record Deployment : IClosedEnvironment
      {
        private Deployment() { }
        public sealed record Development : Deployment;
        public record Staging : Deployment;
        public sealed record Production : Deployment;
      }

      public static class Consumer
      {
        public static string Pick(Deployment env) => env switch
        {
          Development => "parquet",
          Production => "postgres",
        };
      }
      """
    );

    Assert.That(missing, Has.Count.EqualTo(1));
    Assert.That(missing[0], Does.Contain("'Staging'"));
  }

  [Test]
  public async Task NestedClassCaseMissingFromTheSwitch_FiresFt0001()
  {
    var missing = await MissingCasesAsync(
      """
      using Flowthru.Data.Catalog;
      using static Sample.Deployment;

      namespace Sample;

      public abstract class Deployment : IClosedEnvironment
      {
        private Deployment() { }
        public sealed class Development : Deployment { }
        public sealed class Staging : Deployment { }
        public class Production : Deployment { }
      }

      public static class Consumer
      {
        public static string Pick(Deployment env) => env switch
        {
          Development => "parquet",
          Staging => "postgres",
          _ => "postgres",
        };
      }
      """
    );

    Assert.That(missing, Has.Count.EqualTo(1));
    Assert.That(missing[0], Does.Contain("'Production'"));
  }

  [Test]
  public async Task OneCaseEnvironmentSwitchedOnlyByDiscard_FiresFt0001()
  {
    var missing = await MissingCasesAsync(
      """
      using Flowthru.Data.Catalog;

      namespace Sample;

      public abstract record Deployment : IClosedEnvironment
      {
        private Deployment() { }
        public sealed record Development : Deployment;
      }

      public static class Consumer
      {
        public static string Pick(Deployment env) => env switch
        {
          _ => "parquet",
        };
      }
      """
    );

    Assert.That(missing, Has.Count.EqualTo(1));
    Assert.That(missing[0], Does.Contain("'Development'"));
  }

  [Test]
  public async Task OneNestedDerivationOfAPlainAbstractRecord_IsNotASum()
  {
    // Without the environment marker, one nested derivation is no evidence
    // of a closed sum, so a discard arm stays legal.
    var missing = await MissingCasesAsync(
      """
      namespace Sample;

      public abstract record Shape
      {
        public sealed record Circle : Shape;
      }

      public static class Consumer
      {
        public static int Sides(Shape s) => s switch
        {
          _ => 0,
        };
      }
      """
    );

    Assert.That(missing, Is.Empty);
  }

  // ── Real Core closed sum ───────────────────────────────────────────────

  // ── FlowSliceStrategy.Not (Phase 2) regression ─────────────────────────

  [Test]
  public async Task FlowSliceStrategyMissingNotCase_FiresFt0001()
  {
    // After Phase 2 introduces FlowSliceStrategy.Not, any switch over
    // FlowSliceStrategy that omits the Not arm must trip FT0001. This is
    // the analyzer-regression test the RFC explicitly calls out.
    var source = """
      using Flowthru.Flow;

      namespace Sample;

      public static class Consumer
      {
        public static string Describe(FlowSliceStrategy s) => s switch
        {
          FlowSliceStrategy.From => "from",
          FlowSliceStrategy.To => "to",
          FlowSliceStrategy.Only => "only",
          FlowSliceStrategy.Flows => "flows",
          FlowSliceStrategy.All => "all",
          FlowSliceStrategy.None => "none",
          FlowSliceStrategy.And => "and",
          FlowSliceStrategy.Or => "or",
          // FlowSliceStrategy.Not deliberately omitted — FT0001 should fire.
        };
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(
      new ClosedSumExhaustivenessAnalyzer(),
      source,
      typeof(FlowSliceStrategy).Assembly
    );
    var ft0001 = diags.Where("FT0001").ToList();
    Assert.That(
      ft0001,
      Is.Not.Empty,
      "FT0001 must fire when a switch over FlowSliceStrategy omits the Not case. "
        + "Got: "
        + string.Join(", ", diags.Select(d => d.Id + ": " + d.GetMessage()))
    );
    Assert.That(
      ft0001.Any(d => d.GetMessage().Contains("Not")),
      Is.True,
      "The FT0001 diagnostic message should call out the missing 'Not' case specifically."
    );
  }

  [Test]
  public async Task RuntimeErrorMissingExtensionVariant_FiresFt0001()
  {
    var source = """
      using Flowthru.Validation.Runtime;

      namespace Sample;

      public static class Consumer
      {
        public static string Render(RuntimeError error) => error switch
        {
          RuntimeError.External e => e.Message,
          RuntimeError.StepFailed s => s.Message,
          RuntimeError.Cancelled c => c.Message,
          RuntimeError.InvariantViolated v => v.Message,
          // RuntimeError.ExtensionError missing.
        };
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(
      new ClosedSumExhaustivenessAnalyzer(),
      source,
      typeof(RuntimeError).Assembly
    );
    Assert.That(
      diags.Where("FT0001").ToList(),
      Is.Not.Empty,
      "Real-world consumer of RuntimeError that omits ExtensionError should trip FT0001."
    );
  }
}
