using Flowthru.Core.SourceGenerators.Algebra;
using Flowthru.Data.Catalog;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for the CS8509 suppressor that pairs with FT0001. C# reports
/// CS8509 on every switch over an abstract record, even a complete one;
/// the suppressor removes it only when the type is closed (private
/// constructor) and every case has an arm (ADR 0011).
/// </summary>
[TestFixture]
public class ExhaustiveClosedSumSuppressorTests
{
  private const string ClosedDeployment = """
    public abstract record Deployment
    {
      private Deployment() { }
      public sealed record Development : Deployment;
      public sealed record Staging : Deployment;
      public sealed record Production : Deployment;
    }
    """;

  // Same cases, but nothing stops a derivation outside the file.
  private const string OpenDeployment = """
    public abstract record Deployment
    {
      public sealed record Development : Deployment;
      public sealed record Staging : Deployment;
      public sealed record Production : Deployment;
    }
    """;

  private static string Source(string declaration, string arms) =>
    "namespace Sample\n{\n"
    + declaration
    + """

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

  private static async Task<List<string>> Cs8509Async(
    string source,
    params System.Reflection.Assembly[] references
  )
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new ExhaustiveClosedSumSuppressor(),
      source,
      references
    );
    return diags.Where("CS8509").Where(d => !d.IsSuppressed).Select(d => d.GetMessage()).ToList();
  }

  [Test]
  public async Task CompleteSwitchOverClosedType_SuppressesCs8509()
  {
    var source = Source(
      ClosedDeployment,
      """
      Deployment.Development => "parquet",
      Deployment.Staging => "postgres",
      Deployment.Production => "postgres",
      """
    );

    Assert.That(await Cs8509Async(source), Is.Empty);
  }

  [Test]
  public async Task OrPatternCompletesTheSwitch_SuppressesCs8509()
  {
    var source = Source(
      ClosedDeployment,
      """
      Deployment.Development => "parquet",
      Deployment.Staging or Deployment.Production => "postgres",
      """
    );

    Assert.That(await Cs8509Async(source), Is.Empty);
  }

  [Test]
  public async Task SwitchMissingACase_KeepsCs8509()
  {
    var source = Source(
      ClosedDeployment,
      """
      Deployment.Development => "parquet",
      Deployment.Production => "postgres",
      """
    );

    Assert.That(await Cs8509Async(source), Is.Not.Empty);
  }

  [Test]
  public async Task CompleteSwitchOverReferencedCoreSum_SuppressesCs8509()
  {
    // A closed sum from a referenced assembly: its private constructor
    // is not imported from metadata, so closedness must not depend on
    // seeing it.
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
          FlowSliceStrategy.All or FlowSliceStrategy.None => "trivial",
          FlowSliceStrategy.And => "and",
          FlowSliceStrategy.Or => "or",
          FlowSliceStrategy.Not => "not",
        };
      }
      """;

    var diags = await AnalyzerTestHarness.RunAsync(
      new ExhaustiveClosedSumSuppressor(),
      source,
      typeof(Flowthru.Flow.FlowSliceStrategy).Assembly
    );
    Assert.That(diags.Where("CS8509").ToList(), Is.Empty);
  }

  [Test]
  public async Task SwitchMissingAnUnsealedCase_KeepsCs8509()
  {
    // The runtime selects an unsealed case like any other, so a switch
    // without it is incomplete.
    var source = Source(
      """
      public abstract record Deployment
      {
        private Deployment() { }
        public sealed record Development : Deployment;
        public record Staging : Deployment;
        public sealed record Production : Deployment;
      }
      """,
      """
      Deployment.Development => "parquet",
      Deployment.Production => "postgres",
      """
    );

    Assert.That(await Cs8509Async(source), Is.Not.Empty);
  }

  [Test]
  public async Task CompleteSwitchOverClosedClassEnvironment_SuppressesCs8509()
  {
    var source = Source(
      """
      public abstract class Deployment : Flowthru.Data.Catalog.IClosedEnvironment
      {
        private Deployment() { }
        public sealed class Development : Deployment { }
        public sealed class Production : Deployment { }
      }
      """,
      """
      Deployment.Development => "parquet",
      Deployment.Production => "postgres",
      """
    );

    Assert.That(await Cs8509Async(source, typeof(CatalogAbstract).Assembly), Is.Empty);
  }

  [Test]
  public async Task CompleteSwitchOverOneCaseEnvironment_SuppressesCs8509()
  {
    var source = Source(
      """
      public abstract record Deployment : Flowthru.Data.Catalog.IClosedEnvironment
      {
        private Deployment() { }
        public sealed record Development : Deployment;
      }
      """,
      """
      Deployment.Development => "parquet",
      """
    );

    Assert.That(await Cs8509Async(source, typeof(CatalogAbstract).Assembly), Is.Empty);
  }

  [Test]
  public async Task CompleteSwitchOverOpenType_KeepsCs8509()
  {
    var source = Source(
      OpenDeployment,
      """
      Deployment.Development => "parquet",
      Deployment.Staging => "postgres",
      Deployment.Production => "postgres",
      """
    );

    Assert.That(await Cs8509Async(source), Is.Not.Empty);
  }
}
