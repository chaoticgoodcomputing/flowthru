using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Tests;

/// <summary>
/// Tests for <see cref="EnvironmentCaseConstructorAnalyzer"/>, the
/// <c>FT1412</c> analyzer. ADR 0011: the host selects an environment by its
/// case name and creates the case, so every case needs a public parameterless
/// constructor.
/// </summary>
[TestFixture]
public class Ft1412EnvironmentCaseConstructorAnalyzerTests
{
  private const string Stubs = """
    namespace Flowthru.Data.Catalog
    {
      public interface IClosedEnvironment { }
    }
    """;

  private static async Task<List<Diagnostic>> Ft1412(string source)
  {
    var diags = await AnalyzerTestHarness.RunAsync(
      new EnvironmentCaseConstructorAnalyzer(),
      new[] { Stubs, source }
    );
    Assert.That(
      diags.Where(d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("CS")),
      Is.Empty,
      "The fixture itself must compile."
    );
    return diags.Where("FT1412").ToList();
  }

  private static string Environment(string cases) =>
    $$"""
      using Flowthru.Data.Catalog;

      public abstract record Deployment : IClosedEnvironment
      {
      {{cases}}
      }
      """;

  [TestCase("public sealed record Development : Deployment;")]
  [TestCase("public sealed record Development : Deployment { public Development() { } }")]
  [TestCase("public sealed class Holder { private Holder(int x) { } }")]
  [TestCase("public abstract record Cloud : Deployment { protected Cloud(int x) { } }")]
  [TestCase(
    "public sealed record Development : Deployment { public Development() { } public Development(int x) { } }"
  )]
  public async Task ACaseWithAPublicParameterlessConstructor_OrANonCase_IsQuiet(string cases)
  {
    Assert.That(await Ft1412(Environment(cases)), Is.Empty);
  }

  [TestCase("public sealed record Production(string Region) : Deployment;")]
  [TestCase("public sealed record Production : Deployment { private Production() { } }")]
  [TestCase("public sealed record Production : Deployment { internal Production() { } }")]
  [TestCase(
    "public sealed record Production : Deployment { public Production(string region) { } }"
  )]
  public async Task ACaseWithoutAPublicParameterlessConstructor_FiresFt1412(string cases)
  {
    var diags = await Ft1412(Environment(cases));

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].Severity, Is.EqualTo(DiagnosticSeverity.Error));
    Assert.That(
      diags[0].GetMessage(),
      Is.EqualTo(
        "Environment case 'Production' of 'Deployment' needs a public parameterless constructor: "
          + "the host creates the case it selects by name, and environment cases carry no dependencies"
      )
    );
    var span = diags[0].Location.SourceSpan;
    Assert.That(
      diags[0].Location.SourceTree!.ToString().Substring(span.Start, span.Length),
      Is.EqualTo("Production")
    );
  }

  [Test]
  public async Task AClassEnvironmentType_IsAnalyzedToo()
  {
    var diags = await Ft1412(
      """
      using Flowthru.Data.Catalog;

      public abstract class Deployment : IClosedEnvironment
      {
        public sealed class Development : Deployment { }
        public sealed class Production : Deployment { private Production() { } }
      }
      """
    );

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].GetMessage(), Does.Contain("'Production'"));
  }

  [Test]
  public async Task AnInterfaceEnvironmentType_IsAnalyzedToo()
  {
    var diags = await Ft1412(
      """
      using Flowthru.Data.Catalog;

      public interface IDeployment : IClosedEnvironment
      {
        public sealed class Development : IDeployment { }
        public sealed class Production : IDeployment { private Production() { } }
      }
      """
    );

    Assert.That(diags, Has.Count.EqualTo(1));
    Assert.That(diags[0].GetMessage(), Does.Contain("'Production' of 'IDeployment'"));
  }

  [Test]
  public async Task ACaseOfANonEnvironmentType_IsQuiet()
  {
    var diags = await Ft1412(
      """
      public abstract record Shape
      {
        public sealed record Circle(double Radius) : Shape;
      }
      """
    );

    Assert.That(diags, Is.Empty);
  }
}
