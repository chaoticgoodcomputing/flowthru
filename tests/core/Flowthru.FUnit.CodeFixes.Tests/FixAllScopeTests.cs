using Flowthru.Tests.Helpers;

namespace Flowthru.FUnit.CodeFixes.Tests;

/// <summary>
/// Every code fix in Flowthru.FUnit.CodeFixes supports Fix All at solution
/// scope, so <c>dotnet format analyzers --diagnostics</c> can apply it.
/// </summary>
[TestFixture]
[Category("CodeFixes")]
public class FixAllScopeTests
{
  private static readonly System.Reflection.Assembly Fixes =
    typeof(Fu204RemoveInlineMarkerFix).Assembly;

  [Test]
  public void TheAssemblyHasCodeFixes() =>
    Assert.That(FixAllScopeAssertions.CodeFixProviders(Fixes), Is.Not.Empty);

  [Test]
  public void EveryCodeFix_SupportsFixAllInSolution() =>
    Assert.That(FixAllScopeAssertions.WithoutSolutionFixAll(Fixes), Is.Empty);
}
