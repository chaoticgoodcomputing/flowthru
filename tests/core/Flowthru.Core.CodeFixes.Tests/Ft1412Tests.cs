using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1412 code fix: an environment case without a public
/// parameterless constructor gets one, by making its parameterless
/// constructor public, dropping its primary-constructor parameters, or adding
/// an empty constructor.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1412Tests
{
  private static string Consumer(string cases) =>
    $$"""
      namespace System.Runtime.CompilerServices
      {
          internal static class IsExternalInit { }
      }

      namespace Flowthru.Data.Catalog
      {
          public interface IClosedEnvironment { }
      }

      namespace TestProject
      {
          using Flowthru.Data.Catalog;

          public abstract record Deployment : IClosedEnvironment
          {
      {{cases}}
          }
      }
      """;

  private static Task Verify(string source, string fixedSource) =>
    new CSharpCodeFixTest<
      EnvironmentCaseConstructorAnalyzer,
      Ft1412AddParameterlessConstructorFix,
      NUnit4Verifier
    >
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  [Test]
  public async Task APrivateParameterlessConstructor_BecomesPublic()
  {
    await Verify(
      Consumer(
        """
                public sealed record {|FT1412:Production|} : Deployment
                {
                    private Production() { }
                }
        """
      ),
      Consumer(
        """
                public sealed record Production : Deployment
                {
                    public Production() { }
                }
        """
      )
    );
  }

  [Test]
  public async Task PrimaryConstructorParameters_AreDropped()
  {
    await Verify(
      Consumer(
        """
                public sealed record {|FT1412:Production|}(string Region) : Deployment;
        """
      ),
      Consumer(
        """
                public sealed record Production : Deployment;
        """
      )
    );
  }

  [Test]
  public async Task ACaseWithOnlyParameterisedConstructors_GetsAnEmptyOne()
  {
    await Verify(
      Consumer(
        """
                public sealed record {|FT1412:Production|} : Deployment
                {
                    public Production(string region) { }
                }
        """
      ),
      Consumer(
        """
                public sealed record Production : Deployment
                {
                    public Production()
                    {
                    }

                    public Production(string region) { }
                }
        """
      )
    );
  }
}
