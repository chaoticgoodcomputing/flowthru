using Flowthru.Core.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Flowthru.Tests.Helpers;
using Microsoft.CodeAnalysis.CSharp.Testing;

namespace Flowthru.Core.CodeFixes.Tests;

/// <summary>
/// Tests for the FT1413 code fix: an unsealed environment case becomes
/// <c>sealed</c>, keeping its other modifiers in order.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class Ft1413Tests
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
              private Deployment() { }

      {{cases}}
          }
      }
      """;

  private static Task Verify(string source, string fixedSource) =>
    new CSharpCodeFixTest<UnsealedEnvironmentCaseAnalyzer, Ft1413SealCaseFix, NUnit4Verifier>
    {
      TestCode = source,
      FixedCode = fixedSource,
    }.RunAsync();

  [Test]
  public async Task AnUnsealedRecordCase_BecomesSealed()
  {
    await Verify(
      Consumer(
        """
                public sealed record Development : Deployment;
                public record {|FT1413:Staging|} : Deployment;
        """
      ),
      Consumer(
        """
                public sealed record Development : Deployment;
                public sealed record Staging : Deployment;
        """
      )
    );
  }

  [Test]
  public async Task APartialCaseWithDocComment_KeepsItsTriviaAndModifiers()
  {
    await Verify(
      Consumer(
        """
                /// <summary>Production.</summary>
                public partial record {|FT1413:Production|} : Deployment;
        """
      ),
      Consumer(
        """
                /// <summary>Production.</summary>
                public sealed partial record Production : Deployment;
        """
      )
    );
  }
}
