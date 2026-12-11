using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="UnsealedEnvironmentCaseAnalyzer"/>, the <c>FT1413</c>
/// analyzer: an environment case that isn't sealed is still a case, but a
/// type deriving from it would be selectable too and miss every switch.
/// </summary>
[TestFixture]
public class Ft1413UnsealedEnvironmentCaseAnalyzerTests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
      public interface IClosedEnvironment { }
    }
    """;

  private static async Task<List<Diagnostic>> Ft1413(string source)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new UnsealedEnvironmentCaseAnalyzer(),
      new[] { Stubs, source }
    );
    Assert.That(
      diags.Where(d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("CS")),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where("FT1413").ToList();
  }

  private static string RecordEnvironment(string cases) =>
    $$"""
      using Flowthru.Data.Catalog;

      public abstract record Deployment : IClosedEnvironment
      {
        private Deployment() { }
      {{cases}}
      }
      """;

  private static string ClassEnvironment(string cases) =>
    $$"""
      using Flowthru.Data.Catalog;

      public abstract class Deployment : IClosedEnvironment
      {
        private Deployment() { }
      {{cases}}
      }
      """;

  [Test]
  public async Task AnUnsealedRecordCase_WarnsFt1413()
  {
    var diags = await Ft1413(
      RecordEnvironment(
        """
        public sealed record Development : Deployment;
        public record Staging : Deployment;
        """
      )
    );

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].Severity, Is.EqualTo(DiagnosticSeverity.Warning));
    Assert.That(diags[0].GetMessage(), Does.Contain("'Staging'").And.Contain("'Deployment'"));
  }

  [Test]
  public async Task AnUnsealedClassCase_WarnsFt1413()
  {
    var diags = await Ft1413(
      ClassEnvironment(
        """
        public sealed class Development : Deployment { }
        public class Production : Deployment { }
        """
      )
    );

    Assert.That(diags.Select(d => d.GetMessage()), Has.One.Contains("'Production'"));
  }

  [TestCase("public sealed record Development : Deployment;")]
  [TestCase("public abstract record Cloud : Deployment; public sealed record Staging : Cloud;")]
  [TestCase("public sealed record Development : Deployment; public class Helper { }")]
  public async Task SealedCasesAndNonCases_AreQuiet(string cases)
  {
    Assert.That(await Ft1413(RecordEnvironment(cases)), Is.Empty);
  }

  [Test]
  public async Task ACaseAnotherCaseDerivesFrom_IsQuiet()
  {
    // Sealing it would break the derived case, so there is nothing to fix.
    var diags = await Ft1413(
      RecordEnvironment(
        """
        public record Cloud : Deployment;
        public sealed record Staging : Cloud;
        """
      )
    );

    Assert.That(diags, Is.Empty);
  }

  [Test]
  public async Task AnUnsealedNestedRecordOfAPlainAbstractRecord_IsQuiet()
  {
    var diags = await Ft1413(
      """
      public abstract record Shape
      {
        public record Circle : Shape;
        public record Square : Shape;
      }
      """
    );

    Assert.That(diags, Is.Empty);
  }
}
